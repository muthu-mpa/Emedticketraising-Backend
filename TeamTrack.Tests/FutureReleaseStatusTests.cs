using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using TeamTrack.DTOs;
using TeamTrack.Middleware;
using TeamTrack.Models;
using TeamTrack.Repositories;
using TeamTrack.Services;
using Xunit;

namespace TeamTrack.Tests
{
    /// <summary>"Moved to future release" (future_release) as a first-class work item status.</summary>
    public class FutureReleaseStatusTests
    {
        private static ProjectService NewProjectService(Kit k, bool withNotifications = true)
            => new(
                new Repository<Project>(k.App), new Repository<WorkItem>(k.App), new Repository<User>(k.App),
                new Repository<Bug>(k.App), new Repository<WorkItemActivityLog>(k.App), new Repository<Product>(k.App),
                new Repository<Module>(k.App), new Repository<Client>(k.App), new Repository<ClientModule>(k.App),
                withNotifications ? k.Notifications : null,
                withNotifications ? k.Ws : null,
                NullLogger<ProjectService>.Instance);

        private static DashboardService NewDashboardService(Kit k)
            => new(
                new Repository<Project>(k.App), new Repository<WorkItem>(k.App), new Repository<Bug>(k.App),
                new Repository<User>(k.App), new Repository<DailyStatusNote>(k.App), new Repository<Product>(k.App));

        // Project lead = Priya (1, created the project), reporter = Ravi (2), assignee = Asha (3), actor = Ben (4).
        private static async Task<WorkItem> AddItemAsync(Kit k, string status, string workType = "Task", int? assignee = 3)
        {
            var project = await k.AddProjectAsync("Fr" + Guid.NewGuid().ToString("N")[..6], 3, 4);
            var item = new WorkItem
            {
                WorkNumber = "WRK-" + Guid.NewGuid().ToString("N")[..8],
                Title = "Export to Excel",
                Status = status,
                WorkType = workType,
                ProjectId = project.Id,
                CreatedByUserId = 2,
                AssignedToUserId = assignee
            };
            k.App.WorkItems.Add(item);
            await k.App.SaveChangesAsync();
            return item;
        }

        private static UpdateWorkItemStatusRequestDto Req(string status, string? reason = null, string? target = null, string? build = null)
            => new() { Status = status, Reason = reason, TargetRelease = target, FixedBuild = build };

        // ── valid-status check ───────────────────────────────────────────────

        [Theory]
        [InlineData("future_release")]
        [InlineData("FUTURE_RELEASE")]
        [InlineData("  Future_Release ")]
        public void FutureRelease_is_a_valid_status(string input)
            => Assert.Equal("future_release", ProjectService.ResolveWorkItemStatus(input, isBug: false));

        [Theory]
        [InlineData("pending")]
        [InlineData("closed")]
        [InlineData("waiting_customer")]
        public void Legacy_statuses_stay_valid(string status)
            => Assert.Equal(status, ProjectService.ResolveWorkItemStatus(status, isBug: false));

        [Fact]
        public void Unknown_status_is_still_rejected_and_the_message_lists_future_release()
        {
            var ex = Assert.Throws<Exception>(() => ProjectService.ResolveWorkItemStatus("someday", false));
            Assert.Contains("future_release", ex.Message);
        }

        [Fact]
        public void Status_filter_accepts_value_and_labels()
        {
            Assert.Equal(["future_release"], ProjectService.ResolveStatusFilter("future_release"));
            Assert.Equal(["future_release"], ProjectService.ResolveStatusFilter("Future Release"));
            Assert.Equal(["future_release", "released"], ProjectService.ResolveStatusFilter("Moved To Future Release, Released"));
        }

        // ── no build number required ─────────────────────────────────────────

        [Theory]
        [InlineData("assigned")]
        [InlineData("in_progress")]
        [InlineData("completed")]
        [InlineData("testing_in_progress")]
        [InlineData("fixed")]
        [InlineData("testing_completed")]
        [InlineData("bugs")]
        [InlineData("reopen")]
        [InlineData("pending")]
        public async Task Any_non_released_status_can_move_without_a_build_number(string from)
        {
            var k = new Kit();
            var item = await AddItemAsync(k, from);

            var dto = await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release"), byUserId: 4);

            Assert.NotNull(dto);
            Assert.Equal("future_release", dto!.Status);
            Assert.Null(dto.FixedBuild);
            Assert.Equal("future_release", (await k.App.WorkItems.FindAsync(item.Id))!.Status);
        }

