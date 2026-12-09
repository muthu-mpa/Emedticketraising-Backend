using Microsoft.EntityFrameworkCore;
using TeamTrack.DTOs;
using TeamTrack.Models;
using TeamTrack.Repositories;

namespace TeamTrack.Services
{
    public class DashboardService : IDashboardService
    {
        private readonly IRepository<Project> _projectRepo;
        private readonly IRepository<WorkItem> _workItemRepo;
        private readonly IRepository<Bug> _bugRepo;
        private readonly IRepository<User> _userRepo;
        private readonly IRepository<DailyStatusNote> _noteRepo;
        private readonly IRepository<Product> _productRepo;
        private readonly IRepository<UserExportPreference> _exportPrefRepo;

        public DashboardService(
            IRepository<Project> projectRepo,
            IRepository<WorkItem> workItemRepo,
            IRepository<Bug> bugRepo,
            IRepository<User> userRepo,
            IRepository<DailyStatusNote> noteRepo,
            IRepository<Product> productRepo,
            IRepository<UserExportPreference> exportPrefRepo)
        {
            _projectRepo = projectRepo;
            _workItemRepo = workItemRepo;
            _bugRepo = bugRepo;
            _userRepo = userRepo;
            _noteRepo = noteRepo;
            _productRepo = productRepo;
            _exportPrefRepo = exportPrefRepo;
        }

        public async Task<DashboardResponseDto> GetDashboardAsync()
        {
            // Totals
            var totalProjects = await _projectRepo.Query().CountAsync();

            var workItems = await _workItemRepo.Query()
                .Include(w => w.Project)
                    .ThenInclude(p => p.Client)
                .Include(w => w.Module)
                    .ThenInclude(m => m.Product)
                .ToListAsync();

            var bugs = await _bugRepo.Query().ToListAsync();

            // Separate WorkItems into normal tasks and bugs based on WorkType
            var workItemBugs = workItems.Where(w => w.WorkType != null && w.WorkType.Equals("Bug", System.StringComparison.OrdinalIgnoreCase)).ToList();
            var normalWorkItems = workItems.Where(w => w.WorkType == null || !w.WorkType.Equals("Bug", System.StringComparison.OrdinalIgnoreCase)).ToList();

            var totalWorkItems = normalWorkItems.Count;
            var totalBugs = bugs.Count;

            // WorkItem status count (excluding bugs)
            var workItemStatusCount = new WorkItemStatusCountDto
            {
                Pending = normalWorkItems.Count(w => w.Status == "pending"),
                Assigned = normalWorkItems.Count(w => w.Status == "assigned"),
                InProgress = normalWorkItems.Count(w => w.Status == "in_progress"),
                Completed = normalWorkItems.Count(w => w.Status == "completed"),
                TestingInProgress = normalWorkItems.Count(w => w.Status == "testing_in_progress"),
                Bugs = normalWorkItems.Count(w => w.Status == "bugs"),
                Open = normalWorkItems.Count(w => w.Status == "open"),
                Fixed = normalWorkItems.Count(w => w.Status == "fixed"),
                Reopen = normalWorkItems.Count(w => w.Status == "reopen" || w.Status == "reopened"),
                TestingCompleted = normalWorkItems.Count(w => w.Status == "testing_completed"),
                Released = normalWorkItems.Count(w => w.Status == "released"),
                FutureRelease = normalWorkItems.Count(w => w.Status == "future_release"),
                Testing = normalWorkItems.Count(w => w.Status == "testing_in_progress" || w.Status == "testing"),
                BugFound = normalWorkItems.Count(w => w.Status == "bugs" || w.Status == "bug_found"),
                Closed = normalWorkItems.Count(w => w.Status == "closed" || w.Status == "released")
            };

            // Bug status count (only from Bug entities, since they already sync/include top-level bugs)
            var bugStatusCount = new BugStatusCountDto
            {
                Open = bugs.Count(b => b.Status == "open"),
                InProgress = bugs.Count(b => b.Status == "in_progress"),
                Fixed = bugs.Count(b => b.Status == "fixed"),
                Closed = bugs.Count(b => b.Status == "closed")
            };

            // Employee-wise workitem count (excluding bugs to match their dashboard)
            var employees = await _userRepo.Query()
                .Where(u => (u.UserType == "Employee" || u.UserType == "Marketing" || u.UserType == "Both") && u.IsActive)
                .ToListAsync();

            var allNotes = await _noteRepo.Query()
                .Include(n => n.CreatedBy)
                .OrderByDescending(n => n.CreatedAt)
                .ToListAsync();

            var employeeCounts = new List<EmployeeWorkItemCountDto>();

            foreach (var emp in employees)
            {
                var empWorkItems = normalWorkItems.Where(w => w.AssignedToUserId == emp.Id).ToList();
                var empNotes = allNotes.Where(n => n.EmployeeId == emp.Id).ToList();
                var latestNote = empNotes.FirstOrDefault();

                employeeCounts.Add(new EmployeeWorkItemCountDto
                {
                    EmployeeId = emp.Id,
                    EmployeeName = emp.Name,
                    TotalAssigned = empWorkItems.Count,
                    Pending = empWorkItems.Count(w => w.Status == "pending"),
                    Assigned = empWorkItems.Count(w => w.Status == "assigned"),
                    InProgress = empWorkItems.Count(w => w.Status == "in_progress"),
                    Completed = empWorkItems.Count(w => w.Status == "completed"),
                    TestingInProgress = empWorkItems.Count(w => w.Status == "testing_in_progress"),
                    Bugs = empWorkItems.Count(w => w.Status == "bugs"),
                    Open = empWorkItems.Count(w => w.Status == "open"),
                    Fixed = empWorkItems.Count(w => w.Status == "fixed"),
                    Reopen = empWorkItems.Count(w => w.Status == "reopen" || w.Status == "reopened"),
                    TestingCompleted = empWorkItems.Count(w => w.Status == "testing_completed"),
                    Released = empWorkItems.Count(w => w.Status == "released"),
                    FutureRelease = empWorkItems.Count(w => w.Status == "future_release"),
                    Testing = empWorkItems.Count(w => w.Status == "testing_in_progress" || w.Status == "testing"),
                    BugFound = empWorkItems.Count(w => w.Status == "bugs" || w.Status == "bug_found"),
                    Closed = empWorkItems.Count(w => w.Status == "closed" || w.Status == "released"),
                    AssignedTasks = empWorkItems.Select(w => new EmployeeTaskDto
                    {
                        Id = w.Id,
                        WorkNumber = w.WorkNumber,
                        Title = w.Title,
                        Status = w.Status,
                        Priority = w.Priority,
                        ProjectId = w.ProjectId,
                        ProjectName = w.Project?.Name ?? "Unknown Project",
                        ClientName = w.Project?.Client?.Name,
                        ProductName = w.Module?.Product?.Name,
                        ModuleName = w.Module?.Name
                    }).ToList(),
                    LatestNote = latestNote?.NoteText,
                    LatestNoteDate = latestNote?.CreatedAt,
                    NoteHistory = empNotes.Select(n => new DailyStatusNoteDto
                    {
                        Id = n.Id,
                        NoteText = n.NoteText,
                        CreatedAt = n.CreatedAt,
                        CreatedByName = n.CreatedBy?.Name ?? "Unknown PM"
                    }).ToList()
                });
            }

            return new DashboardResponseDto
            {
                TotalProjects = totalProjects,
                TotalWorkItems = totalWorkItems,
                TotalBugs = totalBugs,
                WorkItemStatusCount = workItemStatusCount,
                BugStatusCount = bugStatusCount,
                EmployeeWorkItemCounts = employeeCounts
            };
        }


