using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TeamTrack.Data;
using TeamTrack.Marketing.Data;
using TeamTrack.Marketing.Dtos;
using TeamTrack.Marketing.Models;
using TeamTrack.Workspace.Services;

namespace TeamTrack.Marketing.Services
{
    public interface IMarketingService
    {
        LookupsDto Lookups();
        Task<WsResult<DashboardDto>> DashboardAsync(CurrentUser user);
        Task<WsResult<MarketingTeamDashboardDto>> TeamDashboardAsync(CurrentUser user, DateTime? from, DateTime? to);
        /// <summary>All-time per-person figures (same aggregation as the team dashboard's members[]), keyed by user id.</summary>
        Task<Dictionary<int, MarketingMemberStatsDto>> MemberStatsAsync(IReadOnlyCollection<int> userIds);
        Task<WsResult<List<LeadSummaryDto>>> QueueAsync(CurrentUser user, QueueQuery query);
        Task<WsResult<List<LeadSummaryDto>>> BenchAsync(CurrentUser user, string? status, string? search = null);
        Task<WsResult<LeadDetailDto>> GetAsync(CurrentUser user, Guid id, int? historyLimit = null);
        Task<WsResult<HistoryPageDto>> HistoryAsync(CurrentUser user, Guid id, int skip, int take, string? kinds);
        Task<WsResult<LeadImportResultDto>> ImportAsync(CurrentUser user, IncomingFile file);
        Task<WsResult<List<ImportHistoryDto>>> ImportsAsync(CurrentUser user, bool archived = false);
        Task<WsResult<ArchiveImportResultDto>> ArchiveImportAsync(CurrentUser user, Guid importId);
        Task<WsResult<ArchiveImportResultDto>> RestoreImportAsync(CurrentUser user, Guid importId);
        Task<WsResult<AttachmentFile>> GetImportFileAsync(CurrentUser user, Guid importId);
        Task<WsResult<LeadSummaryDto>> ArchiveAsync(CurrentUser user, Guid id);
        Task<WsResult<LeadSummaryDto>> RestoreAsync(CurrentUser user, Guid id);
        Task<WsResult<List<LeadSummaryDto>>> ArchivedAsync(CurrentUser user, string? search);
        Task<WsResult<LeadSummaryDto>> CreateLeadAsync(CurrentUser user, ManualLeadInput input);
        Task<WsResult<LeadSummaryDto>> SetDoNotDisturbAsync(CurrentUser user, Guid id, string? reason);
        Task<WsResult<LeadSummaryDto>> RemoveDoNotDisturbAsync(CurrentUser user, Guid id);
        Task<WsResult<List<LeadSummaryDto>>> DoNotDisturbListAsync(CurrentUser user, string? search);
        Task<WsResult<LeadSummaryDto>> SetQueueDateAsync(CurrentUser user, Guid id, string? date);
        Task<WsResult<LeadDetailDto>> PickUpAsync(CurrentUser user, Guid id);
        Task<WsResult<BulkPickUpResultDto>> PickUpManyAsync(CurrentUser user, IReadOnlyCollection<Guid>? ids);
        Task<WsResult<LeadSummaryDto>> SaveToDatabaseAsync(CurrentUser user, Guid id, string? reason);
        Task<WsResult<LeadSummaryDto>> RestoreFromDatabaseAsync(CurrentUser user, Guid id);
        Task<WsResult<List<LeadSummaryDto>>> SavedAsync(CurrentUser user, QueueQuery query, bool mineOnly = false);
        Task<WsResult<LeadSummaryDto>> ReturnAsync(CurrentUser user, Guid id);
        Task<WsResult<LeadDetailDto>> SetStageAsync(CurrentUser user, Guid id, string? stage);
        Task<WsResult<LeadDetailDto>> SetScoreAsync(CurrentUser user, Guid id, int score);
        Task<WsResult<LeadDetailDto>> CloseAsync(CurrentUser user, Guid id, string? reason);
        Task<WsResult<LeadDetailDto>> AddHistoryAsync(CurrentUser user, Guid id, HistoryInput input);
        Task<WsResult<AttachmentFile>> GetAttachmentAsync(CurrentUser user, Guid attachmentId);
    }

    public class MarketingService : IMarketingService
    {
        public const int MaxFiles = 5;
        public const long MaxFileBytes = 10L * 1024 * 1024;
        public const int MaxSubject = 300;
        public const int MaxBody = 20000;
        public const int MaxText = 4000;
        /// <summary>How far ahead of the server clock a logged time may be, to absorb clock differences with the browser.</summary>
        public static readonly TimeSpan FutureTolerance = TimeSpan.FromMinutes(5);

        /// <summary>Allowed upload types and the content type each is served with (never the client's own claim).</summary>
        public static readonly IReadOnlyDictionary<string, string> AllowedExtensions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = "application/pdf",
            [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".gif"] = "image/gif", [".webp"] = "image/webp",
            [".doc"] = "application/msword",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            [".xls"] = "application/vnd.ms-excel",
            [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".ppt"] = "application/vnd.ms-powerpoint",
            [".pptx"] = "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            [".txt"] = "text/plain", [".csv"] = "text/csv", [".zip"] = "application/zip",
        };

        private static readonly string[] ContactKinds = ["Email sent", "Reply received", "Call", "WhatsApp", "LinkedIn"];
        private static readonly string[] SortKeys = ["score", "name", "created", "lastContact", "emails"];
        private const string NotOnBench = "This lead is not on your work bench.";

        private readonly MarketingDbContext _db;
        private readonly AppDbContext _app;
        private readonly IMarketingFileStore _files;
        private readonly TimeProvider _clock;
        private readonly ILogger<MarketingService> _logger;

        public MarketingService(MarketingDbContext db, AppDbContext app, IMarketingFileStore files, TimeProvider clock, ILogger<MarketingService> logger)
        {
            _db = db;
            _app = app;
            _files = files;
            _clock = clock;
            _logger = logger;
        }

        private DateTime Now => _clock.GetUtcNow().UtcDateTime;

        // ---------- lookups & dashboard ----------

        public LookupsDto Lookups() => new()
        {
            Stages = MarketingValues.Stages, OpenStages = MarketingValues.OpenStages, Channels = MarketingValues.Channels,
            Campaigns = MarketingValues.Campaigns, Interests = MarketingValues.Interests, CloseReasons = MarketingValues.CloseReasons,
            HistoryKinds = MarketingValues.HistoryKinds, LoggableKinds = MarketingValues.LoggableKinds, Temperatures = MarketingValues.Temperatures,
        };

        public async Task<WsResult<DashboardDto>> DashboardAsync(CurrentUser user)
        {
            // team-wide, except onMyBench
            var leads = await _db.Leads.AsNoTracking().Where(l => l.ArchivedAt == null && l.DndAt == null)
                .Select(l => new { l.Stage, l.Channel, l.Campaign, l.Score, l.OwnerUserId }).ToListAsync();
            var archived = await _db.Leads.AsNoTracking().CountAsync(l => l.ArchivedAt != null);
            var dnd = await _db.Leads.AsNoTracking().CountAsync(l => l.DndAt != null);
            var emailsSent = await _db.History.AsNoTracking().CountAsync(h => h.Kind == "Email sent");
            var leadsWithEmail = await _db.History.AsNoTracking().Where(h => h.Kind == "Email sent").Select(h => h.LeadId).Distinct().CountAsync();
            var leadsWithReply = await _db.History.AsNoTracking().Where(h => h.Kind == "Reply received").Select(h => h.LeadId).Distinct().CountAsync();
            var emailsByCampaign = await (from h in _db.History.AsNoTracking()
                                          where h.Kind == "Email sent"
                                          join l in _db.Leads.AsNoTracking() on h.LeadId equals l.Id
                                          where l.ArchivedAt == null && l.DndAt == null
                                          group h by l.Campaign into g
                                          select new { Campaign = g.Key, Count = g.Count() }).ToListAsync();
            var activity = await _db.Activity.AsNoTracking().OrderByDescending(a => a.At).Take(10).ToListAsync();

            return WsResult<DashboardDto>.Ok(new DashboardDto
            {
                LeadsTracked = leads.Count,
                EmailsSent = emailsSent,
                WaitingInQueue = leads.Count(l => l.OwnerUserId == null && MarketingValues.IsOpen(l.Stage)),
                Archived = archived,
                DoNotDisturb = dnd,
                SavedToDb = leads.Count(l => l.Stage == SavedStage),
                OnMyBench = leads.Count(l => l.OwnerUserId == user.Id && MarketingValues.IsOpen(l.Stage) && l.Stage != SavedStage),
                ReplyRate = leadsWithEmail == 0 ? 0 : Math.Round(Math.Min(1.0, (double)leadsWithReply / leadsWithEmail), 4),
                ByStage = MarketingValues.Stages.Select(s => new StageCountDto { Stage = s, Count = leads.Count(l => l.Stage == s) }).ToList(),
                ByChannel = MarketingValues.Channels.Select(c => new ChannelCountDto { Channel = c, Count = leads.Count(l => l.Channel == c) }).ToList(),
                ByTemperature = MarketingValues.Temperatures.Select(t => new TemperatureCountDto { Temperature = t, Count = leads.Count(l => MarketingValues.TemperatureOf(l.Score) == t) }).ToList(),
                ByCampaign = MarketingValues.Campaigns.Select(c => new CampaignCountDto
                {
                    Campaign = c,
                    Leads = leads.Count(l => l.Campaign == c),
                    Emails = emailsByCampaign.FirstOrDefault(e => e.Campaign == c)?.Count ?? 0,
                }).ToList(),
                RecentActivity = activity.Select(a => new ActivityDto { Text = a.Text, At = Utc(a.At) }).ToList(),
            });
        }

