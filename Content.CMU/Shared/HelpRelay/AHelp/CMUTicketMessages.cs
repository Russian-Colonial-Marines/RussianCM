using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.HelpRelay.AHelp;

[Serializable, NetSerializable]
public enum CMUTicketStatus : byte
{
    Open,
    Claimed,
    Closed,
}

/// <summary>
/// One AHelp line as admins saw it. <see cref="Text"/> is already formatted markup, so the client
/// replays it the same way it shows a live bwoink line.
/// </summary>
[Serializable, NetSerializable]
public sealed record CMUTicketMessageEntry(
    DateTime SentAt,
    NetUserId TrueSender,
    string Text,
    bool AdminOnly,
    bool PlaySound, // RuCM changes — CFB-18
    string? PlayerVisibleText = null); // RuCM changes — CFB-18: public body without admin formatting or names.

/// <summary>
/// The latest ticket of one player's AHelp channel. Closed tickets stay until round end so admins
/// can still see why they were closed. <see cref="AcknowledgedBy"/> is set when an admin sent the
/// canned "seen" reply and claimed the ticket. This survives a later claim or unclaim.
/// <see cref="AnsweredBy"/> is set when an admin first wrote a non-admin-only reply into the open
/// ticket; like the acknowledgement it survives a later claim or unclaim.
/// </summary>
[Serializable, NetSerializable]
public sealed partial record CMUTicketInfo(
    int Id,
    NetUserId Player,
    string PlayerName,
    CMUTicketStatus Status,
    NetUserId? ClaimedBy,
    string? ClaimedByName,
    NetUserId? AcknowledgedBy,
    string? AcknowledgedByName,
    NetUserId? AnsweredBy,
    string? AnsweredByName,
    DateTime OpenedAt,
    DateTime? ClosedAt,
    string? ClosedByName,
    string? CloseReason)
{
    public string[] Viewers { get; init; } = [];
    public DateTime? WaitingSince { get; init; }
    public bool WaitingForPlayer { get; init; }
    public int MinutesAgo { get; init; }
    public int? IncidentId { get; init; }
    public string? Handoff { get; init; }
    public CMUTicketOutcome? Outcome { get; init; }
    public ulong Revision { get; init; }
    public CMUTicketKey Key => new(Player, Id, Revision);
}

[Serializable, NetSerializable]
public sealed class CMUTicketViewedEvent(CMUTicketKey key) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
}

[Serializable, NetSerializable]
public sealed record CMUTicketScore(string Name, int Claims, int Resolved);

[Serializable, NetSerializable]
public sealed class CMUTicketStaffEvent(CMUTicketScore[] scores, NetUserId[] watched, string[] admins) : EntityEventArgs
{
    public readonly CMUTicketScore[] Scores = scores;
    public readonly NetUserId[] Watched = watched;
    public readonly string[] Admins = admins;
}

/// <summary>
/// Server to one admin: every ticket and the AHelp history of the most recently active ticket
/// channels, keyed by player channel. An empty snapshot means the round's tickets were cleared.
/// </summary>
[Serializable, NetSerializable]
public sealed class CMUTicketSnapshotEvent : EntityEventArgs
{
    public readonly List<CMUTicketInfo> Tickets;
    public readonly Dictionary<NetUserId, List<CMUTicketMessageEntry>> History;

    public CMUTicketSnapshotEvent(List<CMUTicketInfo> tickets, Dictionary<NetUserId, List<CMUTicketMessageEntry>> history)
    {
        Tickets = tickets;
        History = history;
    }
}

/// <summary>
/// Server to admins: one ticket was opened, acknowledged, answered, claimed, unclaimed or closed.
/// </summary>
[Serializable, NetSerializable]
public sealed class CMUTicketUpdatedEvent : EntityEventArgs
{
    public readonly CMUTicketInfo Ticket;

    public CMUTicketUpdatedEvent(CMUTicketInfo ticket)
        => Ticket = ticket;
}

/// <summary>
/// Client to server: resend the ticket snapshot, e.g. after the admin AHelp UI was rebuilt.
/// </summary>
[Serializable, NetSerializable]
public sealed class CMUTicketSnapshotRequestEvent : EntityEventArgs
{
}

[Serializable, NetSerializable]
public enum CMUTicketOutcome : byte
{
    Resolved,
    NoViolation,
    IC,
    InsufficientEvidence,
    Escalated,
    Duplicate,
    Technical,
}

/// <summary>
/// Capture this when opening an action dialog. Even a reused ticket number in a new round
/// will have a different revision, as will an incident whose membership or messages changed.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct CMUTicketKey(NetUserId Player, int Id, ulong Revision);

[Serializable, NetSerializable]
public sealed class CMUTicketClaimRequestEvent(CMUTicketKey key) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
}

[Serializable, NetSerializable]
public sealed class CMUTicketAcknowledgeRequestEvent(CMUTicketKey key) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
}

[Serializable, NetSerializable]
public sealed class CMUTicketUnclaimRequestEvent(CMUTicketKey key, string note = "") : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
    public readonly string Note = note;
}

[Serializable, NetSerializable]
public sealed class CMUTicketCloseRequestEvent(
    CMUTicketKey key, string reason, CMUTicketOutcome outcome, bool incident = false) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
    public readonly string Reason = reason;
    public readonly CMUTicketOutcome Outcome = outcome;
    public readonly bool Incident = incident;
}

[Serializable, NetSerializable]
public sealed class CMUTicketHandoffRequestEvent(CMUTicketKey key, string assignee, string note) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
    public readonly string Assignee = assignee;
    public readonly string Note = note;
}

[Serializable, NetSerializable]
public sealed class CMUTicketLinkRequestEvent(CMUTicketKey key, CMUTicketKey other) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
    public readonly CMUTicketKey Other = other;
}

[Serializable, NetSerializable]
public sealed class CMUTicketUnlinkRequestEvent(CMUTicketKey key) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
}

[Serializable, NetSerializable]
public sealed class CMUTicketNoteRequestEvent(CMUTicketKey key, string note) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
    public readonly string Note = note;
}

public static class CMUTicketLimits
{
    /// <summary>
    /// Longest close reason the server accepts, after trimming.
    /// </summary>
    public const int MaxCloseReasonLength = 500;
    public const int ReopenMinutes = 5;

    /// <summary>
    /// Lines kept per player channel, on the server and in the admin client mirror. The oldest are dropped first.
    /// </summary>
    public const int MaxHistoryPerChannel = 200;

    /// <summary>
    /// Most channels whose history one snapshot carries. Active tickets go first, then the most recently active.
    /// </summary>
    public const int MaxSnapshotChannels = 100;
}
