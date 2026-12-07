using Microsoft.EntityFrameworkCore;
using TeamTrack.Data;
using TeamTrack.Marketing.Services;
using TeamTrack.Workspace.Dtos;

namespace TeamTrack.Workspace.Services
{
    public interface IPeopleService
    {
        /// <summary>role: Employee | ProductManager (a "Both" user matches either). search: name or role.</summary>
        Task<WsResult<PeopleListDto>> ListAsync(CurrentUser user, string? role = null, string? search = null);
        Task<WsResult<PersonProfileDto>> ProfileAsync(CurrentUser user, int personId);
    }

    /// <summary>
    /// Read-only directory over the existing users table. There is no team/location column, so none is exposed.
    /// The leave/permission backend is kept but unused by the frontend, so everyone is reported as "Working" and the
    /// profile carries no time-off data.
    /// </summary>
    public class PeopleService : IPeopleService
    {
        private readonly AppDbContext _app;

        private readonly IMarketingService? _marketing; // null when Features:Marketing is off
        private readonly ILogger<PeopleService>? _logger;

        // Work item statuses that count as finished (matches the admin work-item tabs).
        private static readonly string[] DoneStatuses = ["completed", "fixed", "closed", "released"];
        private static readonly string[] AssignedStatuses = ["assigned", "pending", "reopened", "reopen", "open"];

        public PeopleService(AppDbContext app, IMarketingService? marketing = null, ILogger<PeopleService>? logger = null)
        {
            _app = app;
            _marketing = marketing;
            _logger = logger;
        }

        private const string EmployeeRole = "Employee";

