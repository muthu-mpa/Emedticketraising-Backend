using Microsoft.EntityFrameworkCore;
using TeamTrack.DTOs;
using TeamTrack.Models;
using TeamTrack.Repositories;
using TeamTrack.Workspace.Data;
using TeamTrack.Workspace.Services;

namespace TeamTrack.Services
{
    public class CommentService : ICommentService
    {
        private readonly IRepository<Comment> _commentRepo;
        private readonly IRepository<WorkItem> _workItemRepo;
        private readonly IRepository<User> _userRepo;
        private readonly INotificationService? _notifications;
        private readonly WorkspaceDbContext? _workspaceDb;
        private readonly ILogger<CommentService>? _logger;

        public CommentService(
            IRepository<Comment> commentRepo,
            IRepository<WorkItem> workItemRepo,
            IRepository<User> userRepo,
            // Optional: only registered when Features:Workspace is on.
            INotificationService? notifications = null,
            WorkspaceDbContext? workspaceDb = null,
            ILogger<CommentService>? logger = null)
        {
            _commentRepo = commentRepo;
            _workItemRepo = workItemRepo;
            _userRepo = userRepo;
            _notifications = notifications;
            _workspaceDb = workspaceDb;
            _logger = logger;
        }

        public async Task<CommentResponseDto> AddCommentAsync(CreateCommentRequestDto request, int userId)
        {
            var comment = new Comment
            {
                WorkItemId = request.WorkItemId,
                UserId = userId,
                Message = request.Message,
                IsInternal = request.IsInternal,
                CreatedAt = DateTime.UtcNow
            };

            await _commentRepo.AddAsync(comment);
            await _commentRepo.SaveAsync();

            var created = await _commentRepo.Query()
                .Include(c => c.User)
                .Include(c => c.WorkItem)
                .FirstOrDefaultAsync(c => c.Id == comment.Id);

            await NotifyAssigneeAsync(created!);

            return MapToDto(created!);
        }

        /// <summary>
        /// Bell notification to the work item's assignee when someone else comments. The comment is already saved,
        /// so a failure here is logged and never fails the request. Internal comments only go to
        /// ProductManager / Both assignees, since employees cannot see them.
        /// </summary>
        private async Task NotifyAssigneeAsync(Comment comment)
        {
            if (_notifications == null || _workspaceDb == null) return;
            try
            {
                var workItem = comment.WorkItem;
                var assigneeId = workItem?.AssignedToUserId;
                if (workItem == null || !assigneeId.HasValue || assigneeId.Value == comment.UserId) return;

                if (comment.IsInternal)
                {
                    var type = await _userRepo.Query()
                        .Where(u => u.Id == assigneeId.Value)
                        .Select(u => u.UserType)
                        .FirstOrDefaultAsync();
                    if (type != "ProductManager" && type != "Both") return;
                }

                var by = string.IsNullOrWhiteSpace(comment.User?.Name) ? "Someone" : comment.User!.Name;
                _notifications.Queue([assigneeId.Value], "work_item_comment",
                    $"{by} commented on {workItem.WorkNumber} \"{workItem.Title}\".",
                    null); // no deep link: the work item route lives in the frontend
                await _workspaceDb.SaveChangesAsync();
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Could not send comment notification for comment {CommentId}", comment.Id);
            }
        }

        public async Task<List<CommentResponseDto>> GetCommentsByWorkItemAsync(int workItemId, bool isProductManager)
        {
            var query = _commentRepo.Query()
                .Include(c => c.User)
                .Include(c => c.WorkItem)
                .Where(c => c.WorkItemId == workItemId);

            // Employee — internal comments பார்க்க முடியாது
            if (!isProductManager)
                query = query.Where(c => !c.IsInternal);

            var comments = await query
                .OrderBy(c => c.CreatedAt)
                .ToListAsync();

            return comments.Select(MapToDto).ToList();
        }

        private static CommentResponseDto MapToDto(Comment c)
        {
            return new CommentResponseDto
            {
                Id = c.Id,
                Message = c.Message,
                IsInternal = c.IsInternal,
                PostedBy = c.User?.Name ?? string.Empty,
                WorkItemTitle = c.WorkItem?.Title ?? string.Empty,
                CreatedAt = c.CreatedAt
            };
        }
    }
}