using Content.Shared.CMU14.util;

namespace Content.Server.CMU14.Lobby;

/// <summary>Personal unit assignment for characters deployed by the operation roster.</summary>
[RegisterComponent]
public sealed partial class CMUOperationUnitComponent : Component
{
    public PlatoonPrototype Platoon = default!;
}
