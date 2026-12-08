using Microsoft.Extensions.Logging.Abstractions;
using TeamTrack.DTOs;
using TeamTrack.Models;
using TeamTrack.Repositories;
using TeamTrack.Services;
using Xunit;

namespace TeamTrack.Tests
{
    /// <summary>Bell notification to the work item's assignee when someone else comments on it.</summary>
    public class CommentNotificationTests
    {
        private static CommentService NewService(Kit k, bool withNotifications = true)
            => new(
                new Repository<Comment>(k.App), new Repository<WorkItem>(k.App), new Repository<User>(k.App),
                withNotifications ? k.Notifications : null,
                withNotifications ? k.Ws : null,
                NullLogger<CommentService>.Instance);

        // Reporter = Ravi (2). Users: Priya 1 (PM), Ravi 2 (PM), Asha 3 (Employee), Ben 4 (Employee), Meena 5 (Both).
        private static async Task<WorkItem> AddItemAsync(Kit k, int? assignee)
        {
            var project = await k.AddProjectAsync("Cm" + Guid.NewGuid().ToString("N")[..6], 3, 4);
            var item = new WorkItem
            {
                WorkNumber = "WRK-" + Guid.NewGuid().ToString("N")[..8],
                Title = "Export to Excel",
                Status = "assigned",
                ProjectId = project.Id,
                CreatedByUserId = 2,
                AssignedToUserId = assignee
            };
            k.App.WorkItems.Add(item);
            await k.App.SaveChangesAsync();
            return item;
        }

        private static CreateCommentRequestDto Req(int workItemId, bool isInternal = false)
            => new() { WorkItemId = workItemId, Message = "Please check", IsInternal = isInternal };

        [Fact]
        public async Task A_comment_notifies_the_assignee()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: 3);

            await NewService(k).AddCommentAsync(Req(item.Id), userId: 4); // Ben comments

            Assert.Equal(["work_item_comment"], await k.NotificationMessagesAsync(3));
            var message = k.Ws.Notifications.First(n => n.UserId == 3).Message;
            Assert.Equal($"Ben commented on {item.WorkNumber} \"Export to Excel\".", message);
            Assert.Empty(await k.NotificationMessagesAsync(4));
            Assert.Empty(await k.NotificationMessagesAsync(2)); // reporter is out of scope
        }

        [Fact]
        public async Task A_self_comment_notifies_nobody()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: 3);

            await NewService(k).AddCommentAsync(Req(item.Id), userId: 3); // the assignee comments

            Assert.Empty(k.Ws.Notifications);
        }

        [Fact]
        public async Task An_unassigned_work_item_notifies_nobody()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: null);

            await NewService(k).AddCommentAsync(Req(item.Id), userId: 4);

            Assert.Empty(k.Ws.Notifications);
        }

        [Fact]
        public async Task An_internal_comment_does_not_notify_an_employee_assignee()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: 3); // Asha is an Employee

            await NewService(k).AddCommentAsync(Req(item.Id, isInternal: true), userId: 1); // Priya

            Assert.Empty(k.Ws.Notifications);
        }

        [Theory]
        [InlineData(2)] // ProductManager
        [InlineData(5)] // Both
        public async Task An_internal_comment_notifies_a_product_manager_assignee(int assigneeId)
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: assigneeId);

            await NewService(k).AddCommentAsync(Req(item.Id, isInternal: true), userId: 1); // Priya

            Assert.Equal(["work_item_comment"], await k.NotificationMessagesAsync(assigneeId));
        }

        [Fact]
        public async Task Without_the_workspace_feature_the_comment_still_saves_and_nothing_is_sent()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, assignee: 3);

            var dto = await NewService(k, withNotifications: false).AddCommentAsync(Req(item.Id), userId: 4);

            Assert.Equal("Please check", dto.Message);
            Assert.Empty(k.Ws.Notifications);
        }
    }
}