        public async Task<AdminDashboardResponseDto> GetAdminDashboardAsync(int? projectId, int? employeeId, DateTime? fromDate, DateTime? toDate, int? productId = null)
        {
            // Total counts (unfiltered)
            var totalProjects = await _productRepo.Query().CountAsync(); // "Total Products" card counts real Products
            var totalEmployees = await _userRepo.Query()
                .Where(u => (u.UserType == "Employee" || u.UserType == "Marketing" || u.UserType == "Both") && u.IsActive)
                .CountAsync();

            // Build filtered WorkItems query
            var query = _workItemRepo.Query()
                .Include(w => w.AssignedTo)
                .AsQueryable();

            if (projectId.HasValue)
                query = query.Where(w => w.ProjectId == projectId.Value);

            // Product filter: a work item belongs to a product through its Module (Module.ProductId).
            if (productId.HasValue)
                query = query.Where(w => w.Module != null && w.Module.ProductId == productId.Value);

            if (employeeId.HasValue)
                query = query.Where(w => w.AssignedToUserId == employeeId.Value);

            if (fromDate.HasValue)
                query = query.Where(w => w.CreatedAt >= fromDate.Value);

            if (toDate.HasValue)
            {
                var toDateEnd = toDate.Value.Date.AddDays(1);
                query = query.Where(w => w.CreatedAt < toDateEnd);
            }

            var workItems = await query.ToListAsync();

            // Separate tasks and bugs
            var allItems = workItems;
            var bugItems = allItems.Where(w => w.WorkType != null && w.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase)).ToList();
            var taskItems = allItems.Where(w => w.WorkType == null || !w.WorkType.Equals("Bug", StringComparison.OrdinalIgnoreCase)).ToList();

