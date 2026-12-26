using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Armor;

/// <summary>Head protection provided by a lowered ballistic face shield.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class RuMCVisorArmorComponent : Component
{
    [DataField, AutoNetworkedField]
    public int Bullet;

    [DataField, AutoNetworkedField]
    public int Melee;

    /// <summary>A detachable shield protects through its helmet, never as loose cargo.</summary>
    [DataField, AutoNetworkedField]
    public bool Accessory;
}
