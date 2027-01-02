using Content.Client.Administration.UI.Bwoink;
using Content.Client.CMU14.Interface;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Bwoink;

public sealed partial class AHelpUIController
{
    private Button? _notice;
    internal bool HasUnreadAHelp => _hasUnreadAHelp;

    private void SendAHelp(NetUserId channel, string text, bool sound, bool adminOnly)
    {
        if (UIHelper is UserAHelpUIHandler player)
        {
            var reopen = player.FollowUp;
            _bwoinkSystem?.Send(channel, text, true, false, minutesAgo: player.MinutesAgo,
                reopenTicket: reopen?.Id ?? 0, reopenRevision: reopen?.ReopenRevision ?? 0);
            return;
        }

        _bwoinkSystem?.Send(channel, text, sound, adminOnly);
    }

    private void OnPersonalTicket(CMUPersonalTicketEvent ev, EntitySessionEventArgs args)
    {
        if (_playerManager.LocalUser == null || CMUHasAhelp())
            return;

        if (ev.History is { Length: 0 } && ev.Ticket == null)
        {
            ClearAHelpSession();
            return;
        }

        EnsureUIHelper();
        if (UIHelper is UserAHelpUIHandler player)
        {
            player.ApplyPersonalTicket(ev);
            if (!player.IsOpen && ev.History is { Length: > 0 } history &&
                (!history[^1].FromPlayer || ev.Ticket?.Status == CMUTicketStatus.Closed))
                UnreadAHelpReceived();
        }
    }

    private void ShowAHelpNotice()
    {
        HideAHelpNotice();
        var notice = _notice = new Button
        {
            Text = Loc.GetString("cmu-ahelp-new-reply"),
            MinHeight = 34,
        };
        notice.OnPressed += _ => Open();
        _uiManager.PopupRoot.AddChild(notice);
        LayoutContainer.SetAnchorPreset(notice, LayoutContainer.LayoutPreset.TopRight);
        LayoutContainer.SetGrowHorizontal(notice, LayoutContainer.GrowDirection.Begin);
        LayoutContainer.SetMarginRight(notice, -16);
        LayoutContainer.SetMarginTop(notice, 56);
        Timer.Spawn(TimeSpan.FromSeconds(7), () =>
        {
            if (_notice == notice)
                HideAHelpNotice();
        });
    }

    private void HideAHelpNotice()
    {
        _notice?.Orphan();
        _notice = null;
    }

    private void ClearAHelpSession()
    {
        HideAHelpNotice();
        UIHelper?.Dispose();
        UIHelper = null;
        _hasUnreadAHelp = false;
        UpdateUnreadState();
    }
}

public sealed partial class UserAHelpUIHandler
{
    private CMUPersonalTicket? _ticket;
    private readonly Label _state = new() { HorizontalExpand = true, ClipText = true };
    private readonly OptionButton _when = new();
    private readonly Button _followUp = new() { ToggleMode = true, Text = Loc.GetString("cmu-ahelp-follow-up") };
    private readonly RichTextLabel _outcome = new() { HorizontalExpand = true };

    internal CMUPersonalTicket? FollowUp => _followUp.Pressed ? _ticket : null;
    internal int MinutesAgo => _when.Visible ? _when.SelectedId : 0;

    private BoxContainer BuildPersonalPanel(BwoinkPanel chat)
    {
        var container = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var header = new BoxContainer { Margin = new Thickness(8, 6, 8, 0), SeparationOverride = 6, MinHeight = 32 };
        header.AddChild(_state);
        _when.AddItem(Loc.GetString("cmu-ahelp-when-now"), 0);
        foreach (var minutes in new[] { 1, 3, 5, 10, 15, 30, 60 })
            _when.AddItem(Loc.GetString("cmu-ahelp-when-ago", ("minutes", minutes)), minutes);
        _when.SelectId(0);
        _when.OnItemSelected += item => _when.SelectId(item.Id);
        _followUp.OnPressed += _ => RefreshStatus();
        header.AddChild(_when);
        header.AddChild(_followUp);
        container.AddChild(header);
        _outcome.Margin = new Thickness(8, 4, 8, 0);
        container.AddChild(_outcome);
        // The chat expands vertically below the status bar, including when an outcome is shown.
        container.AddChild(chat);
        RefreshStatus();
        return container;
    }