            // Status counts (all items — tasks + bugs combined)
            var statusCounts = new AdminStatusCountDto
            {
                Todo = allItems.Count(w => w.Status == "pending"),
                Assigned = allItems.Count(w => w.Status == "assigned"),
                Reopen = allItems.Count(w => w.Status == "reopen" || w.Status == "reopened"),
                InProgress = allItems.Count(w => w.Status == "in_progress"),
                FutureRelease = allItems.Count(w => w.Status == "future_release"),
                Fixed = allItems.Count(w => w.Status == "fixed"),
                Completed = allItems.Count(w => w.Status == "completed"),
                Closed = allItems.Count(w => w.Status == "closed"),
                Open = allItems.Count(w => w.Status == "open"),
                TestingInProgress = allItems.Count(w => w.Status == "testing_in_progress"),
                Bugs = allItems.Count(w => w.Status == "bugs"),
                TestingCompleted = allItems.Count(w => w.Status == "testing_completed"),
                Released = allItems.Count(w => w.Status == "released")
            };

            // Employee breakdown
            var employeeBreakdown = new List<AdminEmployeeBreakdownDto>();

            var groupedByEmployee = allItems
                .Where(w => w.AssignedToUserId != null)
                .GroupBy(w => new { w.AssignedToUserId, Name = w.AssignedTo?.Name ?? "Unknown" });

            foreach (var group in groupedByEmployee)
            {
                var items = group.ToList();
                employeeBreakdown.Add(new AdminEmployeeBreakdownDto
                {
                    EmployeeId = group.Key.AssignedToUserId ?? 0,
                    EmployeeName = group.Key.Name,
                    TotalAssigned = items.Count,
                    Todo = items.Count(w => w.Status == "pending"),
                    Assigned = items.Count(w => w.Status == "assigned"),
                    Reopen = items.Count(w => w.Status == "reopen" || w.Status == "reopened"),
                    InProgress = items.Count(w => w.Status == "in_progress"),
                    FutureRelease = items.Count(w => w.Status == "future_release"),
                    Fixed = items.Count(w => w.Status == "fixed"),
                    Completed = items.Count(w => w.Status == "completed"),
                    Closed = items.Count(w => w.Status == "closed"),
                    Open = items.Count(w => w.Status == "open"),
                    TestingInProgress = items.Count(w => w.Status == "testing_in_progress"),
                    Bugs = items.Count(w => w.Status == "bugs"),
                    TestingCompleted = items.Count(w => w.Status == "testing_completed"),
                    Released = items.Count(w => w.Status == "released")
                });
            }

            return new AdminDashboardResponseDto
            {
                TotalProjects = totalProjects,
                TotalEmployees = totalEmployees,
                TotalWorkItems = taskItems.Count,
                TotalBugs = bugItems.Count,
                StatusCounts = statusCounts,
                EmployeeBreakdown = employeeBreakdown.OrderBy(e => e.EmployeeName).ToList()
            };
        }

        public async Task<EmployeeDashboardResponseDto> GetEmployeeDashboardAsync(int userId, int? projectId, DateTime? fromDate, DateTime? toDate)
        {
            // Get only this employee's assigned work items
            var query = _workItemRepo.Query()
                .Include(w => w.Project)
                .Where(w => w.AssignedToUserId == userId);

            if (projectId.HasValue)
                query = query.Where(w => w.ProjectId == projectId.Value);

            if (fromDate.HasValue)
                query = query.Where(w => w.CreatedAt >= fromDate.Value);

            if (toDate.HasValue)
            {
                var toDateEnd = toDate.Value.Date.AddDays(1);
                query = query.Where(w => w.CreatedAt < toDateEnd);
            }

            var workItems = await query.ToListAsync();

            // Status counts
            var statusCounts = new AdminStatusCountDto
            {
                Todo = workItems.Count(w => w.Status == "pending"),
                Assigned = workItems.Count(w => w.Status == "assigned"),
                Reopen = workItems.Count(w => w.Status == "reopen" || w.Status == "reopened"),
                InProgress = workItems.Count(w => w.Status == "in_progress"),
                FutureRelease = workItems.Count(w => w.Status == "future_release"),
                Fixed = workItems.Count(w => w.Status == "fixed"),
                Completed = workItems.Count(w => w.Status == "completed"),
                Closed = workItems.Count(w => w.Status == "closed"),
                Open = workItems.Count(w => w.Status == "open"),
                TestingInProgress = workItems.Count(w => w.Status == "testing_in_progress"),
                Bugs = workItems.Count(w => w.Status == "bugs"),
                TestingCompleted = workItems.Count(w => w.Status == "testing_completed"),
                Released = workItems.Count(w => w.Status == "released")
            };

            // Only projects assigned to this employee (for dropdown)
            var assignedProjects = await _workItemRepo.Query()
                .Where(w => w.AssignedToUserId == userId)
                .Include(w => w.Project)
                .Select(w => new EmployeeProjectDto
                {
                    ProjectId = w.ProjectId,
                    ProjectName = w.Project!.Name
                })
                .Distinct()
                .OrderBy(p => p.ProjectName)
                .ToListAsync();

            return new EmployeeDashboardResponseDto
            {
                TotalAssigned = workItems.Count,
                TotalProjects = assignedProjects.Count,
                StatusCounts = statusCounts,
                AssignedProjects = assignedProjects
            };
        }