        public async Task<WsResult<PeopleListDto>> ListAsync(CurrentUser user, string? role = null, string? search = null)
        {
            if (!string.IsNullOrWhiteSpace(role) && role != EmployeeRole && role != CurrentUser.PmRole && role != "Marketing")
                return WsResult<PeopleListDto>.Fail(400, "Role must be Employee, ProductManager, or Marketing.");

            var users = await _app.Users.Where(u => u.IsActive).OrderBy(u => u.Name).ToListAsync();
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim();
                // "name or role": the role text people see is "Dev & Testing Team" / "Product Manager" / "Marketing Team"
                users = users.Where(u => u.Name.Contains(s, StringComparison.OrdinalIgnoreCase)
                    || RoleLabel(u.UserType).Contains(s, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            static bool Is(TeamTrack.Models.User u, string r) => u.UserType == r || (u.UserType == "Both" && r != "Marketing");
            var counts = new Dictionary<string, int>
            {
                ["all"] = users.Count,
                [EmployeeRole] = users.Count(u => Is(u, EmployeeRole)),
                [CurrentUser.PmRole] = users.Count(u => Is(u, CurrentUser.PmRole)),
                ["Marketing"] = users.Count(u => Is(u, "Marketing")),
            };
            if (!string.IsNullOrWhiteSpace(role)) users = users.Where(u => Is(u, role)).ToList();

            var projectsByUser = await ProjectNamesAsync(users.Select(u => u.Id).ToList());

            var items = users.Select(u => Fill(new PersonDto(), u, projectsByUser)).ToList();
            var stats = await StatsAsync(users);
            foreach (var item in items) item.Stats = stats.GetValueOrDefault(item.Id) ?? [];
            return WsResult<PeopleListDto>.Ok(new PeopleListDto { TotalCount = counts["all"], RoleCounts = counts, Items = items });
        }

        /// <summary>
        /// Role-specific stats for a page of people, one grouped query per source (never per person).
        /// Employee and "Both" -> work items; ProductManager -> projects they created; Marketing -> lead desk (skipped when off).
        /// </summary>
        private async Task<Dictionary<int, List<PersonStatDto>>> StatsAsync(List<TeamTrack.Models.User> users)
        {
            var result = new Dictionary<int, List<PersonStatDto>>();
            static PersonStatDto Stat(string key, string label, int value, string? tone = null) => new() { Key = key, Label = label, Value = value, Tone = tone };

            var devIds = users.Where(u => u.UserType == EmployeeRole || u.UserType == "Both").Select(u => u.Id).ToList();
            if (devIds.Count > 0)
            {
                var byStatus = await _app.WorkItems.AsNoTracking()
                    .Where(w => w.AssignedToUserId != null && devIds.Contains(w.AssignedToUserId.Value))
                    .GroupBy(w => new { UserId = w.AssignedToUserId!.Value, w.Status })
                    .Select(g => new { g.Key.UserId, g.Key.Status, Count = g.Count() }).ToListAsync();
                foreach (var id in devIds)
                {
                    int Sum(string[] statuses) => byStatus.Where(r => r.UserId == id && statuses.Contains(r.Status)).Sum(r => r.Count);
                    result[id] = [Stat("assigned", "assigned", Sum(AssignedStatuses)), Stat("inProgress", "in progress", Sum(["in_progress"])), Stat("done", "done", Sum(DoneStatuses))];
                }
            }

            var pmIds = users.Where(u => u.UserType == CurrentUser.PmRole).Select(u => u.Id).ToList();
            if (pmIds.Count > 0)
            {
                var projects = await _app.Projects.AsNoTracking().Where(p => pmIds.Contains(p.CreatedByUserId))
                    .Select(p => new { p.Id, p.CreatedByUserId }).ToListAsync();
                var projectIds = projects.Select(p => p.Id).ToList();
                var today = DateTime.UtcNow.Date;
                var perProject = projectIds.Count == 0 ? [] : (await _app.WorkItems.AsNoTracking()
                    .Where(w => w.ProjectId != null && projectIds.Contains(w.ProjectId.Value) && !DoneStatuses.Contains(w.Status))
                    .GroupBy(w => w.ProjectId!.Value)
                    .Select(g => new { ProjectId = g.Key, Open = g.Count(), Overdue = g.Count(w => w.DueDate != null && w.DueDate < today) })
                    .ToListAsync()).ToDictionary(x => x.ProjectId);
                foreach (var id in pmIds)
                {
                    var mine = projects.Where(p => p.CreatedByUserId == id).Select(p => p.Id).ToList();
                    var open = mine.Sum(p => perProject.TryGetValue(p, out var x) ? x.Open : 0);
                    var overdue = mine.Sum(p => perProject.TryGetValue(p, out var x) ? x.Overdue : 0);
                    result[id] = [Stat("products", "products", mine.Count), Stat("openItems", "open items", open), Stat("overdue", "overdue", overdue, overdue > 0 ? "warn" : null)];
                }
            }

            var mkIds = users.Where(u => u.UserType == "Marketing").Select(u => u.Id).ToList();
            if (mkIds.Count > 0 && _marketing != null)
            {
                try
                {
                    var members = await _marketing.MemberStatsAsync(mkIds);
                    foreach (var id in mkIds)
                    {
                        var m = members.GetValueOrDefault(id);
                        result[id] = [Stat("leads", "leads", m?.LeadsPickedUp ?? 0), Stat("hot", "hot", m?.HotLeads ?? 0), Stat("emailsSent", "emails sent", m?.EmailsSent ?? 0)];
                    }
                }
                catch (Exception ex)
                {
                    // a marketing schema problem must never break the people list
                    _logger?.LogWarning(ex, "Could not load marketing stats for the people list");
                }
            }
            return result;
        }

        // Display text only: the stored/JWT role value stays "Employee".
        public static string RoleLabel(string userType) => userType switch
        {
            "ProductManager" => "Product Manager",
            "Marketing" => "Marketing Team",
            "Both" => "Dev & Testing Team, Product Manager",
            _ => "Dev & Testing Team",
        };

        public async Task<WsResult<PersonProfileDto>> ProfileAsync(CurrentUser user, int personId)
        {
            var person = await _app.Users.FirstOrDefaultAsync(u => u.Id == personId && u.IsActive);
            if (person == null) return WsResult<PersonProfileDto>.Fail(404, "Person not found.");

            var projectsByUser = await ProjectNamesAsync([personId]);
            var profile = Fill(new PersonProfileDto(), person, projectsByUser);
            profile.Email = person.Email;
            profile.JoinedAt = person.CreatedAt;
            return WsResult<PersonProfileDto>.Ok(profile);
        }

        private async Task<Dictionary<int, List<string>>> ProjectNamesAsync(List<int> userIds)
        {
            var projects = await _app.Projects.Include(p => p.AssignedEmployees).OrderBy(p => p.Name).ToListAsync();
            var map = new Dictionary<int, List<string>>();
            foreach (var p in projects)
                foreach (var m in p.AssignedEmployees.Where(m => userIds.Contains(m.Id)))
                    (map.TryGetValue(m.Id, out var list) ? list : map[m.Id] = []).Add(p.Name);
            return map;
        }

        private static T Fill<T>(T dto, TeamTrack.Models.User u, Dictionary<int, List<string>> projects) where T : PersonDto
        {
            dto.Id = u.Id; dto.Name = u.Name; dto.Role = u.UserType; dto.RoleLabel = RoleLabel(u.UserType); dto.ProfilePicture = u.ProfilePicture;
            dto.Projects = projects.GetValueOrDefault(u.Id) ?? [];
            dto.TodayStatus = "working";
            dto.TodayLabel = "Working";
            return dto;
        }
    }
}
