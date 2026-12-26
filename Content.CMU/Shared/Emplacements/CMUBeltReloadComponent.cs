using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Emplacements;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUBeltReloadComponent : Component
{
    [DataField(required: true)]
    public TimeSpan Delay;
}

[Serializable, NetSerializable]
public sealed partial class CMUBeltReloadDoAfterEvent : DoAfterEvent
{
    public readonly NetEntity? Previous;

    public CMUBeltReloadDoAfterEvent(NetEntity? previous)
    {
        Previous = previous;
    }

    public override DoAfterEvent Clone() => new CMUBeltReloadDoAfterEvent(Previous);
}
