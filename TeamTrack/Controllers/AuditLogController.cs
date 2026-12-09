using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TeamTrack.Data;
using TeamTrack.DTOs;
using TeamTrack.Models;

namespace TeamTrack.Controllers
{
    [ApiController]
    [Route("api/audit-logs")]
    [Authorize(Roles = "ProductManager")]
    public class AuditLogController : ControllerBase
    {
        private readonly AppDbContext _db;
        public AuditLogController(AppDbContext db) => _db = db;

        /// <summary>Who did what, newest first. Filter by entityType (Product, WorkItem...), entityId, userId, action, date range.</summary>
        [HttpGet]
        public async Task<IActionResult> Get([FromQuery] string? entityType, [FromQuery] string? entityId, [FromQuery] int? userId,
            [FromQuery] string? action, [FromQuery] DateTime? from, [FromQuery] DateTime? to,
            [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
        {
            pageSize = Math.Clamp(pageSize, 1, 200);
            page = Math.Max(page, 1);

            var q = _db.Set<AuditLog>().AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
            if (!string.IsNullOrWhiteSpace(entityId)) q = q.Where(a => a.EntityId == entityId);
            if (userId.HasValue) q = q.Where(a => a.UserId == userId);
            if (!string.IsNullOrWhiteSpace(action)) q = q.Where(a => a.Action == action);
            if (from.HasValue) q = q.Where(a => a.Timestamp >= DateTime.SpecifyKind(from.Value, DateTimeKind.Utc));
            if (to.HasValue) q = q.Where(a => a.Timestamp <= DateTime.SpecifyKind(to.Value, DateTimeKind.Utc));

            var total = await q.CountAsync();
            var items = await q.OrderByDescending(a => a.Timestamp).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync();

            return Ok(ApiResponse<object>.SuccessResponse(new { total, page, pageSize, items }, "Audit logs fetched successfully"));
        }
    }
}