    internal void ApplyPersonalTicket(CMUPersonalTicketEvent update)
    {
        if (_ticket?.Id != update.Ticket?.Id || _ticket?.Status != update.Ticket?.Status)
        {
            _followUp.Pressed = false;
            _when.TrySelectId(0);
        }
        _ticket = update.Ticket;
        if (update.History is { } lines)
        {
            EnsureInit(_discordRelayActive);
            _chatPanel!.CMUClearLines();
            foreach (var line in lines)
            {
                var name = Loc.GetString(line.FromPlayer ? "cmu-ahelp-you" : "cmu-ahelp-staff");
                var content = $"[bold]{name}[/bold]  {FormattedMessage.EscapeText(line.Body)}";
                _chatPanel.ReceiveLine(new SharedBwoinkSystem.BwoinkTextMessage(_ownerId,
                    SharedBwoinkSystem.SystemUserId, content, line.SentAt, playSound: false), countUnread: false);
            }

            // Live closures already have a system line. Recreate it only on history replacement.
            if (_ticket is { Status: CMUTicketStatus.Closed, CloseReason: { } reason, ReopenUntilUtc: { } until })
            {
                var summary = Loc.GetString("cmu-ahelp-ticket-player-closed", ("reason", reason));
                _chatPanel.ReceiveLine(new SharedBwoinkSystem.BwoinkTextMessage(_ownerId,
                    SharedBwoinkSystem.SystemUserId, FormattedMessage.EscapeText(summary),
                    until.AddMinutes(-CMUTicketLimits.ReopenMinutes), playSound: false), countUnread: false);
            }
        }

        RefreshStatus();
        if (_ticket?.ReopenUntilUtc is { } expiry && expiry > DateTime.UtcNow)
        {
            Timer.Spawn(expiry - DateTime.UtcNow + TimeSpan.FromMilliseconds(100), () =>
            {
                if (_window != null && _ticket?.ReopenUntilUtc == expiry)
                    RefreshStatus();
            });
        }
    }

    private void RefreshStatus()
    {
        var closed = _ticket?.Status == CMUTicketStatus.Closed;
        var followUp = closed && _ticket?.ReopenUntilUtc > DateTime.UtcNow;
        // Expiring a selected follow-up must never turn a draft into a new ticket on Enter.
        // Keep the toggle available so the player can explicitly switch to a new report.
        var expired = _followUp.Pressed && !followUp;
        _followUp.Visible = followUp || expired;
        _followUp.Text = Loc.GetString(expired ? "cmu-ahelp-new" : "cmu-ahelp-follow-up");
        _followUp.ToolTip = expired ? Loc.GetString("cmu-ahelp-expired", ("id", _ticket?.Id ?? 0))
            : Loc.GetString("cmu-ahelp-follow-up-hint", ("minutes", CMUTicketLimits.ReopenMinutes));
        if (_chatPanel != null)
            _chatPanel.CMUFollowUpExpired = expired;
        _when.Visible = _ticket == null || closed && !_followUp.Pressed;
        var key = _ticket switch
        {
            null => "cmu-ahelp-new",
            { Status: CMUTicketStatus.Closed } when expired => "cmu-ahelp-expired",
            { Status: CMUTicketStatus.Closed } when _followUp.Pressed => "cmu-ahelp-adding",
            { Status: CMUTicketStatus.Closed } => "cmu-ahelp-closed",
            { WaitingForPlayer: true } => "cmu-ahelp-need-reply",
            { Status: CMUTicketStatus.Claimed } => "cmu-ahelp-in-progress",
            _ => "cmu-ahelp-queued",
        };
        _state.Text = _state.ToolTip = Loc.GetString(key, ("id", _ticket?.Id ?? 0));
        _state.FontColorOverride = _ticket?.WaitingForPlayer == true ? CrtTerminalPalette.Caution : CrtTerminalPalette.TextBright;
        _outcome.Visible = closed;
        if (closed)
        {
            var outcome = _ticket!.Outcome is { } category
                ? Loc.GetString("cmu-ahelp-outcome-" + category.ToString().ToLowerInvariant())
                : Loc.GetString("cmu-ahelp-result");
            _outcome.SetMessage(outcome);
        }
    }
}