        [Fact]
        public async Task Reason_and_target_release_are_stored_and_returned()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "in_progress");

            var dto = await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release", " Client pushed scope ", "v2.4"), 4);

            Assert.Equal("Client pushed scope", dto!.FutureReleaseReason);
            Assert.Equal("v2.4", dto.TargetRelease);
            var saved = await k.App.WorkItems.FindAsync(item.Id);
            Assert.Equal("Client pushed scope", saved!.FutureReleaseReason);
            Assert.Equal("v2.4", saved.TargetRelease);
        }

        [Fact]
        public async Task Reason_and_target_are_optional()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "assigned");

            var dto = await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release", "  "), 4);

            Assert.Equal("future_release", dto!.Status);
            Assert.Null(dto.FutureReleaseReason);
            Assert.Null(dto.TargetRelease);
        }

        // ── rejection from released / closed ─────────────────────────────────

        [Theory]
        [InlineData("released")]
        [InlineData("closed")]
        public async Task Moving_a_released_or_closed_item_is_rejected_with_a_bad_request(string from)
        {
            var k = new Kit();
            var item = await AddItemAsync(k, from);

            var ex = await Assert.ThrowsAsync<BadRequestException>(
                () => NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release", "later"), 4));

            Assert.Contains(from, ex.Message);
            Assert.Contains("future release", ex.Message);
            Assert.Equal(from, (await k.App.WorkItems.FindAsync(item.Id))!.Status);
            Assert.Empty(k.App.WorkItemActivityLogs.Where(a => a.WorkItemId == item.Id));
            Assert.Empty(k.Ws.Notifications);
        }

        [Fact]
        public async Task Bad_request_exception_is_answered_with_a_400()
        {
            var ctx = new DefaultHttpContext();
            ctx.Response.Body = new MemoryStream();
            var middleware = new ExceptionMiddleware(_ => throw new BadRequestException("nope"), NullLogger<ExceptionMiddleware>.Instance);

            await middleware.InvokeAsync(ctx);

            Assert.Equal(400, ctx.Response.StatusCode);
            ctx.Response.Body.Position = 0;
            Assert.Contains("nope", await new StreamReader(ctx.Response.Body).ReadToEndAsync());
        }

        // ── leaving future_release ───────────────────────────────────────────

        [Theory]
        [InlineData("assigned")]
        [InlineData("in_progress")]
        [InlineData("open")]
        public async Task Item_can_be_replanned_and_the_reason_is_cleared(string to)
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "in_progress");
            var svc = NewProjectService(k);
            await svc.UpdateWorkItemStatusAsync(item.Id, Req("future_release", "later", "v3"), 4);

            var dto = await svc.UpdateWorkItemStatusAsync(item.Id, Req(to), 4);

            Assert.Equal(to, dto!.Status);
            Assert.Null(dto.FutureReleaseReason);
            Assert.Null(dto.TargetRelease);
        }

        [Theory]
        [InlineData("released")]
        [InlineData("completed")]
        [InlineData("closed")]
        [InlineData("fixed")]
        public async Task Item_cannot_leave_future_release_for_other_statuses(string to)
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "future_release");

            await Assert.ThrowsAsync<BadRequestException>(
                () => NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req(to), 4));

            Assert.Equal("future_release", (await k.App.WorkItems.FindAsync(item.Id))!.Status);
        }

        // ── history entry ────────────────────────────────────────────────────

        [Fact]
        public async Task A_history_entry_records_the_move_the_reason_the_user_and_the_time()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "in_progress");
            var before = DateTime.UtcNow.AddSeconds(-1);

            await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release", "Client pushed scope", "v2.4"), byUserId: 4);

            var log = Assert.Single(k.App.WorkItemActivityLogs.Where(a => a.WorkItemId == item.Id));
            Assert.Equal("StatusChanged", log.Action);
            Assert.Equal("in_progress", log.FromStatus);
            Assert.Equal("future_release", log.ToStatus);
            Assert.Equal(4, log.ByUserId);
            Assert.StartsWith("Moved to future release", log.Note);
            Assert.Contains("Client pushed scope", log.Note);
            Assert.Contains("v2.4", log.Note);
            Assert.InRange(log.Timestamp, before, DateTime.UtcNow.AddSeconds(1));

            // and it shows up in the history endpoint's DTO with the acting user's name
            var history = Assert.Single(await NewProjectService(k).GetWorkItemActivityAsync(item.Id));
            Assert.Equal("Ben", history.ByUser);
            Assert.Contains("Client pushed scope", history.Note);
        }

        [Fact]
        public async Task A_history_entry_is_written_even_without_a_reason()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "assigned");

            await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release"), 4);

            var log = Assert.Single(k.App.WorkItemActivityLogs.Where(a => a.WorkItemId == item.Id));
            Assert.Equal("Moved to future release", log.Note);
        }

        // ── notifications ────────────────────────────────────────────────────

        [Fact]
        public async Task Assignee_reporter_and_project_lead_are_notified_but_not_the_actor()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "in_progress");

            await NewProjectService(k).UpdateWorkItemStatusAsync(item.Id, Req("future_release", "Client pushed scope"), byUserId: 4);

            Assert.Equal(["work_item_future_release"], await k.NotificationMessagesAsync(3)); // assignee Asha
            Assert.Equal(["work_item_future_release"], await k.NotificationMessagesAsync(2)); // reporter Ravi
            Assert.Equal(["work_item_future_release"], await k.NotificationMessagesAsync(1)); // project lead Priya
            Assert.Empty(await k.NotificationMessagesAsync(4));                               // actor Ben
            var message = k.Ws.Notifications.First(n => n.UserId == 3).Message;
            Assert.Contains("Client pushed scope", message);
            Assert.Contains("by Ben", message);
        }

        [Fact]
        public async Task The_status_change_still_works_when_the_workspace_feature_is_off()
        {
            var k = new Kit();
            var item = await AddItemAsync(k, "assigned");

            var dto = await NewProjectService(k, withNotifications: false).UpdateWorkItemStatusAsync(item.Id, Req("future_release"), 4);

            Assert.Equal("future_release", dto!.Status);
            Assert.Empty(k.Ws.Notifications);
        }

        // ── dashboard counts ─────────────────────────────────────────────────

        [Fact]
        public async Task Dashboards_count_future_release_on_its_own()
        {
            var k = new Kit();
            await AddItemAsync(k, "future_release", assignee: 3);
            await AddItemAsync(k, "future_release", assignee: 3);
            await AddItemAsync(k, "released", assignee: 3);
            await AddItemAsync(k, "closed", assignee: 3);
            await AddItemAsync(k, "in_progress", assignee: 3);
            await AddItemAsync(k, "future_release", assignee: 4);
            var dashboards = NewDashboardService(k);

            // overall summary, with the per-employee breakdown
            var overall = await dashboards.GetDashboardAsync();
            Assert.Equal(3, overall.WorkItemStatusCount.FutureRelease);
            Assert.Equal(1, overall.WorkItemStatusCount.Released);
            Assert.Equal(2, overall.WorkItemStatusCount.Closed);  // closed + released, never future_release
            Assert.Equal(2, overall.EmployeeWorkItemCounts.Single(e => e.EmployeeId == 3).FutureRelease);
            Assert.Equal(1, overall.EmployeeWorkItemCounts.Single(e => e.EmployeeId == 4).FutureRelease);

            // admin / project summary
            var admin = await dashboards.GetAdminDashboardAsync(null, null, null, null);
            Assert.Equal(3, admin.StatusCounts.FutureRelease);
            Assert.Equal(1, admin.StatusCounts.Released);
            Assert.Equal(1, admin.StatusCounts.Closed);
            Assert.Equal(2, admin.EmployeeBreakdown.Single(e => e.EmployeeId == 3).FutureRelease);

            // employee summary
            var employee = await dashboards.GetEmployeeDashboardAsync(3, null, null, null);
            Assert.Equal(2, employee.StatusCounts.FutureRelease);
            Assert.Equal(1, employee.StatusCounts.Released);
        }
    }
}
