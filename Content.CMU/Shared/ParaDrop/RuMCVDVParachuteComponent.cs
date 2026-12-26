using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.ParaDrop;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RuMCVDVParachuteComponent : Component
{
    [DataField]
    public int Scatter = 10;

    [AutoNetworkedField]
    public Vector2i? Target;

    public const int Limit = 100000;
}

[Serializable, NetSerializable]
public enum RuMCVDVParachuteUi : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class RuMCVDVParachuteMessage(Vector2i target) : BoundUserInterfaceMessage
{
    public readonly Vector2i Target = target;
}
