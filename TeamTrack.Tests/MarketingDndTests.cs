using Microsoft.Extensions.Logging.Abstractions;
using TeamTrack.Marketing.Data;
using TeamTrack.Marketing.Dtos;
using TeamTrack.Marketing.Services;
using Xunit;
using static TeamTrack.Tests.Check;

namespace TeamTrack.Tests
{
    public class MarketingDndTests
    {
        private static ManualLeadInput Jane() => new()
        {
            Organization = "Acme", ContactName = "Jane Roe", Title = "CTO", Email = "jane@acme.com", ContactNumber = "555", OrgPhone = "100",
            LinkedInUrl = "https://linkedin.com/in/jane", OrgEmail = "info@acme.com",
        };

        // ---------- manual lead ----------

        [Fact]
        public async Task A_manually_added_lead_lands_in_the_queue_like_an_imported_one()
        {
            var k = new MarketingKit();
            var lead = Ok(await k.Svc().CreateLeadAsync(k.Mara, Jane()));
            Assert.Equal("Jane Roe", lead.Name);
            Assert.Equal("Acme", lead.Company);
            Assert.Equal("jane@acme.com", lead.PossibleEmail);
            Assert.Equal("New", lead.Stage);
            Assert.Equal(20, lead.Score);
            Assert.Equal("Manual entry", lead.Channel);
            Assert.False(lead.IsDoNotDisturb);

            Assert.Equal("Jane Roe", Assert.Single(Ok(await k.Svc().QueueAsync(k.Mara, new QueueQuery()))).Name);
            Assert.Equal("Jane Roe", Assert.Single(Ok(await k.Svc().QueueAsync(k.Mara, new QueueQuery { Channel = "Manual entry" }))).Name);

            // the typed values are kept under the Excel header names, and the lead behaves like any other
            var detail = Ok(await k.Svc().GetAsync(k.Mara, lead.Id));
            Assert.Contains(detail.ImportedFields, f => f.Name == "Organization" && f.Value == "Acme");
            Assert.Contains(detail.ImportedFields, f => f.Name == "EMAIL (POSSIBLE)" && f.Value == "jane@acme.com");
            Assert.Equal("Captured", detail.History.Single().Kind);
            Ok(await k.Svc().PickUpAsync(k.Mara, lead.Id));
        }

        [Fact]
        public async Task A_manual_lead_needs_a_name_and_an_organization_and_valid_emails()
        {
            var k = new MarketingKit();
            Fails(await k.Svc().CreateLeadAsync(k.Mara, new ManualLeadInput { Organization = "Acme" }), 400, "Contact Name");
            Fails(await k.Svc().CreateLeadAsync(k.Mara, new ManualLeadInput { ContactName = "Jane" }), 400, "Organization");
            Fails(await k.Svc().CreateLeadAsync(k.Mara, new ManualLeadInput { Organization = "Acme", ContactName = "Jane", Email = "nope" }), 400, "valid email");
            Fails(await k.Svc().CreateLeadAsync(k.Mara, new ManualLeadInput { Organization = "Acme", ContactName = "Jane", OrgEmail = "nope" }), 400, "Org Email");
            Assert.Empty(Ok(await k.Svc().QueueAsync(k.Mara, new QueueQuery())));

            // name + organization alone is enough, like the sheet
            Ok(await k.Svc().CreateLeadAsync(k.Mara, new ManualLeadInput { Organization = "Acme", ContactName = "Jane" }));
        }

