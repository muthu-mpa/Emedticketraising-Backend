using Microsoft.EntityFrameworkCore;
using TeamTrack.Marketing.Data;
using TeamTrack.Services;

namespace TeamTrack.Marketing.Services
{
    /// <summary>An email address is blocked when any lead on the Do Not Disturb list has it (as email, possible email or org email).</summary>
    public class DoNotDisturbCheck : IDoNotDisturbCheck
    {
        private readonly MarketingDbContext _db;
        private readonly MarketingState _state;
        private readonly ILogger<DoNotDisturbCheck> _logger;

        public DoNotDisturbCheck(MarketingDbContext db, MarketingState state, ILogger<DoNotDisturbCheck> logger)
        {
            _db = db;
            _state = state;
            _logger = logger;
        }

        public async Task<bool> IsBlockedAsync(string? email)
        {
            if (string.IsNullOrWhiteSpace(email) || !_state.SchemaReady) return false;
            var e = email.Trim().ToLowerInvariant();
            try
            {
                return await _db.Leads.AsNoTracking().AnyAsync(l => l.DndAt != null
                    && (l.Email.ToLower() == e || (l.PossibleEmail != null && l.PossibleEmail.ToLower() == e) || (l.OrgEmail != null && l.OrgEmail.ToLower() == e)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Checking the Do Not Disturb list failed.");
                throw; // fail closed: better to stop a send than to email someone who asked not to be contacted
            }
        }
    }
}
