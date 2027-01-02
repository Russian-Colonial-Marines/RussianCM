using System.Linq;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;
using Robust.Shared.Timing;

// ReSharper disable once CheckNamespace
namespace Content.Client.Administration.UI.Bwoink;

public sealed partial class BwoinkControl
{
    private void CMUInitQueue()
    {
        var group = new ButtonGroup(false);
        foreach (var button in new[] { CMUAll, CMUActive, CMUUnassigned, CMUWaiting, CMUPlayerTurn, CMUMine, CMUUnread, CMUClosed })
        {
            button.Group = group;
            button.OnPressed += _ => ChannelSelector.PopulateList();
        }

        CMUReset.OnPressed += _ =>
        {
            CMUAll.Pressed = true;
            ChannelSelector.StopFiltering();
            ChannelSelector.PopulateList();
            ChannelSelector.CMUSearch.GrabKeyboardFocus();
        };
        CMUProfile.OnPressed += _ =>
        {
            if (_currentPlayer is { } player && _adminManager.CanCommand(AdminCommandSyntax.NamePlayerPanel))
                _console.ExecuteCommand(CommandParsing.EscapeCommand(AdminCommandSyntax.NamePlayerPanel, player.SessionId.ToString()));
        };

        ChannelSelector.CMUSearch.PlaceHolder = Loc.GetString("cmu-triage-search");
        ChannelSelector.CMUSearch.ToolTip = Loc.GetString("cmu-triage-search-hint");
        ChannelSelector.CMUFilter = CMUFilterQueue;
    }

    private void CMUUpdateAccount()
    {
        CMUQueueBar.Visible = _ui.GetUIController<AHelpUIController>().CMUHasAhelp();
        CMUProfile.Visible = _adminManager.CanCommand(AdminCommandSyntax.NamePlayerPanel);
        CMUPlayerActions.Visible = _currentPlayer != null;
        if (_currentPlayer is not { } player)
        {
            CMUAccount.Text = Loc.GetString("cmu-triage-none");
            CMUAccount.ToolTip = null;
            return;
        }

        var state = Loc.GetString(player.Connected ? "cmu-triage-online" : "cmu-triage-offline");
        CMUAccount.Text = string.Join("  ·  ", new[] { player.Username, player.CharacterName, state }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        CMUAccount.ToolTip = $"{CMUAccount.Text}\n{player.SessionId}";
    }

    private IEnumerable<PlayerInfo> CMUFilterQueue(IReadOnlyList<PlayerInfo> players, string query)
    {
        // PlayerInfo compares by account only. Do not keep the previous body after a respawn.
        if (_currentPlayer is { } selected)
        {
            var updated = players.FirstOrDefault(p => p.SessionId == selected.SessionId);
            if (!ReferenceEquals(updated, selected))
            {
                _currentPlayer = updated;
                UpdateButtons();
                if (updated == null)
                    AHelpHelper.HideAllPanels();
            }
        }

        var terms = query.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries);
        var all = 0;
        var active = 0;
        var closed = 0;
        var waiting = 0;
        var unassigned = 0;
        var playerTurn = 0;
        var mine = 0;
        var unread = 0;
        foreach (var player in players)
        {
            var id = player.SessionId;
            var ticket = _cmuTickets?.GetTicket(id);
            if (terms.Length > 0 && !CMUMatchesConversation(player, ticket, _cmuTickets?.History.GetValueOrDefault(id), terms))
                continue;

            var open = ticket is { Status: not CMUTicketStatus.Closed };
            var resolved = ticket is { Status: CMUTicketStatus.Closed };
            var pending = open && ticket?.WaitingSince != null;
            var free = open && ticket?.ClaimedBy == null;
            var asked = open && ticket?.WaitingForPlayer == true;
            var owned = open && ticket?.ClaimedBy != null && ticket.ClaimedBy == _cmuPlayerManager.LocalUser;
            var fresh = AHelpHelper.TryGetChannel(id, out var panel) && panel.Unread > 0;
            all++;
            if (open)
                active++;
            if (resolved)
                closed++;
            if (pending)
                waiting++;
            if (free)
                unassigned++;
            if (asked)
                playerTurn++;
            if (owned)
                mine++;
            if (fresh)
                unread++;
            if (CMUAll.Pressed || CMUActive.Pressed && open || CMUWaiting.Pressed && pending
                || CMUUnassigned.Pressed && free || CMUPlayerTurn.Pressed && asked
                || CMUMine.Pressed && owned || CMUUnread.Pressed && fresh || CMUClosed.Pressed && resolved)
                yield return player;
        }

        CMUAll.Text = Loc.GetString("cmu-triage-all", ("n", all));
        CMUActive.Text = Loc.GetString("cmu-triage-active", ("n", active));
        CMUWaiting.Text = Loc.GetString("cmu-triage-waiting", ("n", waiting));
        CMUUnassigned.Text = Loc.GetString("cmu-triage-unassigned", ("n", unassigned));
        CMUPlayerTurn.Text = Loc.GetString("cmu-triage-player", ("n", playerTurn));
        CMUMine.Text = Loc.GetString("cmu-triage-mine", ("n", mine));
        CMUUnread.Text = Loc.GetString("cmu-triage-unread", ("n", unread));
        CMUClosed.Text = Loc.GetString("cmu-triage-resolved", ("n", closed));
        CMUReset.Disabled = CMUAll.Pressed && query.Length == 0;
    }

