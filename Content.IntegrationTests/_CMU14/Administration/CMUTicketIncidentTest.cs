using System.Linq;
using Content.Client.CMU14.HelpRelay.AHelp;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;

namespace Content.IntegrationTests._CMU14.Administration;

[TestFixture]
public sealed class CMUTicketIncidentTest
{
    [Test]
    public async Task WaitingForStaffAndWaitingForPlayerAreDistinct()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            var player = new NetUserId(Guid.NewGuid());
            var staff = new NetUserId(Guid.NewGuid());
            var next = new NetUserId(Guid.NewGuid());
            var start = DateTime.UtcNow.AddMinutes(-2);
            var opened = tickets.RecordMessage(player, player, "Player", "Help", false, true, start, "Help", minutesAgo: 3)!;
            Assert.That(opened.MinutesAgo, Is.EqualTo(3));
            Assert.That(opened.WaitingSince, Is.EqualTo(start));
            Assert.That(tickets.BuildSnapshot(false).Tickets.Single().Context, Is.Null);
            Assert.That(tickets.BuildSnapshot(true).Tickets.Single().Context, Is.Not.Null);

            tickets.TryAcknowledge(player, staff, "Staff");
            tickets.RecordMessage(player, player, "Player", "Ping", false, true, start.AddSeconds(5), "Ping");
            tickets.RecordMessage(player, staff, "Staff", "Private", true, false, start.AddSeconds(10),
                requestDetails: true);
            Assert.That(Current().WaitingSince, Is.EqualTo(start));
            Assert.That(Current().WaitingForPlayer, Is.False);
            tickets.RecordMessage(player, staff, "Staff", "Where?", false, true, start.AddSeconds(20),
                "Where?", requestDetails: true);
            Assert.That(Current().WaitingSince, Is.Null);
            Assert.That(Current().WaitingForPlayer, Is.True);
            Assert.That(tickets.GetNexusTicketPage(staff, "details", 0, 10)!.Value.Total, Is.EqualTo(1));

            tickets.NexusAssign(player, staff, "Staff", next, "Next", "Check logs");
            Assert.That(Current().ClaimedBy, Is.EqualTo(next));
            Assert.That(Current().Handoff, Is.EqualTo("Check logs"));
            Assert.That(Current().WaitingForPlayer, Is.True);
            var answer = start.AddMinutes(1);
            tickets.RecordMessage(player, player, "Player", "Dock", false, true, answer, "Dock");
            Assert.That(Current().WaitingForPlayer, Is.False);
            Assert.That(Current().WaitingSince, Is.EqualTo(answer));
            Assert.That(tickets.GetNexusTicketPage(next, "details", 0, 10)!.Value.Total, Is.Zero);
            tickets.TryUnclaim(player, next, "Next", "Found a witness");
            Assert.That(Current().ClaimedBy, Is.Null);
            Assert.That(Current().Handoff, Is.EqualTo("Found a witness"));
            Assert.That(Current().WaitingSince, Is.EqualTo(answer));
            Assert.That(tickets.BuildPersonalHistory(player).History!.Select(line => line.Body),
                Does.Not.Contain("Private").And.Not.Contain("Check logs").And.Not.Contain("Found a witness"));
            Assert.That(tickets.GetHistory(player).Any(line => line.AdminOnly && line.Text.Contains("Found a witness")));
            tickets.Reset();

            CMUTicketInfo Current() => tickets.GetTicket(player)!;
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MergeDetachAndCloseLeaveChannelsPrivate()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            var staff = new NetUserId(Guid.NewGuid());
            var second = new NetUserId(Guid.NewGuid());
            var a = Open("A");
            var b = Open("B");
            var c = Open("C");
            var d = Open("D");
            tickets.TryClaim(a, staff, "Staff");
            tickets.TryClaim(b, second, "Second");
            Link(a, b);
            Link(c, d);
            var beforeMerge = Key(a);
            Link(b, c);
            Assert.That(tickets.TryClose(beforeMerge, staff, "Staff", "Old form", CMUTicketOutcome.Duplicate, true),
                Is.EqualTo(CMUTicketActionResult.Stale));
            Assert.That(Current(a).ClaimedBy, Is.EqualTo(staff));
            Assert.That(Current(b).ClaimedBy, Is.EqualTo(second));
            Assert.That(Current(c).IncidentId, Is.EqualTo(Current(a).IncidentId));
            Assert.That(Current(d).IncidentId, Is.EqualTo(Current(a).IncidentId));
            Assert.That(tickets.TryUnlink(Key(d), staff, "Staff"), Is.EqualTo(CMUTicketActionResult.Success));
            Assert.That(Current(d).IncidentId, Is.Null);

            Assert.That(tickets.TryIncidentNote(Key(a), staff, "Staff", "Private note"),
                Is.EqualTo(CMUTicketActionResult.Success));
            Assert.That(tickets.GetHistory(d).Any(line => line.Text.Contains("Private note")), Is.False);
            var beforeReply = Key(a);
            tickets.RecordMessage(b, b, "B", "Follow-up", false, true, DateTime.UtcNow, "Follow-up");
            Assert.That(tickets.TryClose(beforeReply, staff, "Staff", "Old form", CMUTicketOutcome.Duplicate, true),
                Is.EqualTo(CMUTicketActionResult.Stale));
            Assert.That(tickets.TryClose(Key(a), staff, "Staff", "Done", CMUTicketOutcome.Technical, true),
                Is.EqualTo(CMUTicketActionResult.Success));
            foreach (var player in new[] { a, b, c })
            {
                Assert.That(Current(player).Status, Is.EqualTo(CMUTicketStatus.Closed));
                Assert.That(Current(player).Outcome, Is.EqualTo(CMUTicketOutcome.Technical));
                Assert.That(tickets.GetHistory(player).Any(line => line.AdminOnly && line.Text.Contains("Private note")));
                var personal = tickets.BuildPersonalHistory(player);
                Assert.That(personal.Ticket!.CloseReason, Is.EqualTo("Done"));
                var expected = new[] { Current(player).PlayerName };
                if (player == b)
                    expected = [.. expected, "Follow-up"];
                Assert.That(personal.History!.Select(line => line.Body), Is.EqualTo(expected));
            }