        public async Task<byte[]> ExportAdminCsvAsync(int userId, int? projectId, int? employeeId, DateTime? fromDate, DateTime? toDate, string? status, string? priority, string? workType, int? moduleId, int? clientId, string? raisedBuild, string? fixedBuild, string? columns)
        {
            var query = BuildExportQuery(projectId, employeeId, fromDate, toDate, status, priority, workType, moduleId, clientId, raisedBuild, fixedBuild);
            var workItems = await query.OrderByDescending(w => w.CreatedAt).ToListAsync();
            return GenerateCsv(workItems, await ResolveColumnsAsync(userId, columns));
        }

        public async Task<byte[]> ExportEmployeeCsvAsync(int userId, int? projectId, DateTime? fromDate, DateTime? toDate, string? status, string? priority, string? workType, int? moduleId, int? clientId, string? raisedBuild, string? fixedBuild, string? columns)
        {
            // Get projects this employee is a member of
            var memberProjectIds = await _projectRepo.Query()
                .Where(p => p.AssignedEmployees.Any(u => u.Id == userId))
                .Select(p => p.Id)
                .ToListAsync();

            var query = BuildExportQuery(projectId, null, fromDate, toDate, status, priority, workType, moduleId, clientId, raisedBuild, fixedBuild);
            query = query.Where(w => w.ProjectId.HasValue && memberProjectIds.Contains(w.ProjectId.Value));

            var workItems = await query.OrderByDescending(w => w.CreatedAt).ToListAsync();
            return GenerateCsv(workItems, await ResolveColumnsAsync(userId, columns));
        }

        private static readonly Dictionary<string, Func<WorkItem, string>> ColumnMap = new(StringComparer.OrdinalIgnoreCase)
        {
            { "WorkNumber", w => Escape(w.WorkNumber) },
            { "Code", w => Escape(w.WorkNumber) }, // alias of WorkNumber (UI label)
            { "Title", w => Escape(w.Title) },
            { "Description", w => Escape(w.Description) },
              { "Status", w => Escape(GetStatusLabel(w.Status)) },
            { "Priority", w => Escape(w.Priority) },
            { "WorkType", w => Escape(w.WorkType) },
            { "AssignedTo", w => Escape(w.AssignedTo?.Name) },
            { "CreatedBy", w => Escape(w.CreatedBy?.Name) },
            { "ProjectName", w => Escape(w.Project?.Name) },
            { "ModuleName", w => Escape(w.Module?.Name) },
            { "EpicName", w => Escape(w.EpicName) },
            { "RaisedBuild", w => Escape(w.RaisedBuild) },
            { "FixedBuild", w => Escape(w.FixedBuild) },
            { "Labels", w => Escape(w.Labels) },
            { "Team", w => Escape(w.Team) },
            { "DueDate", w => w.DueDate?.ToString("dd/MM/yyyy") ?? "" },
            { "StartDate", w => w.StartDate?.ToString("dd/MM/yyyy") ?? "" },
            { "CreatedAt", w => w.CreatedAt.ToString("dd/MM/yyyy HH:mm") },
            { "UpdatedAt", w => w.UpdatedAt.ToString("dd/MM/yyyy HH:mm") }
        };

        public const string ExportPrefKey = "WorkItemExport";

