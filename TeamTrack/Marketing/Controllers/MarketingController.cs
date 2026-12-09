using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamTrack.DTOs;
using TeamTrack.Marketing.Dtos;
using TeamTrack.Marketing.Services;
using TeamTrack.Workspace.Services;

namespace TeamTrack.Marketing.Controllers
{
    /// <summary>
    /// The Lead Desk API. Every answer is the usual ApiResponse envelope with the real HTTP status
    /// (400 validation, 403 not the owner / wrong role, 404, 409 already picked up), except the attachment download,
    /// which is the raw file. There is deliberately no [ApiController] here: it would turn binding errors into
    /// ProblemDetails, and the frontend's API client expects the envelope everywhere.
    /// </summary>
    [Authorize(Roles = Role)]
    [MarketingEnabled]
    [Route("api/marketing")]
    public class MarketingController : ControllerBase
    {
        public const string Role = "Marketing";
        public const long MaxUploadRequestBytes = 5 * MarketingService.MaxFileBytes + 1024 * 1024;

        private readonly IMarketingService _marketing;
        public MarketingController(IMarketingService marketing) => _marketing = marketing;

        private CurrentUser Me => CurrentUser.From(User);

        private IActionResult Respond<T>(WsResult<T> result)
            => result.Success
                ? Ok(ApiResponse<T>.SuccessResponse(result.Data!, result.Message))
                : StatusCode(result.Status, ApiResponse<T>.FailureResponse(result.Message));

        private IActionResult BadBody() => StatusCode(400, ApiResponse<string>.FailureResponse("The request body is missing or not valid."));

        [HttpGet("lookups")]
        public IActionResult Lookups() => Ok(ApiResponse<LookupsDto>.SuccessResponse(_marketing.Lookups()));

        [HttpGet("dashboard")]
        public async Task<IActionResult> Dashboard() => Respond(await _marketing.DashboardAsync(Me));

        [HttpGet("leads/queue")]
        public async Task<IActionResult> Queue([FromQuery] string? search, [FromQuery] string? channel, [FromQuery] string? campaign,
            [FromQuery] string? temperature, [FromQuery] string? stage, [FromQuery] string? month, [FromQuery] string? sort, [FromQuery] string? dir)
            => Respond(await _marketing.QueueAsync(Me, new QueueQuery
            { Search = search, Channel = channel, Campaign = campaign, Temperature = temperature, Stage = stage, Month = month, Sort = sort, Dir = dir }));

        /// <summary>Imports leads from an Excel file (.xlsx or .xls, form field "file") into the work queue.</summary>
        [HttpPost("leads/import")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MarketingService.MaxImportBytes + 1024 * 1024)]
        public async Task<IActionResult> Import(IFormFile? file)
        {
            if (file == null) return StatusCode(400, ApiResponse<string>.FailureResponse("Choose an Excel file to upload."));
            return Respond(await _marketing.ImportAsync(Me, new IncomingFile(file.FileName, file.Length, file.OpenReadStream)));
        }

        /// <summary>The upload history (newest first), each with what can still be undone.</summary>
        [HttpGet("leads/imports")]
        public async Task<IActionResult> Imports([FromQuery] bool archived = false) => Respond(await _marketing.ImportsAsync(Me, archived));

        /// <summary>Archives an uploaded file with its leads that are still untouched in the queue (nothing is deleted).</summary>
        [HttpPost("leads/imports/{id:guid}/archive")]
        public async Task<IActionResult> ArchiveImport(Guid id) => Respond(await _marketing.ArchiveImportAsync(Me, id));

        /// <summary>Brings an archived file and the leads archived with it back to the queue.</summary>
        [HttpPost("leads/imports/{id:guid}/restore")]
        public async Task<IActionResult> RestoreImport(Guid id) => Respond(await _marketing.RestoreImportAsync(Me, id));

