using System.Linq;
using Content.Client.Administration.Systems;
using Content.Client.CMU14.HelpRelay.AHelp;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.Player;
using Robust.Shared.Network;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.UserInterface.Controls;

// ReSharper disable once CheckNamespace
namespace Content.Client.Administration.UI.Bwoink;

// CMU14 class: AHelp ticket status, acknowledge, claim and close controls for the admin AHelp window.
// Visibility here is only convenience; the server rechecks Adminhelp on every request.
public sealed partial class BwoinkControl
{
    [Dependency] private IEntitySystemManager _cmuEntitySystems = default!;
    [Dependency] private IPlayerManager _cmuPlayerManager = default!;

    private CMUTicketClientSystem? _cmuTickets;
    private CMUTicketCloseWindow? _cmuCloseWindow;

    private void CMUInitTickets()
    {
        if (!_cmuEntitySystems.TryGetEntitySystem(out _cmuTickets))
            return;

        _cmuTickets.OnTicketsChanged += CMUOnTicketsChanged;

        CMUTicketAcknowledge.OnPressed += _ =>
        {
            if (_currentPlayer != null)
                _cmuTickets?.Acknowledge(_currentPlayer.SessionId);
        };

        CMUTicketClaim.OnPressed += _ =>
        {
            if (_currentPlayer == null || _cmuTickets == null)
                return;

            var player = _currentPlayer.SessionId;
            var ticket = _cmuTickets.GetTicket(player);
            if (ticket?.ClaimedBy != null && ticket.ClaimedBy == _cmuPlayerManager.LocalUser)
                _cmuTickets.Unclaim(player);
            else
                _cmuTickets.Claim(player);
        };

        CMUTicketClose.OnPressed += _ => CMUOpenCloseWindow();
        CMUHandoff.OnPressed += _ => CMUOpenHandoff();
        CMUContext.OnPressed += _ => CMUShowContext();
        CMUIncident.OnPressed += _ => CMUOpenIncident();
        CMUIncidentLogs.OnPressed += _ =>
        {
            if (CMUSelectedTicket is { Context: not null } ticket && _adminManager.HasFlag(AdminFlags.Logs))
                _cmuTickets?.OpenLogs(ticket.Key);
        };
        CMUResponses.OnPressed += _ => CMUOpenStaffWindow(true);
        CMUTotals.OnPressed += _ => CMUOpenStaffWindow(false);
    }

    /// <summary>
    /// Idempotent. Also called by the AHelp handler on dispose, because a replaced handler closes
    /// its window without disposing this control, which would otherwise stay subscribed.
    /// </summary>
    internal void CMUShutdownTickets()
    {
        if (_cmuTickets != null)
            _cmuTickets.OnTicketsChanged -= CMUOnTicketsChanged;
        _cmuStaffWindow?.Close();
        _adminManager.AdminStatusUpdated -= UpdateButtons;
        ChannelSelector.CMUFilter = null;
        _cmuTickets = null;

        _cmuCloseWindow?.Close();
        _cmuCloseWindow = null;
    }

    private void CMUOnTicketsChanged()
    {
        if (Disposed)
            return;

        ChannelSelector.PopulateList();
        CMUUpdateTicketControls();
    }

    private DefaultWindow? _cmuStaffWindow;

    private bool CMUHasActiveTicket(NetUserId player)
        => _cmuTickets?.GetTicket(player) is { Status: not CMUTicketStatus.Closed };

    private void CMUOpenStaffWindow(bool responses)
    {
        if (_cmuTickets == null)
            return;

        _cmuStaffWindow?.Close();
        var window = _cmuStaffWindow = new DefaultWindow
        {
            Title = Loc.GetString(responses ? "cmu-ahelp-responses" : "cmu-ahelp-scores"),
            MinSize = new System.Numerics.Vector2(360, 200),
        };
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        window.Contents.AddChild(new ScrollContainer { Children = { list }, HScrollEnabled = false });
        if (responses && _currentPlayer is { } selected)
        {
            foreach (var id in new[] { "handling", "ic", "mentor", "details", "unrelated", "thanks" })
            {
                var reply = Loc.GetString("cmu-ahelp-reply-" + id);
                var button = new Button { Text = Loc.GetString("cmu-ahelp-label-" + id), ToolTip = reply };
                button.OnPressed += _ =>
                {
                    window.Close();
                    if (_currentPlayer?.SessionId == selected.SessionId)
                        AHelpHelper.EnsurePanel(selected.SessionId).CMUInsertReply(reply, id == "details");
                };
                list.AddChild(button);
            }
        }
        else
        {
            list.AddChild(new Label { Text = Loc.GetString("cmu-ahelp-score-heading") });
            foreach (var score in _cmuTickets.Scores)
                list.AddChild(new Label { Text = Loc.GetString("cmu-ahelp-score",
                    ("name", score.Name), ("claims", score.Claims), ("closed", score.Resolved)) });
        }

        window.OpenCentered();
    }

