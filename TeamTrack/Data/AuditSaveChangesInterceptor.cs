using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using TeamTrack.Models;

namespace TeamTrack.Data
{
    /// <summary>
    /// Records who created / changed / deleted what. Registered scoped, so the pending list belongs to one request's context.
    /// </summary>
    public class AuditSaveChangesInterceptor : SaveChangesInterceptor
    {
        // Not audited: the log itself, and tables that are already their own history or are pure noise / secrets.
        private static readonly HashSet<Type> Skipped = new()
        {
            typeof(AuditLog), typeof(WorkItemActivityLog), typeof(UserOtp), typeof(UserExportPreference)
        };
        private static readonly string[] Sensitive = { "password", "token", "otp", "secret" };

        private readonly IHttpContextAccessor _http;
        private readonly List<Pending> _pending = new();
        private bool _writing;

        public AuditSaveChangesInterceptor(IHttpContextAccessor http) => _http = http;

        private sealed record Pending(EntityEntry Entry, string Action, string? Old, string? New);

        public override InterceptionResult<int> SavingChanges(DbContextEventData e, InterceptionResult<int> result)
        {
            Capture(e.Context);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData e, InterceptionResult<int> result, CancellationToken ct = default)
        {
            Capture(e.Context);
            return ValueTask.FromResult(result);
        }

        public override int SavedChanges(SaveChangesCompletedEventData e, int result)
        {
            Flush(e.Context, async: false, default).GetAwaiter().GetResult();
            return result;
        }

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData e, int result, CancellationToken ct = default)
        {
            await Flush(e.Context, async: true, ct);
            return result;
        }

        public override void SaveChangesFailed(DbContextErrorEventData e) => _pending.Clear();
        public override Task SaveChangesFailedAsync(DbContextErrorEventData e, CancellationToken ct = default)
        {
            _pending.Clear();
            return Task.CompletedTask;
        }

        private void Capture(DbContext? db)
        {
            if (db == null || _writing) return;
            _pending.Clear();

            foreach (var entry in db.ChangeTracker.Entries().ToList())
            {
                if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
                if (Skipped.Contains(entry.Metadata.ClrType)) continue;

                string action = entry.State switch
                {
                    EntityState.Added => "Created",
                    EntityState.Deleted => "Deleted",
                    _ => "Updated"
                };

                var oldVals = new Dictionary<string, object?>();
                var newVals = new Dictionary<string, object?>();
                foreach (var p in entry.Properties)
                {
                    if (p.Metadata.IsPrimaryKey() && entry.State == EntityState.Added) continue;
                    var name = p.Metadata.Name;
                    var hidden = Sensitive.Any(s => name.Contains(s, StringComparison.OrdinalIgnoreCase));
                    if (entry.State == EntityState.Modified && !p.IsModified) continue;
                    if (entry.State == EntityState.Added) newVals[name] = hidden ? "***" : p.CurrentValue;
                    else if (entry.State == EntityState.Deleted) oldVals[name] = hidden ? "***" : p.OriginalValue;
                    else
                    {
                        if (Equals(p.OriginalValue, p.CurrentValue)) continue;
                        oldVals[name] = hidden ? "***" : p.OriginalValue;
                        newVals[name] = hidden ? "***" : p.CurrentValue;
                    }
                }
                if (action == "Updated" && newVals.Count == 0) continue;

                _pending.Add(new Pending(entry, action,
                    oldVals.Count > 0 ? JsonSerializer.Serialize(oldVals) : null,
                    newVals.Count > 0 ? JsonSerializer.Serialize(newVals) : null));
            }
        }

        private async Task Flush(DbContext? db, bool async, CancellationToken ct)
        {
            if (db == null || _writing || _pending.Count == 0) return;

            var ctx = _http.HttpContext;
            int? userId = int.TryParse(ctx?.User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
            var userName = ctx?.User.FindFirstValue(ClaimTypes.Name) ?? ctx?.User.FindFirstValue(ClaimTypes.Email);
            var ip = ctx?.Connection.RemoteIpAddress?.ToString();
            var now = DateTime.UtcNow;

            foreach (var p in _pending)
            {
                // Primary key is only known now for newly inserted rows
                var key = p.Entry.Metadata.FindPrimaryKey();
                var entityId = key == null ? null : string.Join(",", key.Properties.Select(k => p.Entry.Property(k.Name).CurrentValue));
                db.Set<AuditLog>().Add(new AuditLog
                {
                    UserId = userId,
                    UserName = userName,
                    Action = p.Action,
                    EntityType = p.Entry.Metadata.ClrType.Name,
                    EntityId = entityId,
                    OldValues = p.Old,
                    NewValues = p.New,
                    IpAddress = ip,
                    Timestamp = now
                });
            }
            _pending.Clear();

            _writing = true;
            try
            {
                if (async) await db.SaveChangesAsync(ct); else db.SaveChanges();
            }
            catch (Exception ex)
            {
                // Auditing must never break the real request
                Console.WriteLine($"Audit log write failed: {ex.Message}");
                foreach (var e in db.ChangeTracker.Entries<AuditLog>().ToList()) e.State = EntityState.Detached;
            }
            finally { _writing = false; }
        }
    }
}
