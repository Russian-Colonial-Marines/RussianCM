using Content.Client.Administration.UI.Bwoink;
using Content.Client.CMU14.HelpRelay.AHelp;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Network;

namespace Content.IntegrationTests._CMU14.Administration;

[TestFixture, NonParallelizable]
public sealed class CMUAHelpStaffUiTest : GameTest
{
    [Test]
    public async Task InternalNotesNeverPopulateReplyHistoryOrDraft()
    {
        await Client.WaitAssertion(() =>
        {
            var submitted = new List<string>();
            using var window = new DefaultWindow();
            var panel = new BwoinkPanel(submitted.Add);
            window.Contents.AddChild(panel);
            window.OpenCentered();
            try
            {
                panel.CMUEnableComposer(1);
                var reply = panel.FindControl<HistoryLineEdit>("SenderLineEdit");
                var note = panel.FindControl<HistoryLineEdit>("CMUPrivateEdit");
                reply.Text = "What happened?";
                panel.CMUSwitchAudience(true);
                note.Text = "Private draft";
                panel.CMUSwitchAudience(false);
                Assert.That(reply.Text, Is.EqualTo("What happened?"));
                Assert.That(note.Visible, Is.False);
                panel.CMUSwitchAudience(true);
                Assert.That(note.Text, Is.EqualTo("Private draft"));
                note.ForceSubmitText();
                Assert.That(submitted, Is.EqualTo(new[] { "Private draft" }));
                Assert.That(note.History, Does.Contain("Private draft"));
                Assert.That(reply.History, Is.Empty);
                Assert.That(reply.Text, Is.EqualTo("What happened?"));

                panel.CMUInsertReply("When?", true);
                Assert.That(panel.CMUIsPrivate, Is.False);
                Assert.That(panel.CMURequestsDetails, Is.True);
                Assert.That(reply.Text, Is.EqualTo("What happened? When?"));
                panel.CMUEnableComposer(2);
                Assert.That(panel.CMURequestsDetails, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Test]
    public async Task GroupResolutionRequiresAnotherReviewAfterMessagesAndClosesOnMembershipChange()
    {
        await Client.WaitAssertion(() =>
        {
            var ticket = new CMUTicketInfo(1, new NetUserId(Guid.NewGuid()), "Reporter", CMUTicketStatus.Open,
                null, null, null, null, null, null, DateTime.UtcNow, null, null, null) { Revision = 1, IncidentId = 5 };
            var other = ticket with { Id = 2, Player = new NetUserId(Guid.NewGuid()), PlayerName = "Witness" };
            using var window = new CMUTicketCloseWindow(ticket.Key, [ticket, other]);
            window.OpenCentered();
            try
            {
                var outcome = window.FindControl<OptionButton>("Outcome");
                outcome.SelectId((int) CMUTicketOutcome.Technical);
                window.ReasonEdit.InsertAtCursor("Reviewed.");
                Assert.That(window.ConfirmButton.Disabled, Is.False);

                var update = ticket with { Revision = 2 };
                window.Recheck(update, [update, other]);
                Assert.That(window.IsOpen, Is.True);
                Assert.That(window.ReasonEdit.Text, Is.EqualTo("Reviewed."));
                Assert.That(window.ConfirmButton.Disabled, Is.True);
                Assert.That(window.Key, Is.EqualTo(update.Key));

                var changed = update with { Revision = 3, IncidentId = null };
                window.Recheck(changed, [changed]);
                Assert.That(window.IsOpen, Is.False);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