        /// <summary>Product Manager's team view: lead totals (all time) and activity figures for the period, with one row per marketing person.</summary>
        public async Task<WsResult<MarketingTeamDashboardDto>> TeamDashboardAsync(CurrentUser user, DateTime? from, DateTime? to)
        {
            if (!user.IsPM) return WsResult<MarketingTeamDashboardDto>.Fail(403, "Only a Product Manager can see the Marketing team dashboard.");
            if (from != null && to != null && from > to) return WsResult<MarketingTeamDashboardDto>.Fail(400, "fromDate must not be after toDate.");

            var fromUtc = from == null ? (DateTime?)null : DateTime.SpecifyKind(from.Value.Date, DateTimeKind.Utc);
            var toUtc = to == null ? (DateTime?)null : DateTime.SpecifyKind(to.Value.Date.AddDays(1), DateTimeKind.Utc); // exclusive end

            var members = await _app.Users.AsNoTracking().Where(u => u.IsActive && u.UserType == "Marketing")
                .Select(u => new { u.Id, u.Name, u.ProfilePicture }).ToListAsync();

            var leads = await LoadLeadRowsAsync();
            var archived = await _db.Leads.AsNoTracking().CountAsync(l => l.ArchivedAt != null);
            var dnd = await _db.Leads.AsNoTracking().CountAsync(l => l.DndAt != null);
            var contacts = await LoadContactRowsAsync(fromUtc, toUtc);
            var lastActivity = await LoadLastActivityAsync();

            var emails = contacts.Where(c => c.Kind == "Email sent").ToList();
            var leadsWithEmail = emails.Select(c => c.LeadId).Distinct().Count();
            var leadsWithReply = contacts.Where(c => c.Kind == "Reply received").Select(c => c.LeadId).Distinct().Count();

            var campaignOf = await _db.Leads.AsNoTracking().Select(l => new { l.Id, l.Campaign }).ToDictionaryAsync(l => l.Id, l => l.Campaign);
            var activity = await _db.Activity.AsNoTracking().OrderByDescending(a => a.At).Take(10).ToListAsync();

            var rows = BuildMemberRows(members.Select(m => (m.Id, m.Name, m.ProfilePicture)), leads, contacts, lastActivity, fromUtc, toUtc)
                .OrderByDescending(r => r.EmailsSent + r.Replies + r.Calls).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();

            return WsResult<MarketingTeamDashboardDto>.Ok(new MarketingTeamDashboardDto
            {
                From = fromUtc, To = to == null ? null : DateTime.SpecifyKind(to.Value.Date, DateTimeKind.Utc),
                TeamSize = members.Count,
                LeadsTracked = leads.Count,
                WaitingInQueue = leads.Count(l => l.OwnerUserId == null && MarketingValues.IsOpen(l.Stage)),
                InProgress = leads.Count(l => l.OwnerUserId != null && MarketingValues.IsOpen(l.Stage) && l.Stage != SavedStage),
                SavedToDb = leads.Count(l => l.Stage == SavedStage),
                Closed = leads.Count(l => l.Stage == MarketingValues.Closed),
                CustomersWon = leads.Count(l => l.Stage == MarketingValues.Closed && l.CloseReason == "Became a customer"),
                Archived = archived,
                DoNotDisturb = dnd,
                EmailsSent = emails.Count,
                Replies = contacts.Count(c => c.Kind == "Reply received"),
                Calls = contacts.Count(c => c.Kind == "Call"),
                ReplyRate = leadsWithEmail == 0 ? 0 : Math.Round(Math.Min(1.0, (double)leadsWithReply / leadsWithEmail), 4),
                ByStage = MarketingValues.Stages.Select(s => new StageCountDto { Stage = s, Count = leads.Count(l => l.Stage == s) }).ToList(),
                ByChannel = MarketingValues.Channels.Select(c => new ChannelCountDto { Channel = c, Count = leads.Count(l => l.Channel == c) }).ToList(),
                ByTemperature = MarketingValues.Temperatures.Select(t => new TemperatureCountDto { Temperature = t, Count = leads.Count(l => MarketingValues.TemperatureOf(l.Score) == t) }).ToList(),
                ByCampaign = MarketingValues.Campaigns.Select(c => new CampaignCountDto
                {
                    Campaign = c,
                    Leads = leads.Count(l => l.Campaign == c),
                    Emails = emails.Count(e => campaignOf.GetValueOrDefault(e.LeadId) == c),
                }).ToList(),
                Members = rows,
                RecentActivity = activity.Select(a => new ActivityDto { Text = a.Text, At = Utc(a.At) }).ToList(),
            });
        }

        // ---- shared aggregation: the team dashboard's members[] and the People panel cards both come from here ----

        private sealed record LeadRow(string Stage, string Channel, string Campaign, int Score, int? OwnerUserId, string? CloseReason, DateTime? PickedUpAt);
        private sealed record ContactRow(string Kind, Guid LeadId, int? CreatedByUserId, DateTime OccurredAt);

        private Task<List<LeadRow>> LoadLeadRowsAsync()
            => _db.Leads.AsNoTracking().Where(l => l.ArchivedAt == null && l.DndAt == null)
                .Select(l => new LeadRow(l.Stage, l.Channel, l.Campaign, l.Score, l.OwnerUserId, l.CloseReason, l.PickedUpAt)).ToListAsync();

        private Task<List<ContactRow>> LoadContactRowsAsync(DateTime? fromUtc, DateTime? toUtc)
        {
            var history = _db.History.AsNoTracking().Where(h => h.CreatedByUserId != null);
            if (fromUtc != null) history = history.Where(h => h.OccurredAt >= fromUtc);
            if (toUtc != null) history = history.Where(h => h.OccurredAt < toUtc);
            return history.Where(h => h.Kind == "Email sent" || h.Kind == "Reply received" || h.Kind == "Call")
                .Select(h => new ContactRow(h.Kind, h.LeadId, h.CreatedByUserId, h.OccurredAt)).ToListAsync();
        }

        private async Task<Dictionary<int, DateTime>> LoadLastActivityAsync()
            => await _db.History.AsNoTracking().Where(h => h.CreatedByUserId != null)
                .GroupBy(h => h.CreatedByUserId!.Value).Select(g => new { UserId = g.Key, At = g.Max(x => x.OccurredAt) })
                .ToDictionaryAsync(x => x.UserId, x => x.At);

        private static List<MarketingMemberStatsDto> BuildMemberRows(IEnumerable<(int Id, string Name, string? ProfilePicture)> members,
            List<LeadRow> leads, List<ContactRow> contacts, Dictionary<int, DateTime> lastActivity, DateTime? fromUtc, DateTime? toUtc)
        {
            bool InPeriod(DateTime? at) => at != null && (fromUtc == null || at >= fromUtc) && (toUtc == null || at < toUtc);
            return members.Select(m => new MarketingMemberStatsDto
            {
                UserId = m.Id, Name = m.Name, ProfilePicture = m.ProfilePicture,
                OnBench = leads.Count(l => l.OwnerUserId == m.Id && MarketingValues.IsOpen(l.Stage)),
                HotLeads = leads.Count(l => l.OwnerUserId == m.Id && MarketingValues.IsOpen(l.Stage) && MarketingValues.TemperatureOf(l.Score) == "Hot"),
                LeadsPickedUp = leads.Count(l => l.OwnerUserId == m.Id && InPeriod(l.PickedUpAt)),
                ClosedLeads = leads.Count(l => l.OwnerUserId == m.Id && l.Stage == MarketingValues.Closed),
                CustomersWon = leads.Count(l => l.OwnerUserId == m.Id && l.Stage == MarketingValues.Closed && l.CloseReason == "Became a customer"),
                EmailsSent = contacts.Count(c => c.CreatedByUserId == m.Id && c.Kind == "Email sent"),
                Replies = contacts.Count(c => c.CreatedByUserId == m.Id && c.Kind == "Reply received"),
                Calls = contacts.Count(c => c.CreatedByUserId == m.Id && c.Kind == "Call"),
                LastActivityAt = lastActivity.TryGetValue(m.Id, out var at) ? Utc(at) : null,
            }).ToList();
        }

        /// <summary>All-time member figures for the People panel (3 queries, however many people).</summary>
        public async Task<Dictionary<int, MarketingMemberStatsDto>> MemberStatsAsync(IReadOnlyCollection<int> userIds)
        {
            if (userIds.Count == 0) return [];
            var leads = await LoadLeadRowsAsync();
            var contacts = await LoadContactRowsAsync(null, null);
            var rows = BuildMemberRows(userIds.Select(id => (id, "", (string?)null)), leads, contacts, new Dictionary<int, DateTime>(), null, null);
            return rows.ToDictionary(r => r.UserId);
        }

        // ---------- lists ----------

        public async Task<WsResult<List<LeadSummaryDto>>> QueueAsync(CurrentUser user, QueueQuery query)
        {
            var sort = string.IsNullOrWhiteSpace(query.Sort) ? "score" : query.Sort.Trim();
            var dir = string.IsNullOrWhiteSpace(query.Dir) ? "desc" : query.Dir.Trim().ToLowerInvariant();
            var bad = Validate(query.Channel, MarketingValues.Channels, "channel")
                ?? Validate(query.Campaign, MarketingValues.Campaigns, "campaign")
                ?? Validate(query.Temperature, MarketingValues.Temperatures, "temperature")
                ?? Validate(query.Stage, MarketingValues.Stages, "stage")
                ?? Validate(sort, SortKeys, "sort")
                ?? Validate(dir, ["asc", "desc"], "dir");
            if (bad != null) return WsResult<List<LeadSummaryDto>>.Fail(400, bad);

            DateTime? monthStart = null;
            if (!string.IsNullOrWhiteSpace(query.Month))
            {
                if (!DateTime.TryParseExact(query.Month.Trim(), "yyyy-MM", System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var parsed))
                    return WsResult<List<LeadSummaryDto>>.Fail(400, "month must be in yyyy-MM format, e.g. 2026-11.");
                monthStart = parsed;
            }

            var q = _db.Leads.AsNoTracking().Where(l => l.OwnerUserId == null && l.Stage != MarketingValues.Closed && l.ArchivedAt == null && l.DndAt == null);
            if (monthStart is DateTime from)
            {
                var to = from.AddMonths(1);
                q = q.Where(l => l.CreatedAt >= from && l.CreatedAt < to);
            }
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var s = query.Search.Trim().ToLower();
                q = q.Where(l => l.Name.ToLower().Contains(s) || l.Company.ToLower().Contains(s)
                    || l.Email.ToLower().Contains(s) || l.Title.ToLower().Contains(s)
                    || (l.PossibleEmail != null && l.PossibleEmail.ToLower().Contains(s)) || (l.OrgEmail != null && l.OrgEmail.ToLower().Contains(s)));
            }
            if (!string.IsNullOrWhiteSpace(query.Channel)) q = q.Where(l => l.Channel == query.Channel);
            if (!string.IsNullOrWhiteSpace(query.Campaign)) q = q.Where(l => l.Campaign == query.Campaign);
            if (!string.IsNullOrWhiteSpace(query.Stage)) q = q.Where(l => l.Stage == query.Stage);
            if (query.Temperature == "Hot") q = q.Where(l => l.Score >= 70);
            else if (query.Temperature == "Warm") q = q.Where(l => l.Score >= 40 && l.Score < 70);
            else if (query.Temperature == "Cold") q = q.Where(l => l.Score < 40);

            var items = await ToSummariesAsync(await q.ToListAsync(), user);
            var desc = dir == "desc";
            IOrderedEnumerable<LeadSummaryDto> ordered = sort switch
            {
                "name" => Order(items, i => i.Name, desc),
                "created" => Order(items, i => i.CreatedAt, desc),
                "lastContact" => Order(items, i => i.LastContactAt ?? DateTime.MinValue, desc),
                "emails" => Order(items, i => i.EmailsSent, desc),
                _ => Order(items, i => i.Score, desc),
            };
            return WsResult<List<LeadSummaryDto>>.Ok(ordered.ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }

        // ---------- Excel import ----------

