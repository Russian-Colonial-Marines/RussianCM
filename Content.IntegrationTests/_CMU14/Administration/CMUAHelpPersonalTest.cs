using System.Linq;
using Content.Client.Administration.UI.Bwoink;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.IntegrationTests._CMU14.Administration;

[TestFixture, NonParallelizable]
public sealed class CMUAHelpPersonalTest : GameTest
{
    [Test]
    public async Task OnlyUrgentDeliveryOpensAClosedPlayerWindow()
    {
        var user = ServerSession!.UserId;
        await Client.WaitAssertion(() =>
        {
            using var player = new UserAHelpUIHandler(user);
            var staff = new NetUserId(Guid.NewGuid());
            var ticket = new CMUPersonalTicket(1, CMUTicketStatus.Claimed, true, null, null, 0, null);
            player.ApplyPersonalTicket(new CMUPersonalTicketEvent(ticket));
            player.ApplyPersonalTicket(new CMUPersonalTicketEvent(ticket,
                [new CMUPersonalLine(DateTime.UtcNow, false, "[command] plain text")]));
            Assert.That(player.IsOpen, Is.False, "Restoring history must not interrupt play");
            player.Receive(new SharedBwoinkSystem.BwoinkTextMessage(user, staff, "Silent", playSound: false));
            player.Receive(new SharedBwoinkSystem.BwoinkTextMessage(user, staff, "Normal"));
            Assert.That(player.IsOpen, Is.False);
            player.Receive(new SharedBwoinkSystem.BwoinkTextMessage(user, staff, "Summon", urgent: true));
            Assert.That(player.IsOpen, Is.True);
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var frame = ui.GetType().GetMethod("FrameUpdate")!.CreateDelegate<Action<FrameEventArgs>>(ui);
            for (var i = 0; i < 4; i++)
                frame(new FrameEventArgs(1f / 60));

            static IEnumerable<Control> Descendants(Control root)
            {
                foreach (var child in root.Children)
                {
                    yield return child;
                    foreach (var nested in Descendants(child))
                        yield return nested;
                }
            }

            var panel = Descendants(ui.WindowRoot).OfType<BwoinkPanel>().Single(p => p.VisibleInTree);
            Assert.That(panel.FindControl<OutputPanel>("TextOutput").Height, Is.Positive,
                "The status bar and input must leave space for conversation history");
            var width = panel.Width;
            player.ApplyPersonalTicket(new CMUPersonalTicketEvent(ticket with
            {
                Status = CMUTicketStatus.Closed,
                WaitingForPlayer = false,
                Outcome = CMUTicketOutcome.Resolved,
                ReopenUntilUtc = DateTime.UtcNow.AddMinutes(5),
                CloseReason = new string('W', CMUTicketLimits.MaxCloseReasonLength),
            }, []));
            for (var i = 0; i < 4; i++)
                frame(new FrameEventArgs(1f / 60));
            Assert.That(panel.Width, Is.LessThanOrEqualTo(width), "The explanation belongs in the scrollable history");
            var followUp = Descendants(ui.WindowRoot).OfType<Button>().Single(b =>
                b.VisibleInTree && b.Text == Robust.Shared.Localization.Loc.GetString("cmu-ahelp-follow-up"));
            followUp.Pressed = true;
            var draft = panel.FindControl<LineEdit>("SenderLineEdit");
            draft.Text = "An additional detail";
            var expired = player.FollowUp! with { ReopenUntilUtc = DateTime.UtcNow.AddSeconds(-1) };
            player.ApplyPersonalTicket(new CMUPersonalTicketEvent(expired));
            Assert.That(player.FollowUp, Is.EqualTo(expired), "Expiry must not switch a draft to a new ticket.");
            Assert.That(panel.CMUFollowUpExpired, Is.True);
            Assert.That(followUp.Visible, Is.True);
            followUp.Pressed = false;
            player.ApplyPersonalTicket(new CMUPersonalTicketEvent(expired));
            Assert.That(panel.CMUFollowUpExpired, Is.False);
            Assert.That(player.FollowUp, Is.Null);
            Assert.That(draft.Text, Is.EqualTo("An additional detail"));
            player.Close();
            player.Receive(new SharedBwoinkSystem.BwoinkTextMessage(user, SharedBwoinkSystem.SystemUserId, "Closed"));
            Assert.That(player.IsOpen, Is.False);
        });
    }

    [Test]
    public async Task ReconnectProjectsOnlyPublicBodiesAndOutcome()
    {
        var user = ServerSession!.UserId;
        await Server.WaitAssertion(() =>
        {
            var system = Server.System<CMUTicketSystem>();
            var staff = new NetUserId(Guid.NewGuid());
            var now = DateTime.UtcNow;
            system.Reset();
            system.RecordMessage(user, user, "Reporter", "Staff markup", false, true, now, "Question", minutesAgo: 5);
            system.RecordMessage(user, staff, "Hidden", "Internal note", true, false, now, "Never public");
            system.RecordMessage(user, staff, "Hidden", "Privileged link", false, false, now, "Reply");
            var context = system.GetTicket(user)!.Context!;
            Assert.That(context.IncidentTime, Is.EqualTo(context.RoundTime > TimeSpan.FromMinutes(5)
                ? context.RoundTime - TimeSpan.FromMinutes(5)
                : TimeSpan.Zero));
            Assert.That(system.BuildSnapshot(false).Tickets.Single().Context, Is.Null);
            system.TryClose(user, staff, "Hidden", "Public result", CMUTicketOutcome.IC);
            var view = system.BuildPersonalHistory(user);
            Assert.That(view.History!.Select(x => x.Body), Is.EqualTo(new[] { "Question", "Reply" }));
            Assert.That(view.Ticket!.CloseReason, Is.EqualTo("Public result"));
            Assert.That(view.Ticket.Outcome, Is.EqualTo(CMUTicketOutcome.IC));
            Assert.That(view.Ticket.ReopenRevision, Is.EqualTo(system.GetTicket(user)!.Revision));
            system.Reset();
            Assert.That(system.BuildPersonalHistory(user).History, Is.Empty);
        });
    }
}
