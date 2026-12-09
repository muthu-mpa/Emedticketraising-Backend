using Microsoft.AspNetCore.Http;

namespace TeamTrack.Marketing.Dtos
{
    // ---------- responses (JSON is camelCase) ----------

    public class LookupsDto
    {
        public string[] Stages { get; set; } = [];
        public string[] OpenStages { get; set; } = [];
        public string[] Channels { get; set; } = [];
        public string[] Campaigns { get; set; } = [];
        public string[] Interests { get; set; } = [];
        public string[] CloseReasons { get; set; } = [];
        public string[] HistoryKinds { get; set; } = [];
        public string[] LoggableKinds { get; set; } = [];
        public string[] Temperatures { get; set; } = [];
    }

    public class LeadSummaryDto
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = "";
        public string Title { get; set; } = "";
        public string Company { get; set; } = "";
        public string Email { get; set; } = "";
        public string? Phone { get; set; }
        public string? OrgPhone { get; set; }
        public string? LinkedInUrl { get; set; }
        public string? PossibleEmail { get; set; }
        public string? OrgEmail { get; set; }
        public string Channel { get; set; } = "";
        public string Campaign { get; set; } = "";
        public string Interest { get; set; } = "";
        public int Score { get; set; }
        public string Temperature { get; set; } = "";
        public string Stage { get; set; } = "";
        public string? CloseReason { get; set; }
        public bool Consent { get; set; }
        public string? OwnerUserId { get; set; }
        public string? OwnerName { get; set; }
        public bool IsMine { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? PickedUpAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        public DateTime? LastContactAt { get; set; }
        public int EmailsSent { get; set; }
        /// <summary>Set when the lead is archived (null for active leads).</summary>
        public DateTime? ArchivedAt { get; set; }
        public string? ArchivedByName { get; set; }
        /// <summary>True when the lead is on the Do Not Disturb list (never emailed again).</summary>
        public bool IsDoNotDisturb { get; set; }
        public DateTime? DndAt { get; set; }
        public string? DndReason { get; set; }
        public string? DndByName { get; set; }
        /// <summary>Set when the lead is saved to the database (Database tab); null otherwise.</summary>
        public DateTime? SavedAt { get; set; }
        public string? SavedByName { get; set; }
        public string? SavedReason { get; set; }
    }

    public class LeadDetailDto : LeadSummaryDto
    {
        /// <summary>Every column of the imported Excel row with its original header, in column order (empty for leads not imported from Excel).</summary>
        public List<ImportedFieldDto> ImportedFields { get; set; } = [];
        /// <summary>Newest first.</summary>
        public List<HistoryEntryDto> History { get; set; } = [];
        /// <summary>Total number of history entries of the lead (not just the ones in <see cref="History"/>).</summary>
        public int HistoryTotal { get; set; }
        /// <summary>True when <see cref="History"/> was cut by historyLimit; load the rest from GET /leads/{id}/history.</summary>
        public bool HasMoreHistory { get; set; }
    }

    /// <summary>One page of a lead's history, newest first.</summary>
    public class HistoryPageDto
    {
        public int Total { get; set; }
        public int Skip { get; set; }
        public bool HasMore { get; set; }
        public List<HistoryEntryDto> Items { get; set; } = [];
    }

    public class ImportedFieldDto
    {
        public string Name { get; set; } = "";
        public string Value { get; set; } = "";
    }

    public class HistoryEntryDto
    {
        public Guid Id { get; set; }
        public string Kind { get; set; } = "";
        public DateTime OccurredAt { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? Text { get; set; }
        public string? CreatedByName { get; set; }
        public List<AttachmentDto> Attachments { get; set; } = [];
    }

    public class AttachmentDto
    {
        public Guid Id { get; set; }
        public string FileName { get; set; } = "";
        public string ContentType { get; set; } = "";
        public long Size { get; set; }
        public string? SignedBy { get; set; }
        public DateTime? SignedAt { get; set; }
    }

