using System.Linq;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    // Unlike the display counters this never resets at round restart.
    private ulong _ticketRevision;
    private int _nextIncident = 1;

    partial void InitializePlayerTickets();
    partial void CaptureTicketContext(ref CMUTicketInfo ticket);
    partial void UpdatePlayerTicket(CMUTicketInfo ticket);
    partial void ResetPlayerTickets();

    public bool IsCurrent(CMUTicketKey key)
        => key.Revision != 0 && _tickets.TryGetValue(key.Player, out var ticket) && ticket.Key == key;

    private CMUTicketInfo[] ActiveMembers(int incident)
        => _tickets.Values.Where(ticket =>
            ticket.IncidentId == incident && ticket.Status != CMUTicketStatus.Closed).ToArray();

    private CMUTicketInfo[] Related(CMUTicketInfo ticket)
        => ticket.IncidentId is { } id ? ActiveMembers(id) : [ticket];

    // Only the admin mirror contains incident membership and comments. Updating a peer's revision
    // invalidates a stale group action even when the change was a message in another channel.
    private void PublishTicket(CMUTicketInfo ticket, bool notifyPeers = true, bool notifyPlayer = true)
    {
        ticket = ticket with
        {
            Revision = ++_ticketRevision,
            WaitingSince = ticket.Status == CMUTicketStatus.Closed ? null : NexusActivity(ticket).WaitingSince,
        };
        _tickets[ticket.Player] = ticket;
        SendTicketToAdmins(ticket);
        if (notifyPlayer)
            UpdatePlayerTicket(ticket);

        if (!notifyPeers || ticket.IncidentId is not { } incident)
            return;

        foreach (var peer in ActiveMembers(incident))
        {
            if (peer.Player == ticket.Player)
                continue;

            var changed = peer with { Revision = ++_ticketRevision };
            _tickets[peer.Player] = changed;
            SendTicketToAdmins(changed);
        }
    }

    public CMUTicketActionResult TryClose(CMUTicketKey key, NetUserId admin, string adminName,
        string reason, CMUTicketOutcome outcome, bool incident = false)
        => IsCurrent(key)
            ? TryClose(key.Player, admin, adminName, reason, outcome, incident)
            : CMUTicketActionResult.Stale;

    // Called after authenticating the player and preparing the new message, immediately before
    // recording it. If this fails the caller must keep the draft and never open another ticket.
    public bool TryPlayerReopen(NetUserId player, int ticketId, ulong revision)
    {
        if (!IsCurrent(new CMUTicketKey(player, ticketId, revision)))
            return false;

        var ticket = _tickets[player];
        if (!WithinReopenWindow(ticket, DateTime.UtcNow))
            return false;

        ticket = ReopenTicket(ticket);
        var line = Loc.GetString("cmu-ahelp-player-reopened", ("id", ticket.Id));
        AdminEcho(player, line, null);
        _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
            $"{ticket.PlayerName:player} added information and reopened AHelp ticket #{ticket.Id}");
        BroadcastUpdate(ticket, ticket.PlayerName, line);
        return true;
    }

    internal static bool WithinReopenWindow(CMUTicketInfo ticket, DateTime nowUtc)
    {
        if (ticket.Status != CMUTicketStatus.Closed || ticket.ClosedAt is not { } closed)
            return false;

        var age = nowUtc - closed.ToUniversalTime();
        return age >= TimeSpan.Zero && age <= TimeSpan.FromMinutes(CMUTicketLimits.ReopenMinutes);
    }

    private CMUTicketInfo ReopenTicket(CMUTicketInfo ticket)
    {
        // A previous group decision is final for the other players. A follow-up may be
        // linked again explicitly, without silently rejoining an active investigation.
        ticket = ticket with
        {
            Status = CMUTicketStatus.Open,
            ClosedAt = null,
            ClosedByName = null,
            CloseReason = null,
            Outcome = null,
            IncidentId = null,
            ClaimedBy = null,
            ClaimedByName = null,
            WaitingForPlayer = false,
            Handoff = null,
        };
        _tickets[ticket.Player] = ticket;
        return ticket;
    }

    public CMUTicketActionResult TryLink(CMUTicketKey key, CMUTicketKey other, NetUserId admin, string adminName)
    {
        if (!IsCurrent(key) || !IsCurrent(other))
            return CMUTicketActionResult.Stale;

        var first = _tickets[key.Player];
        var second = _tickets[other.Player];
        if (first.Status == CMUTicketStatus.Closed || second.Status == CMUTicketStatus.Closed)
            return CMUTicketActionResult.AlreadyClosed;
        if (first.Id == second.Id || first.IncidentId != null && first.IncidentId == second.IncidentId)
            return CMUTicketActionResult.InvalidAction;

        var id = first.IncidentId ?? second.IncidentId ?? _nextIncident++;
        var line = Loc.GetString("cmu-ahelp-incident-linked", ("admin", adminName), ("first", first.Id),
            ("second", second.Id), ("incident", id));
        // Snapshot both groups before changing either membership.
        var members = Related(first).Concat(Related(second)).ToArray();
        foreach (var member in members)
            UpdateMembership(member, id, adminName, line);

        _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
            $"{adminName:admin} ({admin}) linked AHelp tickets #{first.Id} and #{second.Id} in incident #{id}");
        return CMUTicketActionResult.Success;
    }

    public CMUTicketActionResult TryUnlink(CMUTicketKey key, NetUserId admin, string adminName)
    {
        if (!IsCurrent(key))
            return CMUTicketActionResult.Stale;
        var ticket = _tickets[key.Player];
        if (ticket.Status == CMUTicketStatus.Closed || ticket.IncidentId is not { } id)
            return CMUTicketActionResult.InvalidAction;

        var members = ActiveMembers(id);
        var line = Loc.GetString("cmu-ahelp-incident-unlinked", ("admin", adminName), ("id", ticket.Id), ("incident", id));
        foreach (var member in members)
            UpdateMembership(member, member.Id == ticket.Id || members.Length <= 2 ? null : id, adminName, line);

        _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
            $"{adminName:admin} ({admin}) unlinked AHelp ticket #{ticket.Id} from incident #{id}");
        return CMUTicketActionResult.Success;
    }

    private void UpdateMembership(CMUTicketInfo ticket, int? incident, string author, string line)
    {
        ticket = ticket with { IncidentId = incident };
        _tickets[ticket.Player] = ticket;
        AdminEcho(ticket.Player, line, author, relay: false);
        BroadcastUpdate(ticket, author, line, notifyPeers: false, notifyPlayer: false);
    }

    public CMUTicketActionResult TryIncidentNote(CMUTicketKey key, NetUserId admin, string adminName, string note)
    {
        if (!IsCurrent(key))
            return CMUTicketActionResult.Stale;
        var ticket = _tickets[key.Player];
        if (ticket.Status == CMUTicketStatus.Closed || ticket.IncidentId is not { } id || !ValidNote(note))
            return CMUTicketActionResult.InvalidAction;

        var line = Loc.GetString("cmu-ahelp-incident-note", ("admin", adminName), ("incident", id), ("note", note.Trim()));
        foreach (var member in ActiveMembers(id))
        {
            AdminEcho(member.Player, line, adminName, relay: false);
            BroadcastUpdate(member, adminName, line, "comment", notifyPeers: false, notifyPlayer: false);
        }
        _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
            $"{adminName:admin} ({admin}) added a staff note to AHelp incident #{id}");
        return CMUTicketActionResult.Success;
    }

    public CMUTicketActionResult TryHandoff(CMUTicketKey key, NetUserId admin, string adminName, string assignee, string note)
    {
        if (!IsCurrent(key))
            return CMUTicketActionResult.Stale;
        if (!ValidNote(note) || string.IsNullOrWhiteSpace(assignee))
            return CMUTicketActionResult.InvalidAction;

        var recipient = GetTicketAdmins().FirstOrDefault(session => session.Channel.IsConnected &&
            string.Equals(session.Name, assignee.Trim(), StringComparison.OrdinalIgnoreCase));
        if (recipient == null || recipient.UserId == admin)
            return CMUTicketActionResult.NoAssignee;

        return NexusAssign(key.Player, admin, adminName, recipient.UserId, recipient.Name, note);
    }

    private static bool ValidNote(string note, bool optional = false)
        => note is { Length: <= CMUTicketLimits.MaxCloseReasonLength } &&
            (optional || !string.IsNullOrWhiteSpace(note)) && !note.Any(char.IsControl);

    private void AddHandoffNote(CMUTicketInfo ticket, string author, string note)
    {
        if (string.IsNullOrWhiteSpace(note))
            return;

        var line = Loc.GetString("cmu-ahelp-handoff-note", ("admin", author), ("id", ticket.Id), ("note", note.Trim()));
        AdminEcho(ticket.Player, line, author, relay: false);
    }

    private void OnLinkRequest(CMUTicketLinkRequestEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (IsTicketAdmin(admin))
            SendFailure(admin, ev.Key.Player, TryLink(ev.Key, ev.Other, admin.UserId, admin.Name));
    }

    private void OnUnlinkRequest(CMUTicketUnlinkRequestEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (IsTicketAdmin(admin))
            SendFailure(admin, ev.Key.Player, TryUnlink(ev.Key, admin.UserId, admin.Name));
    }

    private void OnNoteRequest(CMUTicketNoteRequestEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (IsTicketAdmin(admin))
            SendFailure(admin, ev.Key.Player, TryIncidentNote(ev.Key, admin.UserId, admin.Name, ev.Note));
    }

    private void OnHandoffRequest(CMUTicketHandoffRequestEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (IsTicketAdmin(admin))
            SendFailure(admin, ev.Key.Player, TryHandoff(ev.Key, admin.UserId, admin.Name, ev.Assignee, ev.Note));
    }
}