        public const long MaxImportBytes = 5L * 1024 * 1024;
        public const int MaxImportRows = 5000;
        public static readonly string[] ImportHeaders =
            ["Organization", "Contact Name", "Title / Role", "ORG PHONE", "EXACT LinkedIn URL", "EMAIL (POSSIBLE)", "ORG EMAIL"];
        /// <summary>Only these must be present; the other columns are optional.</summary>
        private static readonly string[] RequiredImportHeaders = ["Organization", "Contact Name"];
        /// <summary>Other names a column may go by (e.g. the newer sheet layout). Company LinkedIn URL is deliberately not an alias.</summary>
        private static readonly Dictionary<string, string[]> ImportAliases = new()
        {
            ["Organization"] = ["Organization Name", "Company", "Company Name"],
            ["ORG PHONE"] = [],
            ["Title / Role"] = ["Designation / Job Title", "Designation", "Job Title", "Title"],
            ["Contact Name"] = ["Lead Name", "Name", "Full Name"],
            ["Contact Number"] = ["Phone", "Phone Number", "Mobile"],
            ["EXACT LinkedIn URL"] = ["Lead LinkedIn URL", "Personal LinkedIn URL", "LinkedIn URL"],
            ["EMAIL (POSSIBLE)"] = ["Lead Email", "Work Email", "Email"],
        };
        /// <summary>Standard fields filled from the sheet (the legacy seven plus the lead's own phone).</summary>
        private static readonly string[] MappedKeys = [.. ImportHeaders, "Contact Number"];
        private const int ImportScore = 20;

        public async Task<WsResult<LeadImportResultDto>> ImportAsync(CurrentUser user, IncomingFile file)
        {
            var ext = Path.GetExtension(file.FileName);
            if (!ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".xls", StringComparison.OrdinalIgnoreCase))
                return WsResult<LeadImportResultDto>.Fail(400, "Only Excel files (.xlsx or .xls) can be uploaded.");
            if (file.Length <= 0) return WsResult<LeadImportResultDto>.Fail(400, "The file is empty.");
            if (file.Length > MaxImportBytes) return WsResult<LeadImportResultDto>.Fail(400, $"The file is too large (max {MaxImportBytes / 1024 / 1024} MB).");

            List<List<string[]>> sheets;
            byte[] original;
            try
            {
                await using var stream = file.Open();
                using var ms = new MemoryStream();
                await stream.CopyToAsync(ms);
                original = ms.ToArray();
                ms.Position = 0;
                sheets = ReadSheets(ms);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not read the uploaded lead sheet {File}", file.FileName);
                return WsResult<LeadImportResultDto>.Fail(400, "The file could not be read. Make sure it is a valid, unprotected Excel file.");
            }
            if (sheets.All(sh => sh.Count == 0)) return WsResult<LeadImportResultDto>.Fail(400, "The Excel file has no data.");

            // find the header row: across all sheets, the one of the first 30 rows that matches most of the required headers
            var wanted = MappedKeys.Concat(ImportAliases.Values.SelectMany(a => a)).Select(HeaderKey).ToArray();
            List<string[]> sheet = sheets.First(sh => sh.Count > 0);
            var headerAt = 0;
            var best = -1;
            foreach (var sh in sheets)
                for (var ri = 0; ri < Math.Min(sh.Count, 30); ri++)
                {
                    var hits = sh[ri].Select(HeaderKey).Count(k => k.Length > 0 && wanted.Contains(k));
                    if (hits > best) { best = hits; sheet = sh; headerAt = ri; }
                }
            var header = sheet[headerAt].Select(HeaderKey).ToArray();
            var col = new Dictionary<string, int>();
            foreach (var h in MappedKeys)
            {
                var names = new[] { h }.Concat(ImportAliases.GetValueOrDefault(h) ?? []);
                var i = names.Select(n => Array.IndexOf(header, HeaderKey(n))).FirstOrDefault(x => x >= 0, -1);
                if (i >= 0) col[h] = i;
            }
            var missing = RequiredImportHeaders.Where(h => !col.ContainsKey(h)).ToList();
            if (missing.Count > 0)
            {
                var found = sheet[headerAt].Select(c => (c ?? "").Trim()).Where(c => c.Length > 0).Take(10).ToList();
                return WsResult<LeadImportResultDto>.Fail(400,
                    $"Missing required column{(missing.Count > 1 ? "s" : "")}: {string.Join(", ", missing)}."
                    + (found.Count > 0 ? $" Columns found: {string.Join(", ", found)}." : ""));
            }

            var rows = sheet.Skip(headerAt + 1).ToList();
            if (rows.Count > MaxImportRows) return WsResult<LeadImportResultDto>.Fail(400, $"The file has too many rows (max {MaxImportRows:N0}).");

            // existing leads, so the same person is never created twice
            var existing = await _db.Leads.AsNoTracking()
                .Select(l => new { l.Name, l.Company, l.Email, l.PossibleEmail, l.LinkedInUrl }).ToListAsync();
            var seen = new HashSet<string>();
            foreach (var e in existing)
                foreach (var k in ImportKeys(e.Name, e.Company, e.PossibleEmail ?? e.Email, e.LinkedInUrl)) seen.Add(k);

            var importId = Guid.NewGuid();
            var result = new LeadImportResultDto { ImportId = importId, FileName = DisplayName(file.FileName) };
            var now = Now;
            var newLeads = new List<MkLead>();
            var headerNames = NameColumns(sheet[headerAt]);
            string Cell(string[] r, string h) => col.TryGetValue(h, out var ci) && ci < r.Length ? CleanCell(r[ci]) : "";
            void Issue(int row, string why) { if (result.Issues.Count < 20) result.Issues.Add($"Row {row}: {why}"); }

            for (var n = 0; n < rows.Count; n++)
            {
                var r = rows[n];
                var rowNo = n + 2; // approximately the Excel row number
                if (r.All(string.IsNullOrWhiteSpace)) { result.EmptyRows++; continue; }
                result.TotalRows++;

                var name = Cell(r, "Contact Name");
                var org = Cell(r, "Organization");
                if (name.Length == 0) { result.Skipped++; Issue(rowNo, "no Contact Name."); continue; }

                var possible = Cell(r, "EMAIL (POSSIBLE)");
                var orgEmail = Cell(r, "ORG EMAIL");
                var linkedIn = Cell(r, "EXACT LinkedIn URL");
                // a company page is organization data, not the person's profile: it stays only in the imported fields
                if (IsOrgLinkedIn(linkedIn)) linkedIn = "";
                var keys = ImportKeys(name, org, possible, linkedIn).ToList();
                if (keys.Any(seen.Contains)) { result.Skipped++; result.Duplicates++; Issue(rowNo, $"{name} is already in the system or earlier in this file."); continue; }
                foreach (var k in keys) seen.Add(k);

                var lead = new MkLead
                {
                    Id = Guid.NewGuid(), Name = Trunc(name, 200), Title = Trunc(Cell(r, "Title / Role"), 200), Company = Trunc(org, 200),
                    Email = Trunc(possible.Length > 0 ? possible : orgEmail, 320),
                    OrgPhone = NullIfEmpty(Trunc(Cell(r, "ORG PHONE"), 60)), Phone = NullIfEmpty(Trunc(Cell(r, "Contact Number"), 60)),
                    ImportId = importId, AdditionalData = BuildAdditionalData(headerNames, r), LinkedInUrl = NullIfEmpty(Trunc(linkedIn, 500)),
                    PossibleEmail = NullIfEmpty(Trunc(possible, 320)), OrgEmail = NullIfEmpty(Trunc(orgEmail, 320)),
                    Channel = "Excel import", Campaign = "Excel import", Interest = "Not sure yet",
                    Score = ImportScore, Stage = "New", Consent = false, CreatedAt = now, UpdatedAt = now,
                };
                lead.History.Add(new MkLeadHistoryEntry
                {
                    Id = Guid.NewGuid(), Kind = "Captured", OccurredAt = now, CreatedAt = now, CreatedByUserId = user.Id,
                    Text = $"Imported from Excel file {result.FileName} (row {rowNo}).",
                });
                newLeads.Add(lead);
            }