    private float _cmuClock;

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!VisibleInTree || _cmuTickets == null)
            return;

        _cmuClock += args.DeltaSeconds;
        if (_cmuClock < 10)
            return;
        _cmuClock = 0;

        if (_cmuTickets.Tickets.Any(t => t.WaitingSince != null))
        {
            ChannelSelector.PopulateList();
            CMUUpdateTicketControls();
        }
    }

    private static string CMUWait(CMUTicketInfo ticket)
    {
        if (ticket.WaitingSince is not { } start)
            return ticket.WaitingForPlayer ? Loc.GetString("cmu-triage-requested") : "";

        var elapsed = DateTime.UtcNow - DateTime.SpecifyKind(start, DateTimeKind.Utc);
        return Loc.GetString("cmu-triage-age", ("minutes", Math.Max(0, (int) elapsed.TotalMinutes)));
    }

    // A reply or claim can leave a ticket open. A new message from its author starts
    // another wait, even if a previous reply has already been recorded.
    private static int CMUCompareTickets(CMUTicketInfo? left, CMUTicketInfo? right)
    {
        if (left == null || right == null || left.Status == CMUTicketStatus.Closed || right.Status == CMUTicketStatus.Closed)
            return 0;

        var waiting = right.WaitingSince.HasValue.CompareTo(left.WaitingSince.HasValue);
        if (waiting != 0)
            return waiting;

        var age = Nullable.Compare(left.WaitingSince, right.WaitingSince);
        return age != 0 ? age : left.ClaimedBy.HasValue.CompareTo(right.ClaimedBy.HasValue);
    }

    internal static bool CMUMatchesConversation(
        PlayerInfo player,
        CMUTicketInfo? ticket,
        IReadOnlyList<CMUTicketMessageEntry>? history,
        string[] terms)
    {
        foreach (var term in terms)
        {
            if (term.StartsWith('#') && int.TryParse(term.AsSpan(1), out var number))
            {
                if (ticket?.Id != number)
                    return false;
                continue;
            }

            // A UUID mentioned in someone else's chat must not select that conversation.
            if (Guid.TryParse(term, out var uid))
            {
                if (uid != player.SessionId.UserId)
                    return false;
                continue;
            }

            if (player.Username.Contains(term, StringComparison.OrdinalIgnoreCase)
                || player.CharacterName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || player.IdentityName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || player.StartingJob.Contains(term, StringComparison.OrdinalIgnoreCase)
                || history != null && history.Any(line => line.Text.Contains(term, StringComparison.OrdinalIgnoreCase)))
                continue;
            return false;
        }

        return true;
    }
}
