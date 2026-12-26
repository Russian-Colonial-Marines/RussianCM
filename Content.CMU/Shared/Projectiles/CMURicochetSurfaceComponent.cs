using Robust.Shared.GameStates;

namespace Content.Shared.Projectiles;

/// <summary>Opt-in for walls and other entities with a solid collision shape.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMURicochetSurfaceComponent : Component;
