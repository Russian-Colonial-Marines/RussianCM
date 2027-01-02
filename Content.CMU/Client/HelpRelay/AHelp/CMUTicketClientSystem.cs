using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;

namespace Content.Client.CMU14.HelpRelay.AHelp;

/// <summary>
/// Admin-side mirror of the server's AHelp tickets and channel history. The server snapshot replaces
/// it wholesale; live bwoink lines are appended by the AHelp UI so a rebuilt admin window can be
/// refilled without a round trip.
/// </summary>
public sealed class CMUTicketClientSystem : EntitySystem
{
    private readonly Dictionary<NetUserId, CMUTicketInfo> _tickets = new();
    private readonly Dictionary<NetUserId, List<CMUTicketMessageEntry>> _history = new();

    /// <summary>
    /// Any ticket was added, changed or cleared.
    /// </summary>
    public event Action? OnTicketsChanged;

    /// <summary>
    /// A full snapshot replaced the history. Raised after <see cref="OnTicketsChanged"/>.
    /// </summary>
    public event Action? OnSnapshotReceived;

    public IReadOnlyDictionary<NetUserId, List<CMUTicketMessageEntry>> History => _history;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeNetworkEvent<CMUTicketSnapshotEvent>(OnSnapshot);
        SubscribeNetworkEvent<CMUTicketUpdatedEvent>(OnUpdated);
        SubscribeNetworkEvent<CMUTicketStaffEvent>(ev =>
        {
            Scores = ev.Scores;
            Admins = ev.Admins;
            Watched.Clear();
            Watched.UnionWith(ev.Watched);
            OnTicketsChanged?.Invoke();
        });
    }

    public string[] Admins { get; private set; } = [];
    public IEnumerable<CMUTicketInfo> Tickets => _tickets.Values;

    public CMUTicketScore[] Scores { get; private set; } = [];
    public readonly HashSet<NetUserId> Watched = new();

    public void Viewed(CMUTicketInfo ticket)
        => RaiseNetworkEvent(new CMUTicketViewedEvent(ticket.Key));

    public CMUTicketInfo? GetTicket(NetUserId player)
        => _tickets.GetValueOrDefault(player);

    /// <summary>
    /// Keeps a live bwoink line so the admin window can be rebuilt from the mirror.
    /// </summary>
    public void RecordLine(SharedBwoinkSystem.BwoinkTextMessage message)
    {
        if (!_history.TryGetValue(message.UserId, out var lines))
            _history[message.UserId] = lines = new List<CMUTicketMessageEntry>();

        lines.Add(new CMUTicketMessageEntry(message.SentAt, message.TrueSender, message.Text, message.AdminOnly, message.PlaySound));
        if (lines.Count > CMUTicketLimits.MaxHistoryPerChannel)
            lines.RemoveRange(0, lines.Count - CMUTicketLimits.MaxHistoryPerChannel);
    }

    public void RequestSnapshot()
        => RaiseNetworkEvent(new CMUTicketSnapshotRequestEvent());

    public void Acknowledge(NetUserId player)
    {
        if (GetTicket(player) is { } ticket)
            RaiseNetworkEvent(new CMUTicketAcknowledgeRequestEvent(ticket.Key));
    }

    public void Claim(NetUserId player)
    {
        if (GetTicket(player) is { } ticket)
            RaiseNetworkEvent(new CMUTicketClaimRequestEvent(ticket.Key));
    }

    public void Unclaim(NetUserId player)
    {
        if (GetTicket(player) is { } ticket)
            RaiseNetworkEvent(new CMUTicketUnclaimRequestEvent(ticket.Key));
    }

    public void Close(NetUserId player, string reason)
    {
        if (GetTicket(player) is { } ticket)
            Close(ticket.Key, reason, CMUTicketOutcome.Resolved, false);
    }

    public void Close(CMUTicketKey key, string reason, CMUTicketOutcome outcome, bool incident)
        => RaiseNetworkEvent(new CMUTicketCloseRequestEvent(key, reason, outcome, incident));

    public void Handoff(CMUTicketKey key, string assignee, string note)
    {
        if (string.IsNullOrEmpty(assignee))
            RaiseNetworkEvent(new CMUTicketUnclaimRequestEvent(key, note));
        else
            RaiseNetworkEvent(new CMUTicketHandoffRequestEvent(key, assignee, note));
    }

    public void Link(CMUTicketKey key, CMUTicketKey other)
        => RaiseNetworkEvent(new CMUTicketLinkRequestEvent(key, other));

    public void Unlink(CMUTicketKey key) => RaiseNetworkEvent(new CMUTicketUnlinkRequestEvent(key));

    public void AddNote(CMUTicketKey key, string note) => RaiseNetworkEvent(new CMUTicketNoteRequestEvent(key, note));

    public void OpenLogs(CMUTicketKey key) => RaiseNetworkEvent(new CMUTicketLogsRequestEvent(key));

    private void OnSnapshot(CMUTicketSnapshotEvent ev)
    {
        _tickets.Clear();
        foreach (var ticket in ev.Tickets)
        {
            _tickets[ticket.Player] = ticket;
        }

        _history.Clear();
        foreach (var (channel, lines) in ev.History)
        {
            _history[channel] = lines;
        }

        OnTicketsChanged?.Invoke();
        OnSnapshotReceived?.Invoke();
    }

    private void OnUpdated(CMUTicketUpdatedEvent ev)
    {
        _tickets[ev.Ticket.Player] = ev.Ticket;
        OnTicketsChanged?.Invoke();
    }
}