        /// <summary>Downloads the original Excel file of an upload (raw file, not the envelope).</summary>
        [HttpGet("leads/imports/{id:guid}/file")]
        public async Task<IActionResult> DownloadImport(Guid id)
        {
            var result = await _marketing.GetImportFileAsync(Me, id);
            if (!result.Success) return Respond(result);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(result.Data!.Content, result.Data.ContentType, result.Data.FileName);
        }

        /// <summary>Adds one lead by hand (same fields as the Excel sheet). It lands in the work queue.</summary>
        [HttpPost("leads")]
        public async Task<IActionResult> CreateLead([FromBody] ManualLeadInput? body)
            => body == null ? BadBody() : Respond(await _marketing.CreateLeadAsync(Me, body));

        /// <summary>Moves a lead to the Do Not Disturb list (asked not to be contacted / unsubscribed). Body: { "reason": "..." } (optional).</summary>
        [HttpPost("leads/{id:guid}/dnd")]
        public async Task<IActionResult> SetDnd(Guid id, [FromBody] DndInput? body)
            => Respond(await _marketing.SetDoNotDisturbAsync(Me, id, body?.Reason));

        /// <summary>Takes a lead off the Do Not Disturb list again.</summary>
        [HttpDelete("leads/{id:guid}/dnd")]
        public async Task<IActionResult> RemoveDnd(Guid id) => Respond(await _marketing.RemoveDoNotDisturbAsync(Me, id));

        /// <summary>The Do Not Disturb list (team-wide), most recently added first.</summary>
        [HttpGet("leads/dnd")]
        public async Task<IActionResult> DndList([FromQuery] string? search) => Respond(await _marketing.DoNotDisturbListAsync(Me, search));

        /// <summary>Archives a lead that is waiting in the work queue (nothing is deleted).</summary>
        [HttpPost("leads/{id:guid}/archive")]
        public async Task<IActionResult> Archive(Guid id) => Respond(await _marketing.ArchiveAsync(Me, id));

        /// <summary>Brings an archived lead back to the work queue.</summary>
        [HttpPost("leads/{id:guid}/restore")]
        public async Task<IActionResult> Restore(Guid id) => Respond(await _marketing.RestoreAsync(Me, id));

        /// <summary>All archived leads, most recently archived first.</summary>
        [HttpGet("leads/archived")]
        public async Task<IActionResult> Archived([FromQuery] string? search) => Respond(await _marketing.ArchivedAsync(Me, search));

        /// <summary>Edits the date (created date, drives "Waiting" and the month filter) of a lead waiting in the queue.</summary>
        [HttpPut("leads/{id:guid}/date")]
        public async Task<IActionResult> SetDate(Guid id, [FromBody] DateInput? body)
            => body == null ? BadBody() : Respond(await _marketing.SetQueueDateAsync(Me, id, body.Date));

        [HttpGet("leads/bench")]
        public async Task<IActionResult> Bench([FromQuery] string? status, [FromQuery] string? search) => Respond(await _marketing.BenchAsync(Me, status, search));

        [HttpGet("leads/{id:guid}")]
        public async Task<IActionResult> Get(Guid id, [FromQuery] int? historyLimit) => Respond(await _marketing.GetAsync(Me, id, historyLimit));

        /// <summary>Pages through a lead's history (newest first). kinds is an optional comma-separated filter, e.g. "Email sent,Reply received".</summary>
        [HttpGet("leads/{id:guid}/history")]
        public async Task<IActionResult> History(Guid id, [FromQuery] int skip = 0, [FromQuery] int take = 20, [FromQuery] string? kinds = null)
            => Respond(await _marketing.HistoryAsync(Me, id, skip, take, kinds));

        /// <summary>Adds several queue leads to my work bench at once. Body: { "ids": [guid, ...] } (max 200). Leads that cannot be taken come back in skipped[].</summary>
        [HttpPost("leads/pick-up")]
        public async Task<IActionResult> PickUpMany([FromBody] PickUpManyInput? body)
            => body == null ? BadBody() : Respond(await _marketing.PickUpManyAsync(Me, body.Ids));