            result.Imported = newLeads.Count;
            if (newLeads.Count > 0)
            {
                // keep the original file so it can be downloaded later; removed again if the database save fails
                string? storedName = null;
                try
                {
                    using var copy = new MemoryStream(original);
                    storedName = await _files.SaveAsync(copy, ext.ToLowerInvariant());
                    _db.Leads.AddRange(newLeads);
                    _db.Imports.Add(new MkLeadImport
                    {
                        Id = importId, FileName = result.FileName, SizeBytes = file.Length, TotalRows = result.TotalRows, Imported = result.Imported,
                        Skipped = result.Skipped, Duplicates = result.Duplicates, UploadedByUserId = user.Id, UploadedAt = now, StoragePath = storedName,
                    });
                    AddActivity($"{user.Name} imported {newLeads.Count} lead{(newLeads.Count == 1 ? "" : "s")} from {result.FileName}", now, user);
                    await _db.SaveChangesAsync();
                }
                catch
                {
                    _files.Delete(storedName);
                    throw;
                }
            }
            return WsResult<LeadImportResultDto>.Ok(result);
        }

        // ---------- upload history, undo, remove ----------

        public const int MaxImportHistory = 100;

        /// <summary>A lead an undo may delete: still in the queue, still "New", with nothing logged on it except its import entry.</summary>
        private IQueryable<MkLead> Untouched(Guid importId)
            => _db.Leads.Where(l => l.ImportId == importId && l.OwnerUserId == null && l.Stage == "New" && l.ArchivedAt == null && l.DndAt == null
                && !_db.History.Any(h => h.LeadId == l.Id && h.Kind != "Captured"));

        /// <summary>Uploaded files. archived=false (default): the active ones; archived=true: the archived ones (Archive tab).</summary>
        public async Task<WsResult<List<ImportHistoryDto>>> ImportsAsync(CurrentUser user, bool archived = false)
        {
            var imports = await _db.Imports.AsNoTracking().Where(i => (i.UndoneAt != null) == archived)
                .OrderByDescending(i => archived ? i.UndoneAt : i.UploadedAt).Take(MaxImportHistory).ToListAsync();
            var ids = imports.Select(i => i.Id).ToList();
            var remaining = ids.Count == 0 ? [] : (await _db.Leads.AsNoTracking()
                .Where(l => l.ImportId != null && ids.Contains(l.ImportId.Value))
                .GroupBy(l => l.ImportId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync())
                .ToDictionary(x => x.Id, x => x.Count);
            var archivable = ids.Count == 0 ? [] : (await _db.Leads.AsNoTracking()
                .Where(l => l.ImportId != null && ids.Contains(l.ImportId.Value) && l.OwnerUserId == null && l.Stage == "New" && l.ArchivedAt == null && l.DndAt == null
                    && !_db.History.Any(h => h.LeadId == l.Id && h.Kind != "Captured"))
                .GroupBy(l => l.ImportId!.Value).Select(g => new { Id = g.Key, Count = g.Count() }).ToListAsync())
                .ToDictionary(x => x.Id, x => x.Count);
            var names = await NamesAsync(imports.SelectMany(i => new[] { i.UploadedByUserId, i.UndoneByUserId }).Where(x => x != null).Select(x => x!.Value));

            string? Name(int? id) => id != null && names.TryGetValue(id.Value, out var n) ? n : null;
            return WsResult<List<ImportHistoryDto>>.Ok(imports.Select(i =>
            {
                var canArchive = i.UndoneAt == null && archivable.GetValueOrDefault(i.Id) > 0;
                return new ImportHistoryDto
                {
                    Id = i.Id, FileName = i.FileName, SizeBytes = i.SizeBytes, UploadedByName = Name(i.UploadedByUserId), UploadedAt = Utc(i.UploadedAt),
                    TotalRows = i.TotalRows, Imported = i.Imported, Skipped = i.Skipped, Duplicates = i.Duplicates,
                    Remaining = remaining.GetValueOrDefault(i.Id), Archivable = archivable.GetValueOrDefault(i.Id),
                    Archived = i.UndoneAt != null, ArchivedAt = Utc(i.UndoneAt), ArchivedByName = Name(i.UndoneByUserId), CanArchive = canArchive,
                    HasFile = !string.IsNullOrEmpty(i.StoragePath),
                };
            }).ToList());
        }

        /// <summary>Archives an uploaded file: its untouched leads are archived (nothing is deleted) and the file moves to the Archive tab.</summary>
        public async Task<WsResult<ArchiveImportResultDto>> ArchiveImportAsync(CurrentUser user, Guid importId)
        {
            var import = await _db.Imports.FirstOrDefaultAsync(i => i.Id == importId);
            if (import == null) return WsResult<ArchiveImportResultDto>.Fail(404, "Upload not found.");
            if (import.UndoneAt != null) return WsResult<ArchiveImportResultDto>.Fail(409, "This upload is already archived.");

            var now = Now;
            await using var tx = await _db.Database.BeginTransactionAsync();
            var ids = await Untouched(importId).Select(l => l.Id).ToListAsync();
            if (ids.Count == 0)
                return WsResult<ArchiveImportResultDto>.Fail(409, "Nothing can be archived: every lead from this upload has already been worked on or archived.");

            // re-check the conditions in the UPDATE itself so a lead picked up a moment ago is never archived
            var archived = await _db.Leads
                .Where(l => ids.Contains(l.Id) && l.OwnerUserId == null && l.Stage == "New" && l.ArchivedAt == null && l.DndAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.ArchivedAt, (DateTime?)now)
                    .SetProperty(l => l.ArchivedByUserId, (int?)user.Id)
                    .SetProperty(l => l.UpdatedAt, now));
            var kept = await _db.Leads.CountAsync(l => l.ImportId == importId && l.ArchivedAt == null);

            import.UndoneAt = now; // the file's archived-at: the same moment as its leads', which restore relies on
            import.UndoneByUserId = user.Id;
            AddActivity($"{user.Name} archived the upload {import.FileName} ({archived} lead{(archived == 1 ? "" : "s")} archived)", now, user);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return WsResult<ArchiveImportResultDto>.Ok(new ArchiveImportResultDto { ImportId = importId, FileName = import.FileName, Archived = archived, Kept = kept },
                kept == 0 ? "File archived." : $"File archived. {kept} lead{(kept == 1 ? " was" : "s were")} left in place because work has already started on {(kept == 1 ? "it" : "them")}.");
        }

        /// <summary>Brings an archived file back, together with the leads that were archived with it.</summary>
        public async Task<WsResult<ArchiveImportResultDto>> RestoreImportAsync(CurrentUser user, Guid importId)
        {
            var import = await _db.Imports.FirstOrDefaultAsync(i => i.Id == importId);
            if (import == null) return WsResult<ArchiveImportResultDto>.Fail(404, "Upload not found.");
            if (import.UndoneAt == null) return WsResult<ArchiveImportResultDto>.Fail(409, "This upload is not archived.");

            var now = Now;
            var archivedAt = import.UndoneAt;
            await using var tx = await _db.Database.BeginTransactionAsync();
            // only the leads archived together with the file (same moment); a lead archived by hand earlier stays archived
            var restored = await _db.Leads
                .Where(l => l.ImportId == importId && l.ArchivedAt == archivedAt && l.OwnerUserId == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.ArchivedAt, (DateTime?)null)
                    .SetProperty(l => l.ArchivedByUserId, (int?)null)
                    .SetProperty(l => l.UpdatedAt, now));
            import.UndoneAt = null;
            import.UndoneByUserId = null;
            AddActivity($"{user.Name} restored the upload {import.FileName} ({restored} lead{(restored == 1 ? "" : "s")} back in the queue)", now, user);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            return WsResult<ArchiveImportResultDto>.Ok(new ArchiveImportResultDto { ImportId = importId, FileName = import.FileName, Restored = restored },
                "File restored to the work queue.");
        }

        /// <summary>The original Excel file of an upload. Available for any upload (also an undone one) that has a stored copy.</summary>
        public async Task<WsResult<AttachmentFile>> GetImportFileAsync(CurrentUser user, Guid importId)
        {
            var import = await _db.Imports.AsNoTracking().FirstOrDefaultAsync(i => i.Id == importId);
            if (import == null) return WsResult<AttachmentFile>.Fail(404, "Upload not found.");
            if (string.IsNullOrEmpty(import.StoragePath))
                return WsResult<AttachmentFile>.Fail(404, "The original file was not kept for this upload.");

            var stream = _files.Open(import.StoragePath);
            if (stream == null)
            {
                _logger.LogError("Import {ImportId} is in the database but its file {Name} is missing.", import.Id, import.StoragePath);
                return WsResult<AttachmentFile>.Fail(404, "The file is no longer available.");
            }
            var contentType = AllowedExtensions.GetValueOrDefault(Path.GetExtension(import.FileName), "application/octet-stream");
            return WsResult<AttachmentFile>.Ok(new AttachmentFile { Content = stream, ContentType = contentType, FileName = import.FileName });
        }

        /// <summary>Archives (soft-deletes) a lead waiting in the queue. Nothing is deleted; Restore brings it back.</summary>
        public async Task<WsResult<LeadSummaryDto>> ArchiveAsync(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.ArchivedAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is already archived.");
            if (lead.DndAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is on the Do Not Disturb list.");
            if (lead.OwnerUserId != null || !MarketingValues.IsOpen(lead.Stage))
                return WsResult<LeadSummaryDto>.Fail(409, "Only leads waiting in the work queue can be archived.");

            var now = Now;
            // Claim with the queue's own conditions so a lead picked up a moment ago is never touched.
            var archived = await _db.Leads
                .Where(l => l.Id == id && l.OwnerUserId == null && l.Stage != MarketingValues.Closed && l.ArchivedAt == null && l.DndAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.ArchivedAt, (DateTime?)now)
                    .SetProperty(l => l.ArchivedByUserId, (int?)user.Id)
                    .SetProperty(l => l.UpdatedAt, now));
            if (archived != 1) return WsResult<LeadSummaryDto>.Fail(409, "This lead has just been picked up by someone else.");

            AddActivity($"{user.Name} archived {lead.Name}", now, user);
            await _db.SaveChangesAsync();

            var fresh = await _db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([fresh], user))[0], "Archived.");
        }

        public async Task<WsResult<LeadSummaryDto>> RestoreAsync(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.ArchivedAt == null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is not archived.");

            var now = Now;
            var restored = await _db.Leads.Where(l => l.Id == id && l.ArchivedAt != null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.ArchivedAt, (DateTime?)null)
                    .SetProperty(l => l.ArchivedByUserId, (int?)null)
                    .SetProperty(l => l.UpdatedAt, now));
            if (restored != 1) return WsResult<LeadSummaryDto>.Fail(409, "This lead is not archived.");

            AddActivity($"{user.Name} restored {lead.Name} to the queue", now, user);
            await _db.SaveChangesAsync();

            var fresh = await _db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([fresh], user))[0], "Restored to the work queue.");
        }

        public async Task<WsResult<List<LeadSummaryDto>>> ArchivedAsync(CurrentUser user, string? search)
        {
            var q = _db.Leads.AsNoTracking().Where(l => l.ArchivedAt != null);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(l => l.Name.ToLower().Contains(s) || l.Company.ToLower().Contains(s)
                    || l.Email.ToLower().Contains(s) || l.Title.ToLower().Contains(s));
            }
            var items = await ToSummariesAsync(await q.ToListAsync(), user);
            return WsResult<List<LeadSummaryDto>>.Ok(items.OrderByDescending(i => i.ArchivedAt).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }

        public async Task<WsResult<LeadSummaryDto>> SetQueueDateAsync(CurrentUser user, Guid id, string? date)
        {
            if (string.IsNullOrWhiteSpace(date) || !DateTime.TryParseExact(date.Trim(), "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var day))
                return WsResult<LeadSummaryDto>.Fail(400, "date must be in yyyy-MM-dd format, e.g. 2026-11-05.");

            var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.OwnerUserId != null || !MarketingValues.IsOpen(lead.Stage) || lead.ArchivedAt != null || lead.DndAt != null)
                return WsResult<LeadSummaryDto>.Fail(409, "Only leads waiting in the work queue can be edited.");

            var now = Now;
            if (day.Date > now.Date) return WsResult<LeadSummaryDto>.Fail(400, "The date cannot be in the future.");

            var old = lead.CreatedAt;
            if (old.Date != day.Date)
            {
                lead.CreatedAt = day.Date + old.TimeOfDay; // keep the time of day, change only the date
                lead.UpdatedAt = now;
                AddActivity($"{user.Name} changed the date of {lead.Name} from {old:yyyy-MM-dd} to {day:yyyy-MM-dd}", now, user);
                await _db.SaveChangesAsync();
            }
            var summary = (await ToSummariesAsync([lead], user))[0];
            return WsResult<LeadSummaryDto>.Ok(summary, "Date updated.");
        }

        // ---------- manual lead ----------

        private static readonly System.Text.RegularExpressions.Regex EmailShape = new(@"^[^@\s,;<>]+@[^@\s,;<>]+\.[^@\s,;<>]+$");

        /// <summary>Adds one lead typed in by hand. Same fields, rules and defaults as a row of the Excel import.</summary>
        public async Task<WsResult<LeadSummaryDto>> CreateLeadAsync(CurrentUser user, ManualLeadInput input)
        {
            var name = CleanCell(input.ContactName);
            var org = CleanCell(input.Organization);
            var title = CleanCell(input.Title);
            var orgPhone = CleanCell(input.OrgPhone);
            var phone = CleanCell(input.ContactNumber);
            var linkedIn = CleanCell(input.LinkedInUrl);
            var email = CleanCell(input.Email);
            var orgEmail = CleanCell(input.OrgEmail);

            var problem =
                name.Length == 0 ? "Contact Name is required."
                : org.Length == 0 ? "Organization is required."
                : name.Length > 200 ? "Contact Name is too long (max 200 characters)."
                : org.Length > 200 ? "Organization is too long (max 200 characters)."
                : title.Length > 200 ? "Title / Role is too long (max 200 characters)."
                : orgPhone.Length > 60 || phone.Length > 60 ? "A phone number is too long (max 60 characters)."
                : linkedIn.Length > 500 ? "The LinkedIn URL is too long (max 500 characters)."
                : email.Length > 0 && (email.Length > 320 || !EmailShape.IsMatch(email)) ? "Email is not a valid email address."
                : orgEmail.Length > 0 && (orgEmail.Length > 320 || !EmailShape.IsMatch(orgEmail)) ? "Org Email is not a valid email address."
                : null;
            if (problem != null) return WsResult<LeadSummaryDto>.Fail(400, problem);

            var shownLinkedIn = IsOrgLinkedIn(linkedIn) ? "" : linkedIn; // a company page is not the person's profile (same as the import)

            // the same person is never created twice (same keys as the import), also not when archived or on the DND list
            var keys = ImportKeys(name, org, email, shownLinkedIn).ToList();
            var existing = await _db.Leads.AsNoTracking()
                .Select(l => new { l.Name, l.Company, l.Email, l.PossibleEmail, l.LinkedInUrl, l.ArchivedAt, l.DndAt }).ToListAsync();
            var dup = existing.FirstOrDefault(e => ImportKeys(e.Name, e.Company, e.PossibleEmail ?? e.Email, e.LinkedInUrl).Any(keys.Contains));
            if (dup != null)
                return WsResult<LeadSummaryDto>.Fail(409, $"{name} is already in the system"
                    + (dup.DndAt != null ? " (on the Do Not Disturb list)." : dup.ArchivedAt != null ? " (archived)." : "."));

            var now = Now;
            // the typed values, under the Excel header names, so the lead detail shows them like an imported row
            string[] names = [.. ImportHeaders, "Contact Number"];
            string[] row = [org, name, title, orgPhone, linkedIn, email, orgEmail, phone];
            var lead = new MkLead
            {
                Id = Guid.NewGuid(), Name = name, Title = title, Company = org,
                Email = email.Length > 0 ? email : orgEmail,
                OrgPhone = NullIfEmpty(orgPhone), Phone = NullIfEmpty(phone), LinkedInUrl = NullIfEmpty(shownLinkedIn),
                PossibleEmail = NullIfEmpty(email), OrgEmail = NullIfEmpty(orgEmail), AdditionalData = BuildAdditionalData(names, row),
                Channel = "Manual entry", Campaign = "Manual entry", Interest = "Not sure yet",
                Score = ImportScore, Stage = "New", Consent = false, CreatedAt = now, UpdatedAt = now,
            };
            lead.History.Add(new MkLeadHistoryEntry
            {
                Id = Guid.NewGuid(), Kind = "Captured", OccurredAt = now, CreatedAt = now, CreatedByUserId = user.Id,
                Text = $"Added manually by {user.Name}.",
            });
            _db.Leads.Add(lead);
            AddActivity($"{user.Name} added the lead {lead.Name}", now, user);
            await _db.SaveChangesAsync();

            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([lead], user))[0], "Lead added to the work queue.");
        }

        // ---------- Do Not Disturb ----------

        public const int MaxDndReason = 500;

        /// <summary>Moves a lead to the Do Not Disturb list (it asked not to be contacted or unsubscribed). It is never emailed again.</summary>
        public async Task<WsResult<LeadSummaryDto>> SetDoNotDisturbAsync(CurrentUser user, Guid id, string? reason)
        {
            reason = Clean(reason);
            if (reason != null && reason.Length > MaxDndReason) return WsResult<LeadSummaryDto>.Fail(400, $"The reason is too long (max {MaxDndReason} characters).");

            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.DndAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is already on the Do Not Disturb list.");
            if (lead.ArchivedAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is archived. Restore it first.");
            if (lead.OwnerUserId != null && lead.OwnerUserId != user.Id)
                return WsResult<LeadSummaryDto>.Fail(409, "This lead is on someone else's work bench.");

            var now = Now;
            var changed = await _db.Leads
                .Where(l => l.Id == id && l.DndAt == null && l.ArchivedAt == null && (l.OwnerUserId == null || l.OwnerUserId == user.Id))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.DndAt, (DateTime?)now)
                    .SetProperty(l => l.DndByUserId, (int?)user.Id)
                    .SetProperty(l => l.DndReason, reason)
                    .SetProperty(l => l.UpdatedAt, now));
            if (changed != 1) return WsResult<LeadSummaryDto>.Fail(409, "This lead has just been changed by someone else.");

            AddEntry(id, "Do not disturb", now, user, text: reason ?? "Moved to the Do Not Disturb list.");
            AddActivity($"{user.Name} moved {lead.Name} to Do Not Disturb", now, user);
            await _db.SaveChangesAsync();

            var fresh = await _db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([fresh], user))[0], "Moved to the Do Not Disturb list.");
        }

        /// <summary>Takes a lead off the Do Not Disturb list again (back to where it was: the queue, or its owner's bench).</summary>
        public async Task<WsResult<LeadSummaryDto>> RemoveDoNotDisturbAsync(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.DndAt == null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is not on the Do Not Disturb list.");

            var now = Now;
            var changed = await _db.Leads.Where(l => l.Id == id && l.DndAt != null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.DndAt, (DateTime?)null)
                    .SetProperty(l => l.DndByUserId, (int?)null)
                    .SetProperty(l => l.DndReason, (string?)null)
                    .SetProperty(l => l.UpdatedAt, now));
            if (changed != 1) return WsResult<LeadSummaryDto>.Fail(409, "This lead is not on the Do Not Disturb list.");

            AddEntry(id, "DND removed", now, user, text: "Removed from the Do Not Disturb list.");
            AddActivity($"{user.Name} removed {lead.Name} from Do Not Disturb", now, user);
            await _db.SaveChangesAsync();

            var fresh = await _db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([fresh], user))[0], "Removed from the Do Not Disturb list.");
        }

        public async Task<WsResult<List<LeadSummaryDto>>> DoNotDisturbListAsync(CurrentUser user, string? search)
        {
            var q = _db.Leads.AsNoTracking().Where(l => l.DndAt != null);
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(l => l.Name.ToLower().Contains(s) || l.Company.ToLower().Contains(s) || l.Email.ToLower().Contains(s)
                    || (l.PossibleEmail != null && l.PossibleEmail.ToLower().Contains(s)) || (l.OrgEmail != null && l.OrgEmail.ToLower().Contains(s)));
            }
            var items = await ToSummariesAsync(await q.ToListAsync(), user);
            return WsResult<List<LeadSummaryDto>>.Ok(items.OrderByDescending(i => i.DndAt).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }

        /// <summary>Original header text per column; a blank header becomes "Column N" so no value is left without a name.</summary>
        private static string[] NameColumns(string[] header)
            => header.Select((h, i) => { var t = CleanCell(h); return t.Length > 0 ? t : $"Column {i + 1}"; }).ToArray();

        /// <summary>The whole Excel row as JSON [{"name","value"}] in column order. A list, not an object, so duplicate headers survive.</summary>
        private static string BuildAdditionalData(string[] names, string[] row)
        {
            var fields = names.Select((n, i) => new ImportedFieldDto { Name = n, Value = i < row.Length ? CleanCell(row[i]) : "" }).ToList();
            // drop trailing columns that have neither a real header nor a value
            while (fields.Count > 0 && fields[^1].Value.Length == 0 && fields[^1].Name.StartsWith("Column ")) fields.RemoveAt(fields.Count - 1);
            return JsonSerializer.Serialize(fields);
        }

        private static List<ImportedFieldDto> ParseAdditionalData(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return [];
            try { return JsonSerializer.Deserialize<List<ImportedFieldDto>>(json) ?? []; }
            catch (JsonException) { return []; }
        }

        private static bool IsOrgLinkedIn(string url)
            => url.Contains("linkedin.com/company", StringComparison.OrdinalIgnoreCase) || url.Contains("linkedin.com/school", StringComparison.OrdinalIgnoreCase);

        private static List<List<string[]>> ReadSheets(Stream stream)
        {
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            using var reader = ExcelDataReader.ExcelReaderFactory.CreateReader(stream);
            var sheets = new List<List<string[]>>();
            do
            {
                var all = new List<string[]>();
                while (reader.Read())
                {
                    var row = new string[reader.FieldCount];
                    for (var i = 0; i < row.Length; i++)
                        row[i] = reader.GetValue(i) switch
                        {
                            DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                            var v => Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
                        };
                    all.Add(row);
                }
                sheets.Add(all);
            } while (reader.NextResult());
            return sheets;
        }

        /// <summary>Header comparison key: lower case letters and digits only, so spacing, slashes and brackets do not matter.</summary>
        private static string HeaderKey(string? h) => new string((h ?? "").Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        private static string CleanCell(string? v) => (v ?? "").Replace(' ', ' ').Trim();
        private static string Trunc(string v, int max) => v.Length <= max ? v : v[..max];
        private static string? NullIfEmpty(string v) => v.Length == 0 ? null : v;

        /// <summary>Keys that identify "the same person": email, LinkedIn profile, or name + organization.</summary>
        private static IEnumerable<string> ImportKeys(string name, string company, string? email, string? linkedIn)
        {
            if (!string.IsNullOrWhiteSpace(email)) yield return "e:" + email.Trim().ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(linkedIn)) yield return "l:" + linkedIn.Trim().TrimEnd('/').ToLowerInvariant();
            yield return "n:" + Squash(name) + "|" + Squash(company);
        }

        private static string Squash(string? v) => string.Join(' ', (v ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();

        public async Task<WsResult<List<LeadSummaryDto>>> BenchAsync(CurrentUser user, string? status, string? search = null)
        {
            // status: open (default) | closed | all | dnd (Do Not Disturb) | a lead stage: New, Contacted, Replied, Interested, Closed
            var mode = string.IsNullOrWhiteSpace(status) ? "open" : status.Trim().ToLowerInvariant();
            var stage = MarketingValues.Stages.FirstOrDefault(s => s.Equals(mode, StringComparison.OrdinalIgnoreCase));
            if (mode is not ("open" or "closed" or "all" or "dnd" or "saved") && stage == null)
                return WsResult<List<LeadSummaryDto>>.Fail(400,
                    "status must be open, closed, all, dnd, saved, or a stage.");

            var mine = _db.Leads.AsNoTracking().Where(l => l.OwnerUserId == user.Id);
            IQueryable<MkLead> q;
            if (mode == "dnd") q = mine.Where(l => l.DndAt != null);
            else
            {
                q = mine.Where(l => l.DndAt == null);
                if (stage != null) q = q.Where(l => l.Stage == stage);
                else if (mode == "open") q = q.Where(l => l.Stage != MarketingValues.Closed && l.Stage != SavedStage);
                else if (mode == "saved") q = q.Where(l => l.Stage == SavedStage);
                else if (mode == "closed") q = q.Where(l => l.Stage == MarketingValues.Closed);
            }
            if (!string.IsNullOrWhiteSpace(search))
            {
                var s = search.Trim().ToLower();
                q = q.Where(l => l.Name.ToLower().Contains(s) || l.Company.ToLower().Contains(s)
                    || l.Email.ToLower().Contains(s) || l.Title.ToLower().Contains(s));
            }

            var items = await ToSummariesAsync(await q.ToListAsync(), user);
            return WsResult<List<LeadSummaryDto>>.Ok(items.OrderByDescending(i => i.PickedUpAt ?? i.CreatedAt).ToList());
        }

        public async Task<WsResult<LeadDetailDto>> GetAsync(CurrentUser user, Guid id, int? historyLimit = null)
        {
            if (historyLimit is < 1 or > 100) return WsResult<LeadDetailDto>.Fail(400, "historyLimit must be between 1 and 100.");
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadDetailDto>();
            if (!CanSee(lead, user)) return WsResult<LeadDetailDto>.Fail(403, "You do not have access to this lead.");
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(lead, user, historyLimit));
        }

        // ---------- commands ----------

        public async Task<WsResult<LeadDetailDto>> PickUpAsync(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadDetailDto>();
            if (lead.OwnerUserId == user.Id) return WsResult<LeadDetailDto>.Fail(409, "This lead is already on your work bench.");
            if (lead.ArchivedAt != null) return WsResult<LeadDetailDto>.Fail(409, "This lead is archived. Restore it first.");
            if (lead.DndAt != null) return WsResult<LeadDetailDto>.Fail(409, "This lead is on the Do Not Disturb list and cannot be picked up.");
            if (lead.OwnerUserId != null || !MarketingValues.IsOpen(lead.Stage)) return AlreadyTaken();

            var now = Now;
            await using var tx = await _db.Database.BeginTransactionAsync();
            // Claim atomically (UPDATE ... WHERE owner IS NULL) so two people can never both pick the same lead up.
            var claimed = await _db.Leads
                .Where(l => l.Id == id && l.OwnerUserId == null && l.Stage != MarketingValues.Closed && l.ArchivedAt == null && l.DndAt == null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(l => l.OwnerUserId, (int?)user.Id)
                    .SetProperty(l => l.PickedUpAt, (DateTime?)now)
                    .SetProperty(l => l.UpdatedAt, now));
            if (claimed != 1) return AlreadyTaken();

            AddEntry(id, "Picked up", now, user, text: "Moved to your work bench.");
            AddActivity($"{user.Name} picked up {lead.Name}", now, user);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            var fresh = await _db.Leads.AsNoTracking().FirstAsync(l => l.Id == id);
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(fresh, user), "Moved to your work bench.");
        }

        public const int MaxPickUpBatch = 200;
        public const string SavedStage = "Save to DB";

        /// <summary>Picks up several queue leads in one action. Each lead is claimed atomically; leads that cannot be taken are reported in skipped, the rest still move.</summary>
        public async Task<WsResult<BulkPickUpResultDto>> PickUpManyAsync(CurrentUser user, IReadOnlyCollection<Guid>? ids)
        {
            var wanted = (ids ?? []).Where(i => i != Guid.Empty).Distinct().ToList();
            if (wanted.Count == 0) return WsResult<BulkPickUpResultDto>.Fail(400, "Select at least one lead.");
            if (wanted.Count > MaxPickUpBatch) return WsResult<BulkPickUpResultDto>.Fail(400, $"You can add at most {MaxPickUpBatch} leads at once.");

            var found = await _db.Leads.AsNoTracking().Where(l => wanted.Contains(l.Id)).ToListAsync();
            var result = new BulkPickUpResultDto { Requested = wanted.Count };
            foreach (var id in wanted.Where(w => found.All(f => f.Id != w)))
                result.Skipped.Add(new BulkPickUpSkippedDto { Id = id, Reason = "Lead not found." });

            var now = Now;
            var claimedIds = new List<Guid>();
            await using var tx = await _db.Database.BeginTransactionAsync();
            foreach (var lead in found)
            {
                string? reason =
                    lead.OwnerUserId == user.Id ? "Already on your work bench."
                    : lead.ArchivedAt != null ? "Archived."
                    : lead.DndAt != null ? "On the Do Not Disturb list."
                    : lead.OwnerUserId != null || !MarketingValues.IsOpen(lead.Stage) ? "Already picked up by someone else."
                    : null;
                if (reason == null)
                {
                    var claimed = await _db.Leads
                        .Where(l => l.Id == lead.Id && l.OwnerUserId == null && l.Stage != MarketingValues.Closed && l.ArchivedAt == null && l.DndAt == null)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(l => l.OwnerUserId, (int?)user.Id)
                            .SetProperty(l => l.PickedUpAt, (DateTime?)now)
                            .SetProperty(l => l.UpdatedAt, now));
                    if (claimed != 1) reason = "Already picked up by someone else.";
                }
                if (reason != null) { result.Skipped.Add(new BulkPickUpSkippedDto { Id = lead.Id, Reason = reason }); continue; }
                AddEntry(lead.Id, "Picked up", now, user, text: "Moved to your work bench.");
                claimedIds.Add(lead.Id);
            }
            if (claimedIds.Count > 0) AddActivity($"{user.Name} picked up {claimedIds.Count} lead{(claimedIds.Count == 1 ? "" : "s")}", now, user);
            await _db.SaveChangesAsync();
            await tx.CommitAsync();

            var fresh = await _db.Leads.AsNoTracking().Where(l => claimedIds.Contains(l.Id)).ToListAsync();
            result.Leads = await ToSummariesAsync(fresh, user);
            result.PickedUp = result.Leads.Count;
            return WsResult<BulkPickUpResultDto>.Ok(result,
                result.PickedUp == 0 ? "No leads were added to your work bench." : $"{result.PickedUp} lead{(result.PickedUp == 1 ? "" : "s")} added to your work bench.");
        }

        /// <summary>Workbench → Database: for leads the team could not reach. Everything on the lead (details, history, files) is kept, plus when/who/why it was saved; it leaves the active workbench and shows in the Database tab.</summary>
        public async Task<WsResult<LeadSummaryDto>> SaveToDatabaseAsync(CurrentUser user, Guid id, string? reason)
        {
            reason = Clean(reason);
            if (reason != null && reason.Length > MaxDndReason) return WsResult<LeadSummaryDto>.Fail(400, $"The reason is too long (max {MaxDndReason} characters).");
            var (lead, error) = await LoadOwnedAsync<LeadSummaryDto>(user, id);
            if (error != null) return error;
            if (lead!.Stage == SavedStage) return WsResult<LeadSummaryDto>.Fail(409, "This lead is already saved to the database.");
            if (!MarketingValues.IsOpen(lead.Stage)) return WsResult<LeadSummaryDto>.Fail(409, "A closed lead cannot be saved to the database. Reopen it first.");
            if (lead.DndAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is on the Do Not Disturb list.");

            var now = Now;
            var old = lead.Stage;
            lead.Stage = SavedStage;
            lead.SavedAt = now;
            lead.SavedByUserId = user.Id;
            lead.SavedReason = reason;
            lead.UpdatedAt = now;
            AddEntry(lead.Id, "Status", now, user, text: $"{old} → {SavedStage}" + (reason != null ? $" ({reason})" : " (saved to database)"));
            AddActivity($"{user.Name} saved {lead.Name} to the database", now, user);
            await _db.SaveChangesAsync();
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([lead], user))[0], "Saved to the database.");
        }

        /// <summary>Database → Workbench: any marketing user can take a saved lead back onto their own work bench (stage New, saved info cleared, history kept).</summary>
        public async Task<WsResult<LeadSummaryDto>> RestoreFromDatabaseAsync(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<LeadSummaryDto>();
            if (lead.Stage != SavedStage) return WsResult<LeadSummaryDto>.Fail(409, "This lead is not saved in the database.");
            if (lead.ArchivedAt != null) return WsResult<LeadSummaryDto>.Fail(409, "This lead is archived. Restore it first.");

            var now = Now;
            lead.Stage = "New";
            lead.SavedAt = null; lead.SavedByUserId = null; lead.SavedReason = null;
            lead.OwnerUserId = user.Id;
            lead.PickedUpAt = now;
            lead.UpdatedAt = now;
            AddEntry(lead.Id, "Status", now, user, text: $"{SavedStage} → New (moved back to your work bench)");
            AddActivity($"{user.Name} moved {lead.Name} from the database back to the work bench", now, user);
            await _db.SaveChangesAsync();
            return WsResult<LeadSummaryDto>.Ok((await ToSummariesAsync([lead], user))[0], "Moved back to your work bench.");
        }

        /// <summary>The Database tab: leads saved to the database (team-wide), most recently saved first. Filters: search, channel, campaign, temperature, month (of saved date); mineOnly = only ones I saved.</summary>
        public async Task<WsResult<List<LeadSummaryDto>>> SavedAsync(CurrentUser user, QueueQuery query, bool mineOnly = false)
        {
            var bad = Validate(query.Channel, MarketingValues.Channels, "channel")
                ?? Validate(query.Campaign, MarketingValues.Campaigns, "campaign")
                ?? Validate(query.Temperature, MarketingValues.Temperatures, "temperature");
            if (bad != null) return WsResult<List<LeadSummaryDto>>.Fail(400, bad);

            var q = _db.Leads.AsNoTracking().Where(l => l.Stage == SavedStage && l.ArchivedAt == null && l.DndAt == null);
            if (mineOnly) q = q.Where(l => l.SavedByUserId == user.Id);
            if (!string.IsNullOrWhiteSpace(query.Month))
            {
                if (!DateTime.TryParseExact(query.Month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var from))
                    return WsResult<List<LeadSummaryDto>>.Fail(400, "month must be in yyyy-MM format, e.g. 2026-11.");
                var to = from.AddMonths(1);
                q = q.Where(l => l.SavedAt >= from && l.SavedAt < to);
            }
            if (!string.IsNullOrWhiteSpace(query.Search))
            {
                var s = query.Search.Trim().ToLower();
                q = q.Where(l => l.Name.ToLower().Contains(s) || l.Company.ToLower().Contains(s) || l.Email.ToLower().Contains(s) || l.Title.ToLower().Contains(s)
                    || (l.PossibleEmail != null && l.PossibleEmail.ToLower().Contains(s)) || (l.OrgEmail != null && l.OrgEmail.ToLower().Contains(s)));
            }
            if (!string.IsNullOrWhiteSpace(query.Channel)) q = q.Where(l => l.Channel == query.Channel);
            if (!string.IsNullOrWhiteSpace(query.Campaign)) q = q.Where(l => l.Campaign == query.Campaign);
            if (query.Temperature == "Hot") q = q.Where(l => l.Score >= 70);
            else if (query.Temperature == "Warm") q = q.Where(l => l.Score >= 40 && l.Score < 70);
            else if (query.Temperature == "Cold") q = q.Where(l => l.Score < 40);

            var items = await ToSummariesAsync(await q.ToListAsync(), user);
            return WsResult<List<LeadSummaryDto>>.Ok(items.OrderByDescending(i => i.SavedAt ?? i.UpdatedAt).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList());
        }

        public async Task<WsResult<LeadSummaryDto>> ReturnAsync(CurrentUser user, Guid id)
        {
            var (lead, error) = await LoadOwnedAsync<LeadSummaryDto>(user, id);
            if (error != null) return error;
            if (lead!.Stage == SavedStage) return WsResult<LeadSummaryDto>.Fail(409, "A lead saved to the database cannot be returned to the queue. Change its status first.");
            if (!MarketingValues.IsOpen(lead!.Stage)) return WsResult<LeadSummaryDto>.Fail(409, "A closed lead cannot be returned. Reopen it first.");

            var now = Now;
            lead.OwnerUserId = null;
            lead.PickedUpAt = null;
            lead.UpdatedAt = now;
            AddEntry(lead.Id, "Returned", now, user, text: "Returned to the work queue.");
            AddActivity($"{user.Name} returned {lead.Name} to the queue", now, user);
            await _db.SaveChangesAsync();

            var summary = (await ToSummariesAsync([lead], user))[0];
            return WsResult<LeadSummaryDto>.Ok(summary, "Returned to the work queue.");
        }

        public async Task<WsResult<LeadDetailDto>> SetStageAsync(CurrentUser user, Guid id, string? stage)
        {
            var (lead, error) = await LoadOwnedAsync<LeadDetailDto>(user, id);
            if (error != null) return error;
            if (string.IsNullOrWhiteSpace(stage) || !MarketingValues.Stages.Contains(stage))
                return WsResult<LeadDetailDto>.Fail(400, $"Stage must be one of: {string.Join(", ", MarketingValues.Stages)}.");
            if (stage == MarketingValues.Closed)
                return WsResult<LeadDetailDto>.Fail(400, "Use the close action to close a lead.");

            if (stage != lead!.Stage)
            {
                var now = Now;
                var old = lead.Stage;
                lead.Stage = stage;
                lead.CloseReason = null; // reopening a closed lead clears the reason
                lead.UpdatedAt = now;
                AddEntry(lead.Id, "Status", now, user, text: $"{old} → {stage}");
                AddActivity($"{lead.Name} moved {old} → {stage}", now, user);
                await _db.SaveChangesAsync();
            }
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(lead, user));
        }

        public async Task<WsResult<LeadDetailDto>> SetScoreAsync(CurrentUser user, Guid id, int score)
        {
            var (lead, error) = await LoadOwnedAsync<LeadDetailDto>(user, id);
            if (error != null) return error;

            var clamped = Math.Clamp(score, 0, 100);
            if (clamped != lead!.Score)
            {
                var now = Now;
                var old = lead.Score;
                lead.Score = clamped;
                lead.UpdatedAt = now;
                AddEntry(lead.Id, "Score", now, user, text: $"{old} → {clamped}");
                AddActivity($"{lead.Name} score {old} → {clamped}", now, user);
                await _db.SaveChangesAsync();
            }
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(lead, user));
        }

        public async Task<WsResult<LeadDetailDto>> CloseAsync(CurrentUser user, Guid id, string? reason)
        {
            var (lead, error) = await LoadOwnedAsync<LeadDetailDto>(user, id);
            if (error != null) return error;
            if (string.IsNullOrWhiteSpace(reason) || !MarketingValues.CloseReasons.Contains(reason))
                return WsResult<LeadDetailDto>.Fail(400, $"Reason must be one of: {string.Join(", ", MarketingValues.CloseReasons)}.");
            if (!MarketingValues.IsOpen(lead!.Stage)) return WsResult<LeadDetailDto>.Fail(409, "This lead is already closed.");

            var now = Now;
            lead.Stage = MarketingValues.Closed;
            lead.CloseReason = reason;
            lead.UpdatedAt = now;
            AddEntry(lead.Id, "Closed", now, user, text: reason);
            AddActivity($"{lead.Name} closed: {reason}", now, user);
            await _db.SaveChangesAsync();
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(lead, user), "Lead closed.");
        }

        public async Task<WsResult<LeadDetailDto>> AddHistoryAsync(CurrentUser user, Guid id, HistoryInput input)
        {
            var (lead, error) = await LoadOwnedAsync<LeadDetailDto>(user, id);
            if (error != null) return error;

            var now = Now;
            var kind = input.Kind?.Trim();
            if (kind == null || !MarketingValues.LoggableKinds.Contains(kind))
                return Bad($"Kind must be one of: {string.Join(", ", MarketingValues.LoggableKinds)}.");
            if (kind == "Email sent" && lead!.DndAt != null)
                return WsResult<LeadDetailDto>.Fail(409, "This lead is on the Do Not Disturb list and must not be emailed. Remove it from the list first if that is a mistake.");

            var occurredAt = now;
            if (!string.IsNullOrWhiteSpace(input.OccurredAt))
            {
                if (!TryParseUtc(input.OccurredAt, out occurredAt)) return Bad("occurredAt is not a valid date.");
                if (occurredAt > now + FutureTolerance) return Bad("occurredAt cannot be in the future."); // both in UTC
            }

            var subject = Clean(input.Subject);
            var body = Clean(input.Body);
            var text = Clean(input.Text);
            if (subject != null && (subject.Contains('\r') || subject.Contains('\n'))) return Bad("Subject must be a single line.");
            if (subject != null && subject.Length > MaxSubject) return Bad($"Subject is too long (max {MaxSubject} characters).");
            if (body != null && body.Length > MaxBody) return Bad($"Body is too long (max {MaxBody} characters).");
            if (text != null && text.Length > MaxText) return Bad($"Text is too long (max {MaxText} characters).");
            if (kind == "Email sent" && subject == null) return Bad("A subject is required for an email.");
            if (kind != "Email sent" && text == null && input.Files.Count == 0) return Bad("Please write some text or attach a file.");

            var filesError = ValidateFiles(input, out var meta);
            if (filesError != null) return Bad(filesError);

            // Files first (nothing references them yet); they are removed again if the database save fails.
            var stored = new List<string>();
            var entry = AddEntry(lead!.Id, kind, occurredAt, user, subject, body, text);
            try
            {
                for (var i = 0; i < input.Files.Count; i++)
                {
                    var file = input.Files[i];
                    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
                    await using (var content = file.Open())
                        stored.Add(await _files.SaveAsync(content, ext));
                    _db.Attachments.Add(new MkLeadAttachment
                    {
                        Id = Guid.NewGuid(), HistoryEntryId = entry.Id, FileName = DisplayName(file.FileName), ContentType = AllowedExtensions[ext],
                        SizeBytes = file.Length, StoragePath = stored[i], SignedBy = meta[i].SignedBy, SignedAt = meta[i].SignedAt, CreatedAt = now,
                    });
                }

                // automatic stage changes
                string? newStage = null;
                if (kind == "Email sent" && lead.Stage == "New") newStage = "Contacted";
                else if (kind == "Reply received" && lead.Stage is "New" or "Contacted") newStage = "Replied";
                if (newStage != null)
                {
                    var status = AddEntry(lead.Id, "Status", occurredAt, user, text: $"{lead.Stage} → {newStage}");
                    status.CreatedAt = entry.CreatedAt.AddMilliseconds(1); // sorts above the entry that caused it
                    lead.Stage = newStage;
                }

                lead.UpdatedAt = now;
                AddActivity(kind switch
                {
                    "Email sent" => $"Email to {lead.Name}: {subject}",
                    "Reply received" => $"Reply from {lead.Name}",
                    "Call" => $"Call with {lead.Name}",
                    "WhatsApp" => $"WhatsApp with {lead.Name}",
                    "LinkedIn" => $"LinkedIn with {lead.Name}",
                    "Other" => $"Contact with {lead.Name}",
                    _ => $"Note on {lead.Name}",
                }, now, user);
                await _db.SaveChangesAsync();
            }
            catch
            {
                foreach (var name in stored) _files.Delete(name);
                throw;
            }
            return WsResult<LeadDetailDto>.Ok(await ToDetailAsync(lead, user), "Saved.");
        }

        public async Task<WsResult<AttachmentFile>> GetAttachmentAsync(CurrentUser user, Guid attachmentId)
        {
            var row = await (from a in _db.Attachments.AsNoTracking()
                             join h in _db.History.AsNoTracking() on a.HistoryEntryId equals h.Id
                             join l in _db.Leads.AsNoTracking() on h.LeadId equals l.Id
                             where a.Id == attachmentId
                             select new { Attachment = a, Lead = l }).FirstOrDefaultAsync();
            if (row == null) return WsResult<AttachmentFile>.Fail(404, "Attachment not found.");
            if (!CanSee(row.Lead, user)) return WsResult<AttachmentFile>.Fail(403, "You do not have access to this attachment.");

            var stream = _files.Open(row.Attachment.StoragePath);
            if (stream == null)
            {
                _logger.LogError("Attachment {AttachmentId} is in the database but its file {Name} is missing.", row.Attachment.Id, row.Attachment.StoragePath);
                return WsResult<AttachmentFile>.Fail(404, "The file is no longer available.");
            }
            return WsResult<AttachmentFile>.Ok(new AttachmentFile
            {
                Content = stream, ContentType = row.Attachment.ContentType, FileName = row.Attachment.FileName,
            });
        }

        // ---------- helpers ----------

        private static bool CanSee(MkLead lead, CurrentUser user)
            => lead.OwnerUserId == user.Id || (lead.OwnerUserId == null && MarketingValues.IsOpen(lead.Stage)) || lead.DndAt != null || lead.Stage == SavedStage; // the DND list and the Database tab are team-wide

        private static WsResult<T> NotFound<T>() => WsResult<T>.Fail(404, "Lead not found.");
        private static WsResult<LeadDetailDto> AlreadyTaken() => WsResult<LeadDetailDto>.Fail(409, "This lead has already been picked up by someone else.");
        private static WsResult<LeadDetailDto> Bad(string message) => WsResult<LeadDetailDto>.Fail(400, message);

        private static string? Validate(string? value, string[] allowed, string name)
            => string.IsNullOrWhiteSpace(value) || allowed.Contains(value) ? null : $"Invalid {name}: '{value}'.";

        private static IOrderedEnumerable<LeadSummaryDto> Order<TKey>(List<LeadSummaryDto> items, Func<LeadSummaryDto, TKey> key, bool desc)
            => desc ? items.OrderByDescending(key) : items.OrderBy(key);

        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        private static DateTime Utc(DateTime value) => DateTime.SpecifyKind(value, DateTimeKind.Utc);
        private static DateTime? Utc(DateTime? value) => value == null ? null : Utc(value.Value);

        private static bool TryParseUtc(string? text, out DateTime utc)
        {
            utc = default;
            if (!DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)) return false;
            utc = parsed.UtcDateTime;
            return true;
        }

        /// <summary>The file name as shown to users: no path, no control characters, bounded length. Never used on disk.</summary>
        private static string DisplayName(string fileName)
        {
            var name = new string(Path.GetFileName(fileName.Replace('\\', '/')).Where(c => !char.IsControl(c)).ToArray()).Trim();
            if (name.Length == 0) name = "file";
            return name.Length > 200 ? name[^200..] : name;
        }

        private async Task<(MkLead? Lead, WsResult<T>? Error)> LoadOwnedAsync<T>(CurrentUser user, Guid id)
        {
            var lead = await _db.Leads.FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return (null, NotFound<T>());
            if (lead.OwnerUserId != user.Id) return (null, WsResult<T>.Fail(403, NotOnBench));
            return (lead, null);
        }

        private MkLeadHistoryEntry AddEntry(Guid leadId, string kind, DateTime occurredAt, CurrentUser user,
            string? subject = null, string? body = null, string? text = null)
        {
            var entry = new MkLeadHistoryEntry
            {
                Id = Guid.NewGuid(), LeadId = leadId, Kind = kind, OccurredAt = occurredAt, Subject = subject, Body = body, Text = text,
                CreatedByUserId = user.Id, CreatedAt = Now,
            };
            _db.History.Add(entry);
            return entry;
        }

        private void AddActivity(string text, DateTime at, CurrentUser user)
            => _db.Activity.Add(new MkActivity { Id = Guid.NewGuid(), Text = text, At = at, UserId = user.Id });

        private record FileMeta(string? SignedBy, DateTime? SignedAt);
        private record LeadStats(Guid LeadId, DateTime Last, int Emails);

        private static string? ValidateFiles(HistoryInput input, out List<FileMeta> meta)
        {
            meta = [];
            var files = input.Files;
            if (files.Count > MaxFiles) return $"At most {MaxFiles} files at a time.";
            foreach (var file in files)
            {
                var ext = Path.GetExtension(file.FileName);
                if (!AllowedExtensions.ContainsKey(ext))
                    return $"'{DisplayName(file.FileName)}' is not an allowed file type (PDF, images, Office documents, text, CSV or zip).";
                if (file.Length <= 0) return $"'{DisplayName(file.FileName)}' is empty.";
                if (file.Length > MaxFileBytes) return $"'{DisplayName(file.FileName)}' is too large (max {MaxFileBytes / 1024 / 1024} MB per file).";
            }

            var entries = new List<JsonElement>();
            if (!string.IsNullOrWhiteSpace(input.FilesMeta))
            {
                try
                {
                    var doc = JsonDocument.Parse(input.FilesMeta);
                    if (doc.RootElement.ValueKind != JsonValueKind.Array) return "filesMeta must be a JSON array.";
                    entries = doc.RootElement.EnumerateArray().ToList();
                }
                catch (JsonException) { return "filesMeta is not valid JSON."; }
                if (entries.Count != files.Count) return "filesMeta must have one entry per file, in the same order.";
            }

            for (var i = 0; i < files.Count; i++)
            {
                string? signedBy = null;
                DateTime? signedAt = null;
                if (entries.Count > 0 && entries[i].ValueKind == JsonValueKind.Object)
                {
                    if (entries[i].TryGetProperty("signedBy", out var by) && by.ValueKind == JsonValueKind.String)
                        signedBy = Clean(by.GetString());
                    if (signedBy is { Length: > 200 }) return "signedBy is too long (max 200 characters).";
                    if (entries[i].TryGetProperty("signedAt", out var at) && at.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(at.GetString()))
                    {
                        if (!TryParseUtc(at.GetString(), out var parsed)) return "signedAt is not a valid date.";
                        signedAt = parsed;
                    }
                }
                meta.Add(new FileMeta(signedBy, signedAt));
            }
            return null;
        }

        private async Task<Dictionary<int, string>> NamesAsync(IEnumerable<int> ids)
        {
            var distinct = ids.Distinct().ToList();
            return await _app.Users.AsNoTracking().Where(u => distinct.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name);
        }

        private async Task<List<LeadSummaryDto>> ToSummariesAsync(List<MkLead> leads, CurrentUser user)
        {
            var ids = leads.Select(l => l.Id).ToList();
            var statRows = ids.Count == 0
                ? []
                : await _db.History.AsNoTracking()
                    .Where(h => ids.Contains(h.LeadId) && ContactKinds.Contains(h.Kind))
                    .GroupBy(h => h.LeadId)
                    .Select(g => new LeadStats(g.Key, g.Max(x => x.OccurredAt), g.Count(x => x.Kind == "Email sent")))
                    .ToListAsync();
            var stats = statRows.ToDictionary(x => x.LeadId);
            var names = await NamesAsync(leads.Where(l => l.OwnerUserId != null).Select(l => l.OwnerUserId!.Value)
                .Concat(leads.Where(l => l.ArchivedByUserId != null).Select(l => l.ArchivedByUserId!.Value))
                .Concat(leads.Where(l => l.DndByUserId != null).Select(l => l.DndByUserId!.Value))
                .Concat(leads.Where(l => l.SavedByUserId != null).Select(l => l.SavedByUserId!.Value)));

            return leads.Select(l =>
            {
                stats.TryGetValue(l.Id, out var s);
                return Fill(new LeadSummaryDto(), l, user, names, s?.Last, s?.Emails ?? 0);
            }).ToList();
        }

        private static T Fill<T>(T dto, MkLead l, CurrentUser user, Dictionary<int, string> names, DateTime? lastContact, int emails) where T : LeadSummaryDto
        {
            dto.Id = l.Id; dto.Name = l.Name; dto.Title = l.Title; dto.Company = l.Company; dto.Email = l.Email; dto.Phone = l.Phone;
            dto.OrgPhone = l.OrgPhone; dto.LinkedInUrl = l.LinkedInUrl; dto.PossibleEmail = l.PossibleEmail; dto.OrgEmail = l.OrgEmail;
            dto.Channel = l.Channel; dto.Campaign = l.Campaign; dto.Interest = l.Interest; dto.Score = l.Score;
            dto.Temperature = MarketingValues.TemperatureOf(l.Score); dto.Stage = l.Stage; dto.CloseReason = l.CloseReason; dto.Consent = l.Consent;
            dto.OwnerUserId = l.OwnerUserId?.ToString();
            dto.OwnerName = l.OwnerUserId != null && names.TryGetValue(l.OwnerUserId.Value, out var n) ? n : null;
            dto.IsMine = l.OwnerUserId == user.Id;
            dto.IsDoNotDisturb = l.DndAt != null; dto.DndAt = Utc(l.DndAt); dto.DndReason = l.DndReason;
            dto.DndByName = l.DndByUserId != null && names.TryGetValue(l.DndByUserId.Value, out var db) ? db : null;
            dto.SavedAt = Utc(l.SavedAt); dto.SavedReason = l.SavedReason;
            dto.SavedByName = l.SavedByUserId != null && names.TryGetValue(l.SavedByUserId.Value, out var sb) ? sb : null;
            dto.ArchivedAt = Utc(l.ArchivedAt);
            dto.ArchivedByName = l.ArchivedByUserId != null && names.TryGetValue(l.ArchivedByUserId.Value, out var ab) ? ab : null;
            dto.CreatedAt = Utc(l.CreatedAt); dto.UpdatedAt = Utc(l.UpdatedAt); dto.PickedUpAt = Utc(l.PickedUpAt); dto.LastContactAt = Utc(lastContact); dto.EmailsSent = emails;
            return dto;
        }

        public async Task<WsResult<HistoryPageDto>> HistoryAsync(CurrentUser user, Guid id, int skip, int take, string? kinds)
        {
            if (skip < 0) return WsResult<HistoryPageDto>.Fail(400, "skip cannot be negative.");
            if (take < 1 || take > 100) return WsResult<HistoryPageDto>.Fail(400, "take must be between 1 and 100.");
            var wanted = (kinds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToArray();
            var badKind = wanted.FirstOrDefault(k => !MarketingValues.HistoryKinds.Contains(k));
            if (badKind != null) return WsResult<HistoryPageDto>.Fail(400, $"Unknown kind '{badKind}'. Kinds: {string.Join(", ", MarketingValues.HistoryKinds)}.");

            var lead = await _db.Leads.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
            if (lead == null) return NotFound<HistoryPageDto>();
            if (!CanSee(lead, user)) return WsResult<HistoryPageDto>.Fail(403, "You do not have access to this lead.");

            var q = _db.History.AsNoTracking().Include(h => h.Attachments).Where(h => h.LeadId == id);
            if (wanted.Length > 0) q = q.Where(h => wanted.Contains(h.Kind));
            var entries = (await q.ToListAsync()).OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.CreatedAt).ToList();

            var page = entries.Skip(skip).Take(take).ToList();
            var names = await NamesAsync(page.Where(e => e.CreatedByUserId != null).Select(e => e.CreatedByUserId!.Value));
            return WsResult<HistoryPageDto>.Ok(new HistoryPageDto
            {
                Total = entries.Count,
                Skip = skip,
                HasMore = skip + page.Count < entries.Count,
                Items = page.Select(e => ToHistoryDto(e, names)).ToList(),
            });
        }

        private static HistoryEntryDto ToHistoryDto(MkLeadHistoryEntry e, Dictionary<int, string> names) => new()
        {
            Id = e.Id, Kind = e.Kind, OccurredAt = Utc(e.OccurredAt), Subject = e.Subject, Body = e.Body, Text = e.Text,
            CreatedByName = e.CreatedByUserId != null && names.TryGetValue(e.CreatedByUserId.Value, out var n) ? n : null,
            Attachments = e.Attachments.OrderBy(a => a.CreatedAt).ThenBy(a => a.FileName).Select(a => new AttachmentDto
            {
                Id = a.Id, FileName = a.FileName, ContentType = a.ContentType, Size = a.SizeBytes,
                SignedBy = a.SignedBy, SignedAt = Utc(a.SignedAt),
            }).ToList(),
        };

        private async Task<LeadDetailDto> ToDetailAsync(MkLead lead, CurrentUser user, int? historyLimit = null)
        {
            var entries = await _db.History.AsNoTracking().Include(h => h.Attachments)
                .Where(h => h.LeadId == lead.Id).ToListAsync();
            entries = entries.OrderByDescending(h => h.OccurredAt).ThenByDescending(h => h.CreatedAt).ToList();

            var contact = entries.Where(e => ContactKinds.Contains(e.Kind)).ToList();
            var names = await NamesAsync(entries.Where(e => e.CreatedByUserId != null).Select(e => e.CreatedByUserId!.Value)
                .Concat(lead.OwnerUserId is int owner ? [owner] : [])
                .Concat(lead.ArchivedByUserId is int archivedBy ? [archivedBy] : [])
                .Concat(lead.DndByUserId is int dndBy ? [dndBy] : []));

            var dto = Fill(new LeadDetailDto(), lead, user, names, contact.Count == 0 ? null : contact.Max(e => e.OccurredAt), entries.Count(e => e.Kind == "Email sent"));
            dto.ImportedFields = ParseAdditionalData(lead.AdditionalData);
            dto.HistoryTotal = entries.Count;
            var shown = historyLimit is int limit ? entries.Take(limit).ToList() : entries;
            dto.HasMoreHistory = shown.Count < entries.Count;
            dto.History = shown.Select(e => ToHistoryDto(e, names)).ToList();
            return dto;
        }
    }
}