            Assert.That(Current(d).Status, Is.EqualTo(CMUTicketStatus.Open));
            var closed = Current(b);
            Assert.That(tickets.TryPlayerReopen(b, closed.Id, closed.Revision), Is.True);
            tickets.RecordMessage(b, b, "B", "More", false, true, DateTime.UtcNow, "More");
            Assert.That(Current(b).Id, Is.EqualTo(closed.Id));
            Assert.That(Current(b).IncidentId, Is.Null);
            Assert.That(Current(b).Outcome, Is.Null);
            Assert.That(Current(a).Status, Is.EqualTo(CMUTicketStatus.Closed));
            tickets.Reset();

            NetUserId Open(string name)
            {
                var player = new NetUserId(Guid.NewGuid());
                tickets.RecordMessage(player, player, name, name, false, true, DateTime.UtcNow, name);
                return player;
            }
            CMUTicketInfo Current(NetUserId id) => tickets.GetTicket(id)!;
            CMUTicketKey Key(NetUserId id) => Current(id).Key;
            void Link(NetUserId left, NetUserId right)
                => Assert.That(tickets.TryLink(Key(left), Key(right), staff, "Staff"), Is.EqualTo(CMUTicketActionResult.Success));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StaleFormsCannotCloseNewReportOrReopenAnotherRound()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            var player = new NetUserId(Guid.NewGuid());
            var staff = new NetUserId(Guid.NewGuid());
            var old = Open();
            tickets.TryClose(player, staff, "Staff", "Closed");
            var closed = tickets.GetTicket(player)!;
            var time = closed.ClosedAt!.Value.ToUniversalTime();
            Assert.That(CMUTicketSystem.WithinReopenWindow(closed, time.AddMinutes(5)), Is.True);
            Assert.That(CMUTicketSystem.WithinReopenWindow(closed, time.AddMinutes(5).AddTicks(1)), Is.False);
            var fresh = Open();
            Assert.That(fresh.Id, Is.Not.EqualTo(old.Id));
            Assert.That(tickets.TryClose(old.Key, staff, "Staff", "Wrong", CMUTicketOutcome.IC),
                Is.EqualTo(CMUTicketActionResult.Stale));
            Assert.That(tickets.TryClose(fresh.Key, staff, "Staff", "Wrong", (CMUTicketOutcome)255),
                Is.EqualTo(CMUTicketActionResult.InvalidAction));
            Assert.That(tickets.GetTicket(player)!.Status, Is.EqualTo(CMUTicketStatus.Open));

            tickets.Reset();
            var again = Open();
            Assert.That(again.Id, Is.EqualTo(old.Id));
            Assert.That(tickets.IsCurrent(old.Key), Is.False);
            tickets.TryClose(player, staff, "Staff", "Closed");
            Assert.That(tickets.TryPlayerReopen(player, closed.Id, closed.Revision), Is.False);
            Assert.That(tickets.GetTicket(player)!.Status, Is.EqualTo(CMUTicketStatus.Closed));
            tickets.Reset();

            CMUTicketInfo Open() => tickets.RecordMessage(player, player, "Player", "Report", false, true, DateTime.UtcNow)!;
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IncidentActionsCheckLivePermissionsAndBothKeys()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var server = pair.Server;
        var adminManager = server.ResolveDependency<IAdminManager>();
        var session = pair.Player!;
        var a = new NetUserId(Guid.NewGuid());
        var b = new NetUserId(Guid.NewGuid());
        CMUTicketKey first = default;
        CMUTicketKey second = default;
        await server.WaitPost(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            tickets.Reset();
            first = tickets.RecordMessage(a, a, "A", "A", false, true, DateTime.UtcNow)!.Key;
            second = tickets.RecordMessage(b, b, "B", "B", false, true, DateTime.UtcNow)!.Key;
        });
        await pair.RunTicksSync(5);
        await server.WaitPost(() => adminManager.DeAdmin(session));
        await pair.RunTicksSync(5);
        await Send(first, second);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<CMUTicketSystem>().GetTicket(a)!.IncidentId, Is.Null);
            adminManager.ReAdmin(session);
        });
        await pair.RunTicksSync(5);
        await Send(first, second with { Revision = 0 });
        await server.WaitAssertion(() => Assert.That(server.System<CMUTicketSystem>().GetTicket(a)!.IncidentId, Is.Null));
        await Send(first, second);
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            Assert.That(tickets.GetTicket(a)!.IncidentId, Is.Not.Null);
            Assert.That(tickets.GetTicket(a)!.IncidentId, Is.EqualTo(tickets.GetTicket(b)!.IncidentId));
            tickets.Reset();
        });
        await pair.CleanReturnAsync();

        async Task Send(CMUTicketKey left, CMUTicketKey right)
        {
            await pair.Client.WaitPost(() => pair.Client.System<CMUTicketClientSystem>().Link(left, right));
            await pair.RunTicksSync(10);
        }
    }
}