        [Fact]
        public async Task The_same_person_cannot_be_added_twice_also_not_when_on_the_dnd_list()
        {
            var k = new MarketingKit();
            var lead = Ok(await k.Svc().CreateLeadAsync(k.Mara, Jane()));
            Fails(await k.Svc().CreateLeadAsync(k.Mara, Jane()), 409, "already in the system");

            Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, lead.Id, "Unsubscribed"));
            Fails(await k.Svc().CreateLeadAsync(k.Mara, Jane()), 409, "Do Not Disturb");
        }

        // ---------- do not disturb ----------

        [Fact]
        public async Task A_queue_lead_moved_to_dnd_leaves_the_queue_and_shows_in_the_dnd_list()
        {
            var k = new MarketingKit();
            var id = await k.AddLeadAsync("Sofia Marino");
            var res = Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, id, "Replied: please unsubscribe me"));
            Assert.True(res.IsDoNotDisturb);
            Assert.NotNull(res.DndAt);
            Assert.Equal("Replied: please unsubscribe me", res.DndReason);
            Assert.NotNull(res.DndByName);

            Assert.Empty(Ok(await k.Svc().QueueAsync(k.Mara, new QueueQuery())));
            var list = Ok(await k.Svc().DoNotDisturbListAsync(k.Noah, null)); // team-wide
            Assert.Equal("Sofia Marino", Assert.Single(list).Name);
            Assert.True(list[0].IsDoNotDisturb);
            Assert.Single(Ok(await k.Svc().DoNotDisturbListAsync(k.Noah, "sofia")));
            Assert.Empty(Ok(await k.Svc().DoNotDisturbListAsync(k.Noah, "nobody")));

            var dash = Ok(await k.Svc().DashboardAsync(k.Mara));
            Assert.Equal(1, dash.DoNotDisturb);
            Assert.Equal(0, dash.WaitingInQueue);
            Assert.Equal(0, dash.LeadsTracked);

            // visible in detail, with a history entry
            var detail = Ok(await k.Svc().GetAsync(k.Noah, id));
            Assert.True(detail.IsDoNotDisturb);
            Assert.Contains(detail.History, h => h.Kind == "Do not disturb");
        }

        [Fact]
        public async Task A_dnd_lead_cannot_be_picked_up_archived_edited_or_emailed()
        {
            var k = new MarketingKit();
            var id = await k.AddLeadAsync("Sofia Marino");
            Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, id, null));

            Fails(await k.Svc().SetDoNotDisturbAsync(k.Mara, id, null), 409, "already");
            Fails(await k.Svc().PickUpAsync(k.Mara, id), 409, "Do Not Disturb");
            Fails(await k.Svc().ArchiveAsync(k.Mara, id), 409, "Do Not Disturb");
            Fails(await k.Svc().SetQueueDateAsync(k.Mara, id, "2026-01-01"), 409, "queue");
        }

        [Fact]
        public async Task A_lead_on_my_bench_can_go_to_dnd_and_then_may_not_be_emailed_but_a_reply_can_be_logged()
        {
            var k = new MarketingKit();
            var id = await k.AddLeadAsync("Sofia Marino");
            Ok(await k.Svc().PickUpAsync(k.Mara, id));
            Ok(await k.Svc().AddHistoryAsync(k.Mara, id, new HistoryInput { Kind = "Email sent", Subject = "Hello", Body = "Hi" }));

            Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, id, "Unsubscribed"));
            Assert.Empty(Ok(await k.Svc().BenchAsync(k.Mara, null)));       // off the bench
            Fails(await k.Svc().AddHistoryAsync(k.Mara, id, new HistoryInput { Kind = "Email sent", Subject = "Again", Body = "Hi" }), 409, "Do Not Disturb");
            Ok(await k.Svc().AddHistoryAsync(k.Mara, id, new HistoryInput { Kind = "Note", Text = "They asked to be removed." })); // notes still fine

            // taking it off the list puts it back on the same bench
            var back = Ok(await k.Svc().RemoveDoNotDisturbAsync(k.Mara, id));
            Assert.False(back.IsDoNotDisturb);
            Assert.Single(Ok(await k.Svc().BenchAsync(k.Mara, null)));
            Ok(await k.Svc().AddHistoryAsync(k.Mara, id, new HistoryInput { Kind = "Email sent", Subject = "Sorry", Body = "Hi" }));
        }

        [Fact]
        public async Task Dnd_is_refused_for_someone_elses_bench_unknown_and_archived_leads_and_removal_needs_dnd()
        {
            var k = new MarketingKit();
            var owned = await k.AddLeadAsync("Owned One", owner: 1);
            var normal = await k.AddLeadAsync("Normal One");
            Fails(await k.Svc().SetDoNotDisturbAsync(k.Noah, owned, null), 409, "someone else");
            Fails(await k.Svc().SetDoNotDisturbAsync(k.Mara, Guid.NewGuid(), null), 404, "not found");
            Fails(await k.Svc().SetDoNotDisturbAsync(k.Mara, normal, new string('x', 501)), 400, "too long");
            Fails(await k.Svc().RemoveDoNotDisturbAsync(k.Mara, normal), 409, "not on the Do Not Disturb");

            Ok(await k.Svc().ArchiveAsync(k.Mara, normal));
            Fails(await k.Svc().SetDoNotDisturbAsync(k.Mara, normal, null), 409, "archived");
        }

        [Fact]
        public async Task A_lead_removed_from_dnd_is_back_in_the_queue()
        {
            var k = new MarketingKit();
            var id = await k.AddLeadAsync("Sofia Marino");
            Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, id, "x"));
            var back = Ok(await k.Svc().RemoveDoNotDisturbAsync(k.Mara, id));
            Assert.False(back.IsDoNotDisturb);
            Assert.Null(back.DndReason);
            Assert.Equal("Sofia Marino", Assert.Single(Ok(await k.Svc().QueueAsync(k.Mara, new QueueQuery()))).Name);
            Assert.Empty(Ok(await k.Svc().DoNotDisturbListAsync(k.Mara, null)));
        }

        // ---------- the check used by campaign mails ----------

        [Fact]
        public async Task The_email_check_blocks_any_address_of_a_dnd_lead_and_nothing_else()
        {
            var k = new MarketingKit();
            var lead = Ok(await k.Svc().CreateLeadAsync(k.Mara, Jane()));
            await using var db = k.NewContext();
            var check = new DoNotDisturbCheck(db, new MarketingState { SchemaReady = true }, NullLogger<DoNotDisturbCheck>.Instance);

            Assert.False(await check.IsBlockedAsync("jane@acme.com")); // not on the list yet

            Ok(await k.Svc().SetDoNotDisturbAsync(k.Mara, lead.Id, "Unsubscribed"));
            Assert.True(await check.IsBlockedAsync("jane@acme.com"));
            Assert.True(await check.IsBlockedAsync("  JANE@Acme.com "));   // case and spaces do not matter
            Assert.True(await check.IsBlockedAsync("info@acme.com"));      // the org email counts too
            Assert.False(await check.IsBlockedAsync("other@acme.com"));
            Assert.False(await check.IsBlockedAsync(""));
            Assert.False(await check.IsBlockedAsync(null));

            Ok(await k.Svc().RemoveDoNotDisturbAsync(k.Mara, lead.Id));
            Assert.False(await check.IsBlockedAsync("jane@acme.com"));
        }
    }
}
