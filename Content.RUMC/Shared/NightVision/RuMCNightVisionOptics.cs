using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.NightVision;

[Serializable, NetSerializable]
public enum RuMCNightVisionOptics : byte
{
    Standard,
    Circular,
}

public sealed partial class NightVisionComponent
{
    [DataField, AutoNetworkedField]
    public RuMCNightVisionOptics Optics;
}

public sealed partial class NightVisionItemComponent
{
    [DataField, AutoNetworkedField]
    public RuMCNightVisionOptics Optics;

    [AutoNetworkedField]
    public RuMCNightVisionOptics PreviousOptics;
}