    private CMUTicketInfo? CMUSelectedTicket =>
        _currentPlayer == null ? null : _cmuTickets?.GetTicket(_currentPlayer.SessionId);

    private void CMUOpenCloseWindow(bool incident = false)
    {
        if (CMUSelectedTicket is not { Status: not CMUTicketStatus.Closed } ticket || _cmuTickets == null)
            return;

        var members = incident ? CMUIncidentMembers(ticket) : [ticket];
        if (incident && members.Length < 2)
            return;

        _cmuCloseWindow?.Close();
        var window = _cmuCloseWindow = new CMUTicketCloseWindow(ticket.Key, members);
        window.OnConfirm += (reason, outcome) =>
        {
            if (CMUSelectedTicket?.Key == window.Key && _ui.GetUIController<AHelpUIController>().CMUHasAhelp())
                _cmuTickets?.Close(window.Key, reason, outcome, incident);
        };
        window.OnClose += () => _cmuCloseWindow = null;
        window.OpenCentered();
    }

    internal void SendStaffMessage(NetUserId channel, string text)
    {
        if (_currentPlayer?.SessionId != channel || !AHelpHelper.TryGetChannel(channel, out var panel)
            || !_ui.GetUIController<AHelpUIController>().CMUHasAhelp())
            return;

        var activeId = CMUSelectedTicket is { Status: not CMUTicketStatus.Closed } ticket ? ticket.Id : 0;
        var internalNote = panel.CMUIsPrivate;
        var alert = panel.CMUAlert;
        _cmuEntitySystems.GetEntitySystem<BwoinkSystem>().Send(channel, text,
            playSound: !internalNote && alert != BwoinkPanel.CMUAlertMode.Silent,
            adminOnly: internalNote,
            urgent: !internalNote && alert == BwoinkPanel.CMUAlertMode.Urgent,
            requestDetails: !internalNote && activeId != 0 && panel.CMURequestsDetails,
            expectedTicket: activeId);
        if (!internalNote)
            panel.CMUResetOptions();
    }

    private string CMUTicketGlyph(NetUserId player)
    {
        if (_cmuTickets?.GetTicket(player) is not { } ticket)
            return "";

        var marker = ticket.Status switch
        {
            CMUTicketStatus.Closed => Loc.GetString("cmu-triage-closed"),
            CMUTicketStatus.Claimed when ticket.ClaimedBy == _cmuPlayerManager.LocalUser => Loc.GetString("cmu-triage-own"),
            CMUTicketStatus.Claimed => ticket.ClaimedByName,
            _ => Loc.GetString("cmu-triage-open"),
        };
        var incident = ticket.IncidentId is { } id ? Loc.GetString("cmu-triage-group", ("id", id)) : "";
        var parts = new[] { $"#{ticket.Id}", CMUWait(ticket), marker, incident };
        return string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p))) + "  ";
    }

    private void CMUUpdateTicketControls()
    {
        // Through the AHelp controller so in-game admins, who are inactive, keep the ticket controls.
        var visible = _cmuTickets != null && _ui.GetUIController<AHelpUIController>().CMUHasAhelp();
        CMUTicketRow.Visible = visible;
        CMUStaffRow.Visible = visible;
        var ticket = CMUSelectedTicket;
        if (_cmuCloseWindow is { } close)
        {
            if (!visible || ticket == null)
                close.Close();
            else if (close.Key != ticket.Key)
                close.Recheck(ticket, close.IsGroup ? CMUIncidentMembers(ticket) : [ticket]);
        }
        if (!visible || _cmuModalKey.HasValue && _cmuModalKey != ticket?.Key)
            _cmuStaffWindow?.Close();
        if (!visible)
            return;

        var active = ticket is { Status: not CMUTicketStatus.Closed };
        if (_currentPlayer != null && AHelpHelper.TryGetChannel(_currentPlayer.SessionId, out var panel))
            panel.CMUEnableComposer(active ? ticket!.Id : 0);

        CMUHandoff.Disabled = !active;
        CMUContext.Visible = _adminManager.HasFlag(AdminFlags.Logs);
        CMUContext.Disabled = ticket?.Context == null;
        CMUIncident.Disabled = !active;
        CMUIncident.Text = ticket?.IncidentId is { } group
            ? Loc.GetString("cmu-ahelp-group-title", ("id", group))
            : Loc.GetString("cmu-ahelp-incident-open");
        CMUIncidentLogs.Visible = ticket?.Context != null && _adminManager.HasFlag(AdminFlags.Logs);
        CMUHandoffNote.Visible = ticket?.Handoff != null;
        CMUHandoffNote.Text = Loc.GetString("cmu-ahelp-delegation", ("note", ticket?.Handoff ?? ""));
        CMUHandoffNote.ToolTip = CMUHandoffNote.Text;
        CMUTicketClaim.Disabled = !active;
        CMUResponses.Disabled = _currentPlayer == null;
        CMUViewers.Text = ticket == null ? "" : Loc.GetString("cmu-ahelp-seen",
            ("names", ticket.Viewers.Length == 0 ? "—" : string.Join(", ", ticket.Viewers)));
        CMUViewers.ToolTip = CMUViewers.Text;
        CMUTicketClose.Disabled = !active;
        CMUTicketAcknowledge.Disabled = ticket is not { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null };

        var mine = ticket?.ClaimedBy != null && ticket.ClaimedBy == _cmuPlayerManager.LocalUser;
        CMUTicketClaim.Text = Loc.GetString(mine
            ? "cmu-ahelp-ticket-unclaim"
            : ticket?.ClaimedBy != null
                ? "cmu-ahelp-ticket-take-over"
                : "cmu-ahelp-ticket-claim");

        var status = ticket switch
        {
            null => Loc.GetString("cmu-ahelp-ticket-status-none"),
            { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null } t => Loc.GetString("cmu-ahelp-ticket-status-open", ("id", t.Id)),
            { Status: CMUTicketStatus.Open, AnsweredBy: not null } t => Loc.GetString("cmu-ahelp-ticket-status-answered",
                ("id", t.Id),
                ("admin", t.AnsweredByName ?? string.Empty)),
            { Status: CMUTicketStatus.Open } t => Loc.GetString("cmu-ahelp-ticket-status-acknowledged",
                ("id", t.Id),
                ("admin", t.AcknowledgedByName ?? string.Empty)),
            { Status: CMUTicketStatus.Claimed } t => Loc.GetString("cmu-ahelp-ticket-status-claimed",
                ("id", t.Id),
                ("admin", t.ClaimedByName ?? string.Empty)),
            { } t => Loc.GetString("cmu-ahelp-ticket-status-closed",
                ("id", t.Id),
                ("admin", t.ClosedByName ?? string.Empty),
                ("reason", t.CloseReason ?? string.Empty)),
        };
        if (active && CMUWait(ticket!) is { Length: > 0 } wait)
            status = $"{status} · {wait}";
        if (ticket?.Outcome is { } outcome)
            status = $"{CMUTicketCloseWindow.Describe(outcome)} · {status}";
        CMUTicketStatusLabel.Text = status;
        CMUTicketStatusLabel.ToolTip = status;
    }
}