        /// <summary>Validates names against ColumnMap (case-insensitive), keeps order, drops unknown/duplicates.
        /// "Code" and "WorkNumber" are the same column, so only the first of the two is kept.</summary>
        private static List<string> NormalizeColumns(IEnumerable<string?>? names)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (names == null) return result;
            foreach (var raw in names)
            {
                var n = raw?.Trim();
                if (string.IsNullOrEmpty(n) || !ColumnMap.ContainsKey(n)) continue;
                var canonical = n.Equals("Code", StringComparison.OrdinalIgnoreCase) ? "WorkNumber" : n;
                if (!seen.Add(canonical)) continue;
                result.Add(ColumnMap.Keys.First(k => k.Equals(n, StringComparison.OrdinalIgnoreCase)));
            }
            return result;
        }

        public async Task<List<string>> GetExportColumnPreferenceAsync(int userId)
        {
            var pref = await _exportPrefRepo.Query().AsNoTracking()
                .FirstOrDefaultAsync(p => p.UserId == userId && p.Key == ExportPrefKey);
            return pref == null ? new List<string>() : NormalizeColumns(pref.Columns.Split(','));
        }

        public async Task<List<string>> SaveExportColumnPreferenceAsync(int userId, IEnumerable<string>? columns)
        {
            var cleaned = NormalizeColumns(columns);
            var pref = await _exportPrefRepo.GetAsync(p => p.UserId == userId && p.Key == ExportPrefKey);
            if (pref == null)
            {
                pref = new UserExportPreference { UserId = userId, Key = ExportPrefKey };
                await _exportPrefRepo.AddAsync(pref);
            }
            pref.Columns = string.Join(",", cleaned);
            pref.UpdatedAt = DateTime.UtcNow;
            await _exportPrefRepo.SaveAsync();
            return cleaned;
        }

        // Explicit `columns` wins; else the user's saved preference; else all columns (GenerateCsv).
        private async Task<string?> ResolveColumnsAsync(int userId, string? columns)
        {
            if (!string.IsNullOrWhiteSpace(columns)) return columns;
            var saved = await GetExportColumnPreferenceAsync(userId);
            return saved.Count > 0 ? string.Join(",", saved) : null;
        }

        private static byte[] GenerateCsv(List<WorkItem> workItems, string? columns)
        {
            var selectedColumns = NormalizeColumns(columns?.Split(',', StringSplitOptions.RemoveEmptyEntries));
            if (selectedColumns.Count == 0)
                selectedColumns = ColumnMap.Keys.Where(k => k != "Code").ToList();

            var sb = new System.Text.StringBuilder();

            // Header row
            sb.AppendLine(string.Join(",", selectedColumns));

            // Data rows
            foreach (var w in workItems)
            {
                var values = selectedColumns.Select(col => ColumnMap[col](w));
                sb.AppendLine(string.Join(",", values));
            }

            return System.Text.Encoding.UTF8.GetBytes(sb.ToString());
        }


        private IQueryable<WorkItem> BuildExportQuery(int? projectId, int? employeeId, DateTime? fromDate, DateTime? toDate, string? status, string? priority, string? workType, int? moduleId, int? clientId, string? raisedBuild, string? fixedBuild)
        {
            var query = _workItemRepo.Query()
                .Include(w => w.Project)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Include(w => w.Module)
                .AsQueryable();

            if (projectId.HasValue)
                query = query.Where(w => w.ProjectId == projectId.Value);

            if (employeeId.HasValue)
                query = query.Where(w => w.AssignedToUserId == employeeId.Value);

            if (fromDate.HasValue)
                query = query.Where(w => w.CreatedAt >= fromDate.Value);

            if (toDate.HasValue)
            {
                var toDateEnd = toDate.Value.Date.AddDays(1);
                query = query.Where(w => w.CreatedAt < toDateEnd);
            }

            if (!string.IsNullOrEmpty(status))
            {
                var statuses = ProjectService.ResolveStatusFilter(status);
                query = query.Where(w => statuses.Contains(w.Status));
            }

            if (!string.IsNullOrEmpty(priority))
                query = query.Where(w => w.Priority == priority.ToLower());

            if (!string.IsNullOrEmpty(workType))
                query = query.Where(w => w.WorkType != null && w.WorkType.ToLower() == workType.ToLower());

            if (moduleId.HasValue)
                query = query.Where(w => w.ModuleId == moduleId.Value);

            if (clientId.HasValue)
                query = query.Where(w => w.Project != null && w.Project.ClientId == clientId.Value);

            if (!string.IsNullOrEmpty(raisedBuild))
                query = query.Where(w => w.RaisedBuild == raisedBuild);

            if (!string.IsNullOrEmpty(fixedBuild))
                query = query.Where(w => w.FixedBuild == fixedBuild);

            return query;
        }


        private static readonly Dictionary<string, string> StatusLabelMap = new(StringComparer.OrdinalIgnoreCase)
        {
            // Labels match the UI (Work Items status dropdown / filter)
            // The UI has no "pending" option and shows these items as Assigned (the legacy filter map does too).
            { "pending", "ASSIGNED" },
            { "assigned", "ASSIGNED" },
            { "reopened", "REOPEN" },
            { "reopen", "REOPEN" },
            { "in_progress", "IN PROGRESS" },
            { "future_release", "MOVED TO FUTURE RELEASE" },
            { "fixed", "FIXED" },
            { "completed", "RESOLVED" },
            { "waiting_customer", "WAITING FOR CUSTOMER" },
            { "testing_in_progress", "TESTING IN PROGRESS" },
            { "testing_completed", "TESTING COMPLETED" },
            { "bugs", "BUGS" },
            { "open", "OPEN" },
            { "new", "NEW" },
            { "released", "RELEASED" },
            { "closed", "CLOSED" }
        };

        private static string GetStatusLabel(string? status)
        {
            if (string.IsNullOrEmpty(status)) return "";
            return StatusLabelMap.TryGetValue(status, out var label) ? label : status;
        }

        private static string Escape(string? value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            if (value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r'))
                return "\"" + value.Replace("\"", "\"\"") + "\"";
            return value;
        }


        // Status ordering matching the 11-step lifecycle workflow
        private static int GetStatusOrder(string? status) => status?.ToLower() switch
        {
            "pending" => 0,
            "assigned" => 1,
            "in_progress" => 2,
            "completed" => 3,
            "testing_in_progress" => 4,
            "bugs" => 5,
            "open" => 6,
            "fixed" => 7,
            "reopen" or "reopened" => 8,
            "testing_completed" => 9,
            "released" => 10,
            "future_release" => 11,
            "closed" => 12,
            _ => 13
        };

        /// <summary>The Work Items tabs after "All": one per status, in lifecycle order. Statuses lists every stored spelling the tab covers.</summary>
        private static readonly (string Key, string Label, string[] Statuses)[] WorkItemTabs =
        {
            ("assigned", "Assigned", new[] { "assigned", "pending" }),
            ("in_progress", "In Progress", new[] { "in_progress" }),
            ("completed", "Resolved", new[] { "completed" }),
            ("testing_in_progress", "Testing In Progress", new[] { "testing_in_progress" }),
            ("bugs", "Bugs", new[] { "bugs" }),
            ("open", "Open", new[] { "open" }),
            ("fixed", "Fixed", new[] { "fixed" }),
            ("reopened", "Reopen", new[] { "reopened", "reopen" }),
            ("waiting_customer", "Waiting For Customer", new[] { "waiting_customer" }),
            ("testing_completed", "Testing Completed", new[] { "testing_completed" }),
            ("released", "Released", new[] { "released" }),
            ("future_release", "Moved To Future Release", new[] { "future_release" }),
            ("closed", "Closed", new[] { "closed" }),
        };

        private static string[]? StatusesOfTab(string? tab)
        {
            if (string.IsNullOrWhiteSpace(tab) || tab.Equals("all", StringComparison.OrdinalIgnoreCase)) return null;
            var t = tab.Trim();
            var hit = WorkItemTabs.FirstOrDefault(x => x.Key.Equals(t, StringComparison.OrdinalIgnoreCase)
                || x.Statuses.Contains(t, StringComparer.OrdinalIgnoreCase));
            return hit.Key == null ? new[] { t.ToLower() } : hit.Statuses; // unknown value: match that raw status (usually nothing)
        }

        public async Task<List<WorkItemTabDto>> GetAdminWorkItemTabsAsync(int? projectId, int? productId = null)
        {
            var q = _workItemRepo.Query().AsQueryable();
            if (projectId.HasValue) q = q.Where(w => w.ProjectId == projectId.Value);
            if (productId.HasValue) q = q.Where(w => w.Module != null && w.Module.ProductId == productId.Value);
            var counts = await q.GroupBy(w => w.Status).Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync();

            var tabs = new List<WorkItemTabDto> { new() { Key = "all", Label = "All", Count = counts.Sum(c => c.Count) } };
            tabs.AddRange(WorkItemTabs.Select(t => new WorkItemTabDto
            {
                Key = t.Key, Label = t.Label,
                Count = counts.Where(c => t.Statuses.Contains(c.Status, StringComparer.OrdinalIgnoreCase)).Sum(c => c.Count),
            }));
            return tabs;
        }

        public async Task<PagedResult<WorkItemResponseDto>> GetAdminWorkItemsAsync(int? projectId, string tab, int page, int pageSize, int? productId = null)
        {
            var query = _workItemRepo.Query()
                .Include(w => w.Project).ThenInclude(p => p.Client)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Include(w => w.Module).ThenInclude(m => m.Product)
                .AsQueryable();

            if (projectId.HasValue)
                query = query.Where(w => w.ProjectId == projectId.Value);

            if (productId.HasValue)
                query = query.Where(w => w.Module != null && w.Module.ProductId == productId.Value);

            // tab = "all" (or empty) or one status key from WorkItemTabs; a tab can cover legacy spellings of the same status.
            var statuses = StatusesOfTab(tab);
            if (statuses != null)
                query = query.Where(w => statuses.Contains(w.Status));

            var totalCount = await query.CountAsync();

            // Load all for sorting by custom status order, then paginate
            var allItems = await query.ToListAsync();
            var pagedItems = allItems
                .OrderByDescending(w => w.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            // Map to DTO
            //var bugRepo = _serviceProvider.GetRequiredService<IRepository<Bug>>();
            var bugDict = (await _bugRepo.Query()
                 .Where(b => pagedItems.Select(w => w.Id).Contains(b.WorkItemId))
                 .ToListAsync())
                .GroupBy(b => b.WorkItemId)
                .ToDictionary(g => g.Key, g => g.OrderByDescending(b => b.Id).First());

            var parentIds = pagedItems.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parentDict = parentIds.Count > 0
                ? await _workItemRepo.Query().Where(w => parentIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w)
                : new Dictionary<int, WorkItem>();

            var items = pagedItems.Select(w =>
            {
                var dto = new WorkItemResponseDto
                {
                    Id = w.Id,
                    WorkNumber = w.WorkNumber,
                    Title = w.Title,
                    Description = w.Description,
                    Status = w.Status,
                    Priority = w.Priority,
                    WorkType = w.WorkType,
                    StartDate = w.StartDate,
                    ParentId = w.ParentId,
                    Labels = w.Labels,
                    Team = w.Team,
                    AttachmentUrls = w.AttachmentUrls,
                    EpicName = w.EpicName,
                    EpicColor = w.EpicColor,
                    ProjectId = w.ProjectId,
                    ProjectName = w.Project?.Name ?? "",
                    ProjectNumber = w.Project?.ProjectNumber ?? "",
                    AssignedTo = w.AssignedTo?.Name,
                    CreatedBy = w.CreatedBy?.Name ?? "",
                    ModuleId = w.ModuleId,
                    ModuleName = w.Module?.Name,
                    ProductId = w.Module?.ProductId,
                    ProductName = w.Module?.Product?.Name,
                    ClientId = w.Project?.ClientId,
                    ClientName = w.Project?.Client?.Name,
                    CreatedAt = w.CreatedAt,
                    UpdatedAt = w.UpdatedAt,
                    DueDate = w.DueDate,
                    AssignedToUserId = w.AssignedToUserId,
                    FixedBillNumber = w.FixedBillNumber,
                    RaisedBillNumber = w.RaisedBillNumber,
                    DeveloperBillLock = w.DeveloperBillLock,
                    CreatedByUserId = w.CreatedByUserId,
                    RaisedBuild = w.RaisedBuild,
                    FixedBuild = w.FixedBuild
                };

                if (w.ParentId.HasValue && parentDict.TryGetValue(w.ParentId.Value, out var parent))
                {
                    dto.ParentWorkNumber = parent.WorkNumber;
                    dto.ParentTitle = parent.Title;
                    dto.ParentEpicName = parent.EpicName;
                    dto.ParentEpicColor = parent.EpicColor;
                }

                if (bugDict.TryGetValue(w.Id, out var bug))
                {
                    dto.Severity = bug.Severity;
                    dto.IssueType = bug.IssueType;
                    if (!string.IsNullOrEmpty(bug.RaisedBuild)) dto.RaisedBuild = bug.RaisedBuild;
                    if (!string.IsNullOrEmpty(bug.FixedBuild)) dto.FixedBuild = bug.FixedBuild;
                }

                return dto;
            }).ToList();

            return new PagedResult<WorkItemResponseDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }


        public async Task<PagedResult<WorkItemResponseDto>> GetEmployeeWorkItemsAsync(int userId, int? projectId, string tab, int page, int pageSize, string? search, string? status, int? assignedToUserId, DateTime? fromDueDate, DateTime? toDueDate)
        {
            // Get projects this employee is a member of
            var memberProjectIds = await _projectRepo.Query()
                .Where(p => p.AssignedEmployees.Any(u => u.Id == userId))
                .Select(p => p.Id)
                .ToListAsync();

            var query = _workItemRepo.Query()
                .Include(w => w.Project).ThenInclude(p => p.Client)
                .Include(w => w.AssignedTo)
                .Include(w => w.CreatedBy)
                .Include(w => w.Module).ThenInclude(m => m.Product)
                .Where(w => w.ProjectId.HasValue && memberProjectIds.Contains(w.ProjectId.Value));

            if (projectId.HasValue)
                query = query.Where(w => w.ProjectId == projectId.Value);

            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.ToLower();
                query = query.Where(w => w.Title.ToLower().Contains(s) || w.WorkNumber.ToLower().Contains(s));
            }


            // Multi-select status filter (comma separated: "pending,assigned,reopened")
            if (!string.IsNullOrWhiteSpace(status))
            {
                var statusList = ProjectService.ResolveStatusFilter(status);
                query = query.Where(w => statusList.Contains(w.Status));
            }

            if (assignedToUserId.HasValue)
                query = query.Where(w => w.AssignedToUserId == assignedToUserId.Value);

            if (fromDueDate.HasValue)
                query = query.Where(w => w.DueDate >= fromDueDate.Value);

            if (toDueDate.HasValue)
            {
                var toDueDateEnd = toDueDate.Value.Date.AddDays(1);
                query = query.Where(w => w.DueDate < toDueDateEnd);
            }


            var totalCount = await query.CountAsync();

            var allItems = await query.ToListAsync();
            var pagedItems = allItems
                .OrderByDescending(w => w.CreatedAt)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToList();

            var bugMap = await _bugRepo.Query()
                .Where(b => pagedItems.Select(w => w.Id).Contains(b.WorkItemId))
                .ToDictionaryAsync(b => b.WorkItemId, b => b);

            var parentIds = pagedItems.Where(w => w.ParentId.HasValue).Select(w => w.ParentId!.Value).Distinct().ToList();
            var parentDict = parentIds.Count > 0
                ? await _workItemRepo.Query().Where(w => parentIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id, w => w)
                : new Dictionary<int, WorkItem>();

            var items = pagedItems.Select(w =>
            {
                var dto = new WorkItemResponseDto
                {
                    Id = w.Id,
                    WorkNumber = w.WorkNumber,
                    Title = w.Title,
                    Description = w.Description,
                    Status = w.Status,
                    Priority = w.Priority,
                    WorkType = w.WorkType,
                    StartDate = w.StartDate,
                    ParentId = w.ParentId,
                    Labels = w.Labels,
                    Team = w.Team,
                    AttachmentUrls = w.AttachmentUrls,
                    EpicName = w.EpicName,
                    EpicColor = w.EpicColor,
                    ProjectId = w.ProjectId,
                    ProjectName = w.Project?.Name ?? "",
                    ProjectNumber = w.Project?.ProjectNumber ?? "",
                    AssignedTo = w.AssignedTo?.Name,
                    CreatedBy = w.CreatedBy?.Name ?? "",
                    ModuleId = w.ModuleId,
                    ModuleName = w.Module?.Name,
                    ProductId = w.Module?.ProductId,
                    ProductName = w.Module?.Product?.Name,
                    ClientId = w.Project?.ClientId,
                    ClientName = w.Project?.Client?.Name,
                    CreatedAt = w.CreatedAt,
                    UpdatedAt = w.UpdatedAt,
                    DueDate = w.DueDate,
                    AssignedToUserId = w.AssignedToUserId,
                    FixedBillNumber = w.FixedBillNumber,
                    RaisedBillNumber = w.RaisedBillNumber,
                    DeveloperBillLock = w.DeveloperBillLock,
                    CreatedByUserId = w.CreatedByUserId,
                    RaisedBuild = w.RaisedBuild,
                    FixedBuild = w.FixedBuild
                };

                if (w.ParentId.HasValue && parentDict.TryGetValue(w.ParentId.Value, out var parent))
                {
                    dto.ParentWorkNumber = parent.WorkNumber;
                    dto.ParentTitle = parent.Title;
                    dto.ParentEpicName = parent.EpicName;
                    dto.ParentEpicColor = parent.EpicColor;
                }

                if (bugMap.TryGetValue(w.Id, out var bug))
                {
                    dto.Severity = bug.Severity;
                    dto.IssueType = bug.IssueType;
                    if (!string.IsNullOrEmpty(bug.RaisedBuild)) dto.RaisedBuild = bug.RaisedBuild;
                    if (!string.IsNullOrEmpty(bug.FixedBuild)) dto.FixedBuild = bug.FixedBuild;
                }

                return dto;
            }).ToList();

            return new PagedResult<WorkItemResponseDto>
            {
                Items = items,
                TotalCount = totalCount,
                Page = page,
                PageSize = pageSize
            };
        }
    }
}