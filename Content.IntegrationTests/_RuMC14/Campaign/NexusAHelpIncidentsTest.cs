using System.Linq;
using System.Net;
using System.Text.Json;
using Content.Server._RuMC14.Nexus;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusAHelpIncidentsTest
{
    [Test]
    public void PersonalArchiveRequiresSeparatePublicContentAndMatchingPlayer()
    {
        var user = Guid.NewGuid();
        var staff = Guid.NewGuid();
        var row = new NexusTicketJournalLine(100, 1, user, DateTime.UtcNow, "Player", null, "StaffName", staff,
            "StaffName: internal markup", false, PublicText: "Public reply", IncidentId: 35);
        var safe = NexusTicketJournal.PersonalEntry(row, user);
        Assert.That(safe?.Text, Is.EqualTo("Public reply"));
        Assert.That(JsonSerializer.Serialize(safe), Does.Not.Contain("StaffName").And.Not.Contain("Incident"));
        Assert.That(NexusTicketJournal.PersonalEntry(row, staff), Is.Null);
        Assert.That(NexusTicketJournal.PersonalEntry(row with { StaffOnly = true }, user), Is.Null);
        Assert.That(NexusTicketJournal.PersonalEntry(row with { PublicText = null }, user), Is.Null);
        Assert.That(NexusTicketJournal.PersonalEntry(row with { Author = Guid.Empty }, user), Is.Null);
        var close = row with { Status = "Closed", Author = null, StaffOnly = true, PublicText = "Resolved" };
        Assert.That(NexusTicketJournal.PersonalEntry(close, user)?.Closed, Is.True);
        Assert.That(NexusTicketJournal.PersonalEntry(close with { PublicText = null }, user), Is.Null);
    }

    [Test]
    public async Task NexusGuardsBothRevisionsAndKeepsPersonalViewsSeparate()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var tickets = server.System<CMUTicketSystem>();
            var api = server.ResolveDependency<ServerApi>();
            var journal = server.System<NexusTicketJournal>();
            var staffId = new NetUserId(Guid.NewGuid());
            var actor = new NexusIdentity(staffId.UserId, 10000000003UL);
            var staff = new ServerApi.NexusStaffAccess(staffId, "StaffName",
                new AdminData { Active = true, Flags = AdminFlags.Adminhelp }, null);
            var round = server.System<GameTicker>().RoundId;
            var player = new NetUserId(Guid.NewGuid());
            var other = new NetUserId(Guid.NewGuid());
            tickets.Reset();
            var began = DateTime.UtcNow.AddMinutes(-1);
            tickets.RecordMessage(player, player, "First", "First", false, true, began, "First");
            tickets.RecordMessage(other, other, "Second", "Second", false, true, began, "Second");
            tickets.RecordMessage(player, staffId, "StaffName", "Where?", false, true,
                began.AddSeconds(4), "Where?", requestDetails: true);
            Assert.That(tickets.GetNexusTicketPage(staffId, "details", 0, 25)!.Value.Total, Is.EqualTo(1));
            var context = new AHelpContext("Sensitive", "", "", "", "", "", [], round, default, default);
            var restricted = JsonSerializer.Serialize(api.NexusTicketSummary(First() with { Context = context }, staff, tickets));
            Assert.That(restricted, Does.Not.Contain("Sensitive"));
            // A private note changes the staff view but not the activity version shown to the player.
            var staleActions = new[] { Request("close"), Request("assign"), Request("release") };
            tickets.RecordMessage(player, new NetUserId(Guid.NewGuid()), "Colleague", "Private", true, false, began.AddSeconds(5));
            Assert.That(tickets.NexusActivity(First()).Version, Is.EqualTo(staleActions[0].ExpectedVersion));
            foreach (var action in staleActions)
                Assert.That(Send(action), Is.EqualTo(HttpStatusCode.Conflict), action.Action);

            var link = Request("link");
            tickets.TryClaim(other, staffId, "StaffName");
            Assert.That(Send(link), Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(Send(Request("link")), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(First().IncidentId, Is.Not.Null);
            Assert.That(First().IncidentId, Is.EqualTo(Second().IncidentId));
            var note = Request("incident-note") with { Text = "Confidential" };
            Assert.That(Send(note), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(tickets.GetHistory(other).Any(line => line.AdminOnly && line.Text.Contains("Confidential")), Is.True);
            var stale = Request("incident-close");
            tickets.RecordMessage(other, other, "Second", "More", false, true, began.AddSeconds(5), "More");
            Assert.That(Send(stale), Is.EqualTo(HttpStatusCode.Conflict));
            tickets.RecordMessage(player, player, "First", "Details", false, true, began.AddSeconds(10), "Details");
            tickets.RecordMessage(player, player, "First", "More", false, true, began.AddSeconds(13), "More");
            tickets.RecordMessage(player, staffId, "StaffName", "Thanks", false, true, began.AddSeconds(15), "Thanks");
            Assert.That(Send(Request("incident-close") with { Outcome = "Duplicate" }), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(Second().Outcome, Is.EqualTo(CMUTicketOutcome.Duplicate));
            var own = JsonSerializer.Serialize(api.NexusPersonalTicket(player, 0));
            Assert.That(own, Does.Contain("Duplicate").And.Not.Contain("StaffName").And.Not.Contain("Second")
                .And.Not.Contain("Confidential").And.Not.Contain("incidentId"));
            tickets.RecordMessage(player, player, "First", "New issue", false, true, DateTime.UtcNow, "New issue");
            var metrics = JsonSerializer.SerializeToElement(journal.CurrentMetrics());
            Assert.That(metrics.GetProperty("opened").GetInt32(), Is.EqualTo(3));
            Assert.That(metrics.GetProperty("closed").GetInt32(), Is.EqualTo(2));
            Assert.That(metrics.GetProperty("outcomes").GetProperty("Duplicate").GetInt32(), Is.EqualTo(2));
            Assert.That(metrics.GetProperty("medianFollowUpSeconds").GetDouble(), Is.EqualTo(5).Within(0.01));
            tickets.Reset();

            CMUTicketInfo First() => tickets.GetTicket(player)!;
            CMUTicketInfo Second() => tickets.GetTicket(other)!;
            ServerApi.NexusTicketRequest Request(string action) => new(api.NexusInstance, round, First().Id,
                player.UserId, Guid.NewGuid(), action, "Result", true, tickets.NexusActivity(First()).Version,
                api.NexusDutyKey(staffId), Revision: First().Revision, OtherId: Second().Id, OtherRevision: Second().Revision);
            HttpStatusCode Send(ServerApi.NexusTicketRequest request)
            {
                var task = api.StartNexusTicketAction(actor, staff, request);
                Assert.That(task.IsCompletedSuccessfully, Is.True);
                return task.GetAwaiter().GetResult().Status;
            }
        });
        await pair.CleanReturnAsync();
    }
}