    /// <summary>One row of the upload history.</summary>
    public class ImportHistoryDto
    {
        public Guid Id { get; set; }
        public string FileName { get; set; } = "";
        public long SizeBytes { get; set; }
        public string? UploadedByName { get; set; }
        public DateTime UploadedAt { get; set; }
        public int TotalRows { get; set; }
        public int Imported { get; set; }
        public int Skipped { get; set; }
        public int Duplicates { get; set; }
        /// <summary>Leads of this upload that still exist (some may have been removed, or moved to a work bench).</summary>
        public int Remaining { get; set; }
        /// <summary>Leads of this upload that can still be archived with the file (untouched, still in the queue).</summary>
        public int Archivable { get; set; }
        /// <summary>True when the file is archived (listed in the Archive tab).</summary>
        public bool Archived { get; set; }
        public DateTime? ArchivedAt { get; set; }
        public string? ArchivedByName { get; set; }
        public bool CanArchive { get; set; }
        /// <summary>True when the original Excel file is stored and can be downloaded (also after an undo).</summary>
        public bool HasFile { get; set; }
    }

    public class ArchiveImportResultDto
    {
        public Guid ImportId { get; set; }
        public string FileName { get; set; } = "";
        /// <summary>Leads archived together with the file.</summary>
        public int Archived { get; set; }
        /// <summary>Leads left in place because someone already started working on them.</summary>
        public int Kept { get; set; }
        /// <summary>Leads brought back by a restore.</summary>
        public int Restored { get; set; }
    }

    public class LeadImportResultDto
    {
        public Guid ImportId { get; set; }
        public string FileName { get; set; } = "";
        public int TotalRows { get; set; }
        public int Imported { get; set; }
        public int Skipped { get; set; }
        public int Duplicates { get; set; }
        public int EmptyRows { get; set; }
        /// <summary>Up to 20 short explanations such as "Row 7: no Contact Name".</summary>
        public List<string> Issues { get; set; } = [];
    }

    public class DashboardDto
    {
        public int LeadsTracked { get; set; }
        public int EmailsSent { get; set; }
        public int WaitingInQueue { get; set; }
        /// <summary>Archived leads (shown in the Archive tab).</summary>
        public int Archived { get; set; }
        /// <summary>Leads on the Do Not Disturb list.</summary>
        public int DoNotDisturb { get; set; }
        /// <summary>Leads saved to the database (Database tab).</summary>
        public int SavedToDb { get; set; }
        public int OnMyBench { get; set; }
        /// <summary>Leads with a reply ÷ leads with an email sent, as a fraction between 0 and 1 (0 when no emails).</summary>
        public double ReplyRate { get; set; }
        public List<StageCountDto> ByStage { get; set; } = [];
        public List<ChannelCountDto> ByChannel { get; set; } = [];
        public List<TemperatureCountDto> ByTemperature { get; set; } = [];
        public List<CampaignCountDto> ByCampaign { get; set; } = [];
        public List<ActivityDto> RecentActivity { get; set; } = [];
    }

    /// <summary>The Product Manager's view of the Marketing team (GET /api/dashboard/marketing).</summary>
    public class MarketingTeamDashboardDto
    {
        /// <summary>The period the activity figures cover (UTC). Null = all time.</summary>
        public DateTime? From { get; set; }
        public DateTime? To { get; set; }
        public int TeamSize { get; set; }
        public int LeadsTracked { get; set; }
        public int WaitingInQueue { get; set; }
        public int InProgress { get; set; }
        public int Closed { get; set; }
        public int CustomersWon { get; set; }
        public int Archived { get; set; }
        public int DoNotDisturb { get; set; }
        /// <summary>Leads saved to the database (Database tab).</summary>
        public int SavedToDb { get; set; }
        /// <summary>Emails sent in the period.</summary>
        public int EmailsSent { get; set; }
        public int Replies { get; set; }
        public int Calls { get; set; }
        /// <summary>Leads with a reply ÷ leads with an email, fraction 0..1.</summary>
        public double ReplyRate { get; set; }
        public List<StageCountDto> ByStage { get; set; } = [];
        public List<ChannelCountDto> ByChannel { get; set; } = [];
        public List<TemperatureCountDto> ByTemperature { get; set; } = [];
        public List<CampaignCountDto> ByCampaign { get; set; } = [];
        public List<MarketingMemberStatsDto> Members { get; set; } = [];
        public List<ActivityDto> RecentActivity { get; set; } = [];
    }

