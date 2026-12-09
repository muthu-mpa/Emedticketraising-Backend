using System;

namespace TeamTrack.Models
{
    /// <summary>One row per created / updated / deleted record, written automatically on every SaveChanges.</summary>
    public class AuditLog
    {
        public long Id { get; set; }
        public int? UserId { get; set; }
        public string? UserName { get; set; }
        public string Action { get; set; } = string.Empty;      // Created | Updated | Deleted
        public string EntityType { get; set; } = string.Empty;  // e.g. Product, WorkItem
        public string? EntityId { get; set; }
        public string? OldValues { get; set; }                  // JSON, changed properties only
        public string? NewValues { get; set; }                  // JSON
        public string? IpAddress { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}
