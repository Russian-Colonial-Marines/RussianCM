using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.NightVision;

[Serializable, NetSerializable]
public enum CMUNightVisionOptics : byte
{
    Standard,
    Circular,
    LifeOutline,
}

public sealed partial class NightVisionComponent
{
    [DataField, AutoNetworkedField]
    public CMUNightVisionOptics Optics;
}

public sealed partial class NightVisionItemComponent
{
    [DataField, AutoNetworkedField]
    public CMUNightVisionOptics Optics;

    [AutoNetworkedField]
    public CMUNightVisionOptics PreviousOptics;
}
