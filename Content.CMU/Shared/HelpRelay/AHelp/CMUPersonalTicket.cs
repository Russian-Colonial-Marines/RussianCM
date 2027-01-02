using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.HelpRelay.AHelp;

// Never put this on the personal event. Coordinates, faction and damage are privileged.
[Serializable, NetSerializable]
public sealed record AHelpContext(string Character, string Job, string Squad, string Faction,
    string Location, string Condition, string[] Damage, int Round, TimeSpan RoundTime, TimeSpan IncidentTime);

public sealed partial record CMUTicketInfo
{
    public AHelpContext? Context { get; init; }
}

[Serializable, NetSerializable]
public sealed record CMUPersonalTicket(int Id, CMUTicketStatus Status, bool WaitingForPlayer,
    string? CloseReason, DateTime? ReopenUntilUtc, ulong ReopenRevision, CMUTicketOutcome? Outcome);

[Serializable, NetSerializable]
public sealed record CMUPersonalLine(DateTime SentAt, bool FromPlayer, string Body);

/// <summary>History is present only on resync. A non-null empty array clears the previous round.</summary>
[Serializable, NetSerializable]
public sealed class CMUPersonalTicketEvent(CMUPersonalTicket? ticket, CMUPersonalLine[]? history = null) : EntityEventArgs
{
    public readonly CMUPersonalTicket? Ticket = ticket;
    public readonly CMUPersonalLine[]? History = history;
}