// The two inputs own independent drafts, recall history and cursor positions per player.
public sealed partial class BwoinkPanel
{
    internal enum CMUAlertMode { Normal, Silent, Urgent }

    internal bool CMUIsPrivate => CMUPrivate.Pressed;
    internal bool CMURequestsDetails => CMUAsk.Pressed;
    internal CMUAlertMode CMUAlert => (CMUAlertMode) CMUSound.SelectedId;
    private int _cmuComposerTicket;

    internal void CMUEnableComposer(int ticketId)
    {
        if (!CMUComposer.Visible)
        {
            CMUComposer.Visible = true;
            var group = new ButtonGroup(false);
            CMUReply.Group = group;
            CMUPrivate.Group = group;
            CMUReply.OnPressed += _ => CMUSwitchAudience(false);
            CMUPrivate.OnPressed += _ => CMUSwitchAudience(true);
            CMUSound.AddItem(Loc.GetString("cmu-ahelp-sound-normal"), (int) CMUAlertMode.Normal);
            CMUSound.AddItem(Loc.GetString("cmu-ahelp-sound-silent"), (int) CMUAlertMode.Silent);
            CMUSound.AddItem(Loc.GetString("cmu-ahelp-sound-urgent"), (int) CMUAlertMode.Urgent);
            CMUSound.OnItemSelected += args => CMUSound.SelectId(args.Id);
            CMUPrivateEdit.OnTextEntered += args =>
            {
                if (!CMUIsPrivate || string.IsNullOrWhiteSpace(args.Text))
                    return;
                _messageSender.Invoke(args.Text);
                CMUPrivateEdit.Clear();
            };
        }

        if (_cmuComposerTicket != ticketId)
        {
            _cmuComposerTicket = ticketId;
            CMUResetOptions();
        }
        CMUAsk.Disabled = ticketId == 0 || CMUIsPrivate;
    }

    internal void CMUResetOptions()
    {
        CMUAsk.Pressed = false;
        CMUSound.SelectId((int) CMUAlertMode.Normal);
    }

    internal void CMUSwitchAudience(bool staff)
    {
        (staff ? CMUPrivate : CMUReply).Pressed = true;
        SenderLineEdit.Visible = !staff;
        CMUPrivateEdit.Visible = staff;
        CMUSound.Disabled = staff;
        CMUAsk.Disabled = staff || _cmuComposerTicket == 0;
        (staff ? CMUPrivateEdit : SenderLineEdit).GrabKeyboardFocus();
    }

    internal void CMUInsertReply(string text, bool ask)
    {
        CMUSwitchAudience(false);
        CMUAsk.Pressed = ask && !CMUAsk.Disabled;
        SenderLineEdit.Text = string.IsNullOrWhiteSpace(SenderLineEdit.Text) ? text : SenderLineEdit.Text + " " + text;
        SenderLineEdit.CursorPosition = SenderLineEdit.Text.Length;
    }
}
