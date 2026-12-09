namespace TeamTrack.Marketing.Models
{
    /// <summary>The fixed value lists of the Lead Desk. Served by GET /api/marketing/lookups and used to validate input.</summary>
    public static class MarketingValues
    {
        public const string Closed = "Closed";

        /// <summary>Stages offered in the Status dropdown. "Closed" is legacy: no longer offered, kept only for leads already closed.</summary>
        public static readonly string[] OpenStages =
            ["New", "Contacted", "Replied", "Interested", "Demo", "Contract", "Pilot", "Client", "Declined (Not Interested)", "Do Not Disturb", "Archive", "Save to DB"];
        public static readonly string[] Stages = [.. OpenStages, "Closed"];
        public static readonly string[] Channels = ["Paid search", "Social ads", "Email", "Webinar", "Content download", "Event", "Organic", "Referral", "Excel import", "Manual entry"];
        public static readonly string[] Campaigns =
            ["Spring product launch", "Q4 webinar series", "Buyer’s guide ebook", "Pricing page retargeting", "SaaS Connect trade show", "Newsletter", "Excel import", "Manual entry"];
        public static readonly string[] Interests = ["Starter plan", "Pro plan", "Enterprise", "Integrations", "Not sure yet"];
        public static readonly string[] CloseReasons = ["Became a customer", "Not interested", "No response", "Wrong contact", "Duplicate"];
        public static readonly string[] HistoryKinds =
            ["Captured", "Picked up", "Status", "Score", "Email sent", "Reply received", "Call", "Note", "WhatsApp", "LinkedIn", "Other", "Do not disturb", "DND removed", "Returned", "Closed"];
        public static readonly string[] LoggableKinds = ["Email sent", "Reply received", "Call", "Note", "WhatsApp", "LinkedIn", "Other"];
        public static readonly string[] Temperatures = ["Hot", "Warm", "Cold"];

        public static bool IsOpen(string stage) => stage != Closed;

        public static string TemperatureOf(int score) => score >= 70 ? "Hot" : score >= 40 ? "Warm" : "Cold";
    }

    public class MkLead
    {
        public Guid Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Title { get; set; } = string.Empty;
        public string Company { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? Phone { get; set; }
        /// <summary>Filled by the Excel import only.</summary>
        public string? OrgPhone { get; set; }
        public string? LinkedInUrl { get; set; }
        public string? PossibleEmail { get; set; }
        public string? OrgEmail { get; set; }
        /// <summary>The complete imported Excel row as JSON [{"name","value"}] (original headers, column order). Never rewritten after import.</summary>
        public string? AdditionalData { get; set; }
        /// <summary>The Excel upload this lead came from (null for leads that were not imported). Used by "undo upload".</summary>
        public Guid? ImportId { get; set; }
        public string Channel { get; set; } = string.Empty;
        public string Campaign { get; set; } = string.Empty;
        public string Interest { get; set; } = string.Empty;
        public int Score { get; set; }
        public string Stage { get; set; } = "New";
        public string? CloseReason { get; set; }
        public bool Consent { get; set; }
        public int? OwnerUserId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? PickedUpAt { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
        /// <summary>Set when the lead was archived out of the work queue (soft delete). Null = active.</summary>
        public DateTime? ArchivedAt { get; set; }
        public int? ArchivedByUserId { get; set; }
        /// <summary>Set when the lead asked not to be contacted / unsubscribed. Such a lead is never emailed again. Null = normal.</summary>
        public DateTime? DndAt { get; set; }
        public int? DndByUserId { get; set; }
        public string? DndReason { get; set; }
        /// <summary>Set when the lead was saved to the database (could not be reached). Null = not saved. The stage is "Save to DB" while set.</summary>
        public DateTime? SavedAt { get; set; }
        public int? SavedByUserId { get; set; }
        public string? SavedReason { get; set; }

        public ICollection<MkLeadHistoryEntry> History { get; set; } = [];
    }

    public class MkLeadHistoryEntry
    {
        public Guid Id { get; set; }
        public Guid LeadId { get; set; }
        public string Kind { get; set; } = string.Empty;
        public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
        public string? Subject { get; set; }
        public string? Body { get; set; }
        public string? Text { get; set; }
        public int? CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public MkLead? Lead { get; set; }
        public ICollection<MkLeadAttachment> Attachments { get; set; } = [];
    }

    public class MkLeadAttachment
    {
        public Guid Id { get; set; }
        public Guid HistoryEntryId { get; set; }
        public string FileName { get; set; } = string.Empty;
        public string ContentType { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        /// <summary>The generated file name inside the marketing storage folder (never the client's name).</summary>
        public string StoragePath { get; set; } = string.Empty;
        public string? SignedBy { get; set; }
        public DateTime? SignedAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public MkLeadHistoryEntry? HistoryEntry { get; set; }
    }

    /// <summary>One Excel upload: the "uploaded files" history shown under the work queue.</summary>
    public class MkLeadImport
    {
        public Guid Id { get; set; }
        public string FileName { get; set; } = string.Empty;
        public long SizeBytes { get; set; }
        public int TotalRows { get; set; }
        public int Imported { get; set; }
        public int Skipped { get; set; }
        public int Duplicates { get; set; }
        public int? UploadedByUserId { get; set; }
        public DateTime UploadedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UndoneAt { get; set; }
        public int? UndoneByUserId { get; set; }
        /// <summary>The stored copy of the uploaded Excel file (null for uploads made before copies were kept).</summary>
        public string? StoragePath { get; set; }
    }

    /// <summary>One line of the dashboard's recent activity.</summary>
    public class MkActivity
    {
        public Guid Id { get; set; }
        public string Text { get; set; } = string.Empty;
        public DateTime At { get; set; } = DateTime.UtcNow;
        public int? UserId { get; set; }
    }
}