        /// <summary>Moves a work-bench lead to the database (could not be reached). Details and history are kept; it leaves the active work bench.</summary>
        [HttpPost("leads/{id:guid}/save-to-db")]
        public async Task<IActionResult> SaveToDb(Guid id, [FromBody] SaveToDbInput? body = null) => Respond(await _marketing.SaveToDatabaseAsync(Me, id, body?.Reason));

        /// <summary>Database tab → back to my work bench (stage New).</summary>
        [HttpPost("leads/{id:guid}/restore-from-db")]
        public async Task<IActionResult> RestoreFromDb(Guid id) => Respond(await _marketing.RestoreFromDatabaseAsync(Me, id));

        /// <summary>Leads saved to the database (team-wide), most recently saved first.</summary>
        [HttpGet("leads/saved")]
        public async Task<IActionResult> Saved([FromQuery] string? search, [FromQuery] string? channel, [FromQuery] string? campaign,
            [FromQuery] string? temperature, [FromQuery] string? month, [FromQuery] bool mine = false)
            => Respond(await _marketing.SavedAsync(Me, new QueueQuery { Search = search, Channel = channel, Campaign = campaign, Temperature = temperature, Month = month }, mine));

        [HttpPost("leads/{id:guid}/pick-up")]
        public async Task<IActionResult> PickUp(Guid id) => Respond(await _marketing.PickUpAsync(Me, id));

        [HttpPost("leads/{id:guid}/return")]
        public async Task<IActionResult> Return(Guid id) => Respond(await _marketing.ReturnAsync(Me, id));

        [HttpPut("leads/{id:guid}/stage")]
        public async Task<IActionResult> Stage(Guid id, [FromBody] StageInput? body)
            => body == null ? BadBody() : Respond(await _marketing.SetStageAsync(Me, id, body.Stage));

        [HttpPut("leads/{id:guid}/score")]
        public async Task<IActionResult> Score(Guid id, [FromBody] ScoreInput? body)
            => body == null ? BadBody() : Respond(await _marketing.SetScoreAsync(Me, id, body.Score));

        [HttpPost("leads/{id:guid}/close")]
        public async Task<IActionResult> Close(Guid id, [FromBody] CloseInput? body)
            => body == null ? BadBody() : Respond(await _marketing.CloseAsync(Me, id, body.Reason));

        /// <summary>Log an email, reply, call or note, with up to 5 files (10 MB each).</summary>
        [HttpPost("leads/{id:guid}/history")]
        [Consumes("multipart/form-data")]
        [RequestSizeLimit(MaxUploadRequestBytes)]
        public async Task<IActionResult> AddHistory(Guid id, [FromForm] HistoryForm? form)
        {
            if (form == null) return BadBody();
            var input = new HistoryInput
            {
                Kind = form.Kind, OccurredAt = form.OccurredAt, Subject = form.Subject, Body = form.Body, Text = form.Text,
                FilesMeta = form.FilesMeta,
                Files = (form.Files ?? []).Select(f => new IncomingFile(f.FileName, f.Length, f.OpenReadStream)).ToList(),
            };
            return Respond(await _marketing.AddHistoryAsync(Me, id, input));
        }

        /// <summary>The raw file (not the envelope) when the caller may see the lead it belongs to.</summary>
        [HttpGet("attachments/{id:guid}")]
        public async Task<IActionResult> Attachment(Guid id)
        {
            var result = await _marketing.GetAttachmentAsync(Me, id);
            if (!result.Success) return Respond(result);
            Response.Headers["X-Content-Type-Options"] = "nosniff";
            return File(result.Data!.Content, result.Data.ContentType, result.Data.FileName); // sets Content-Disposition: attachment; filename=...
        }
    }
}