    public class MarketingMemberStatsDto
    {
        public int UserId { get; set; }
        public string Name { get; set; } = "";
        public string? ProfilePicture { get; set; }
        /// <summary>Open leads currently on this person's work bench.</summary>
        public int OnBench { get; set; }
        public int HotLeads { get; set; }
        public int LeadsPickedUp { get; set; }
        public int CustomersWon { get; set; }
        public int ClosedLeads { get; set; }
        public int EmailsSent { get; set; }
        public int Replies { get; set; }
        public int Calls { get; set; }
        public DateTime? LastActivityAt { get; set; }
    }

    public class StageCountDto { public string Stage { get; set; } = ""; public int Count { get; set; } }
    public class ChannelCountDto { public string Channel { get; set; } = ""; public int Count { get; set; } }
    public class TemperatureCountDto { public string Temperature { get; set; } = ""; public int Count { get; set; } }
    public class CampaignCountDto { public string Campaign { get; set; } = ""; public int Leads { get; set; } public int Emails { get; set; } }
    public class ActivityDto { public string Text { get; set; } = ""; public DateTime At { get; set; } }

    // ---------- requests ----------

    public class StageInput { public string? Stage { get; set; } }
    public class PickUpManyInput { public List<Guid>? Ids { get; set; } }

    public class BulkPickUpResultDto
    {
        public int Requested { get; set; }
        public int PickedUp { get; set; }
        public List<LeadSummaryDto> Leads { get; set; } = [];
        public List<BulkPickUpSkippedDto> Skipped { get; set; } = [];
    }
    public class BulkPickUpSkippedDto { public Guid Id { get; set; } public string Reason { get; set; } = ""; }
    public class ScoreInput { public int Score { get; set; } }
    public class DateInput { public string? Date { get; set; } }
    public class DndInput { public string? Reason { get; set; } }
    public class SaveToDbInput { public string? Reason { get; set; } }

    /// <summary>A lead typed in by hand. Same fields as the Excel import sheet.</summary>
    public class ManualLeadInput
    {
        /// <summary>"Organization" column. Required.</summary>
        public string? Organization { get; set; }
        /// <summary>"Contact Name" column. Required.</summary>
        public string? ContactName { get; set; }
        /// <summary>"Title / Role" column.</summary>
        public string? Title { get; set; }
        /// <summary>"ORG PHONE" column.</summary>
        public string? OrgPhone { get; set; }
        /// <summary>"Contact Number" column (the lead's own phone).</summary>
        public string? ContactNumber { get; set; }
        /// <summary>"EXACT LinkedIn URL" column.</summary>
        public string? LinkedInUrl { get; set; }
        /// <summary>"EMAIL (POSSIBLE)" column.</summary>
        public string? Email { get; set; }
        /// <summary>"ORG EMAIL" column.</summary>
        public string? OrgEmail { get; set; }
    }
    public class CloseInput { public string? Reason { get; set; } }

    /// <summary>The queue's filters, already parsed from the query string.</summary>
    public class QueueQuery
    {
        public string? Search { get; set; }
        public string? Channel { get; set; }
        public string? Campaign { get; set; }
        public string? Temperature { get; set; }
        public string? Stage { get; set; }
        /// <summary>Month the lead was created, "yyyy-MM" (e.g. 2026-11).</summary>
        public string? Month { get; set; }
        public string? Sort { get; set; }
        public string? Dir { get; set; }
    }

    /// <summary>multipart/form-data of POST /leads/{id}/history.</summary>
    public class HistoryForm
    {
        public string? Kind { get; set; }
        public string? OccurredAt { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? Text { get; set; }
        public List<IFormFile>? Files { get; set; }
        /// <summary>JSON array, same order as Files: [{ "fileName": "x-signed.pdf", "signedBy": "Priya Raman", "signedAt": "iso" }]</summary>
        public string? FilesMeta { get; set; }
    }

    /// <summary>The service-side view of an uploaded file, so the service never depends on IFormFile.</summary>
    public sealed record IncomingFile(string FileName, long Length, Func<Stream> Open);

    public class HistoryInput
    {
        public string? Kind { get; set; }
        public string? OccurredAt { get; set; }
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? Text { get; set; }
        public List<IncomingFile> Files { get; set; } = [];
        public string? FilesMeta { get; set; }
    }

    /// <summary>A stored attachment ready to be streamed back.</summary>
    public sealed class AttachmentFile
    {
        public Stream Content { get; init; } = Stream.Null;
        public string ContentType { get; init; } = "";
        public string FileName { get; init; } = "";
    }
}
