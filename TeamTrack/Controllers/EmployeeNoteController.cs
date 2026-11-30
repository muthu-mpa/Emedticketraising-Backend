using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TeamTrack.Data;
using TeamTrack.Models;
using TeamTrack.DTOs;
using Microsoft.EntityFrameworkCore;

namespace TeamTrack.Controllers
{
    [ApiController]
    [Route("api/employees")]
    [Authorize(Roles = "ProductManager,Marketing")]
    public class EmployeeNoteController : ControllerBase
    {
        private readonly AppDbContext _context;

        public EmployeeNoteController(AppDbContext context)
        {
            _context = context;
        }

        /// <summary>Note history of one person, newest first. Same shape as NoteHistory on the PM dashboard.</summary>
        [HttpGet("{employeeId}/notes")]
        public async Task<IActionResult> GetNotes(int employeeId)
        {
            var exists = await _context.Users.AnyAsync(u => u.Id == employeeId && (u.UserType == "Employee" || u.UserType == "Marketing" || u.UserType == "Both"));
            if (!exists)
                return NotFound(ApiResponse<object>.FailureResponse("Employee not found."));

            var notes = await _context.DailyStatusNotes
                .Where(n => n.EmployeeId == employeeId)
                .OrderByDescending(n => n.CreatedAt)
                .Select(n => new DailyStatusNoteDto
                {
                    Id = n.Id,
                    NoteText = n.NoteText,
                    CreatedAt = n.CreatedAt,
                    CreatedByName = n.CreatedBy != null ? n.CreatedBy.Name : "Unknown"
                })
                .ToListAsync();

            return Ok(ApiResponse<List<DailyStatusNoteDto>>.SuccessResponse(notes, "Notes fetched successfully."));
        }

        [HttpPost("{employeeId}/notes")]
        public async Task<IActionResult> AddNote(int employeeId, [FromBody] AddNoteRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.NoteText))
            {
                return BadRequest(ApiResponse<object>.FailureResponse("Note text cannot be empty."));
            }

            // Verify employee exists
            var employeeExists = await _context.Users.AnyAsync(u => u.Id == employeeId && (u.UserType == "Employee" || u.UserType == "Marketing" || u.UserType == "Both"));
            if (!employeeExists)
            {
                return NotFound(ApiResponse<object>.FailureResponse("Employee not found."));
            }

            // Get current PM ID from JWT Claims
            var pmIdClaim = User.FindFirst(ClaimTypes.NameIdentifier);
            if (pmIdClaim == null)
            {
                return Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized."));
            }
            int pmId = int.Parse(pmIdClaim.Value);

            var note = new DailyStatusNote
            {
                EmployeeId = employeeId,
                CreatedByUserId = pmId,
                NoteText = request.NoteText,
                CreatedAt = DateTime.UtcNow
            };

            _context.DailyStatusNotes.Add(note);
            await _context.SaveChangesAsync();

            // Fetch PM name for the response DTO
            var pmName = User.Identity?.Name ?? "Unknown";

            var dto = new DailyStatusNoteDto
            {
                Id = note.Id,
                NoteText = note.NoteText,
                CreatedAt = note.CreatedAt,
                CreatedByName = pmName
            };

            return Ok(ApiResponse<DailyStatusNoteDto>.SuccessResponse(dto, "Daily status note added successfully."));
        }
    }

    public class AddNoteRequest
    {
        public string NoteText { get; set; } = string.Empty;
    }
}
