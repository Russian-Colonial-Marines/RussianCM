using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Weapons.Shields;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RuMCBallisticShieldComponent : Component
{
    [DataField]
    public TimeSpan RaiseTime = TimeSpan.FromSeconds(3);

    /// <summary>Full protected arc in degrees, centred on the holder's facing.</summary>
    [DataField]
    public float Arc = 140f;

    [DataField(required: true)]
    public FixedPoint2 Threshold;

    [DataField]
    public float Speed = 1f;

    [DataField]
    public float CarrySpeed = 1f;

    [AutoNetworkedField]
    public bool Broken;

    [DataField(required: true)]
    public string RaisedPrefix = default!;

    [DataField]
    public string LoweredPrefix = "teleriot";

    [AutoNetworkedField]
    public ushort? Raising;

    [AutoNetworkedField]
    public bool Raised;
}

[Serializable, NetSerializable]
public sealed partial class RuMCRaiseShieldEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum RuMCShieldVisuals : byte
{
    State,
    Icon,
}
