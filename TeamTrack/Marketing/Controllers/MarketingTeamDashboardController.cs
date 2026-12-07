using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamTrack.DTOs;
using TeamTrack.Marketing.Dtos;
using TeamTrack.Marketing.Services;
using TeamTrack.Workspace.Services;

namespace TeamTrack.Marketing.Controllers
{
    /// <summary>The Product Manager's separate dashboard view for the Marketing team. Same envelope and gating as the Lead Desk API.</summary>
    [Authorize(Roles = CurrentUser.PmRole)]
    [MarketingEnabled]
    [Route("api/dashboard/marketing")]
    public class MarketingTeamDashboardController : ControllerBase
    {
        private readonly IMarketingService _marketing;
        public MarketingTeamDashboardController(IMarketingService marketing) => _marketing = marketing;

        /// <summary>Team totals plus one row per marketing person. fromDate/toDate (inclusive, optional) limit the activity figures.</summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] DateTime? fromDate, [FromQuery] DateTime? toDate)
        {
            var result = await _marketing.TeamDashboardAsync(CurrentUser.From(User), fromDate, toDate);
            return result.Success
                ? Ok(ApiResponse<MarketingTeamDashboardDto>.SuccessResponse(result.Data!, "Marketing dashboard fetched successfully"))
                : StatusCode(result.Status, ApiResponse<MarketingTeamDashboardDto>.FailureResponse(result.Message));
        }
    }
}
