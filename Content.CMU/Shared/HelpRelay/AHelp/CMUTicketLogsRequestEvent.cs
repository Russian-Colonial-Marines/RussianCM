using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.HelpRelay.AHelp;

[Serializable, NetSerializable]
public sealed class CMUTicketLogsRequestEvent(CMUTicketKey key) : EntityEventArgs
{
    public readonly CMUTicketKey Key = key;
}
