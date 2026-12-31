using Content.Shared.Vehicle.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Physics.Events;

namespace Content.Shared.CMU14.Vehicle;

[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVehicleBarrierComponent : Component;

/// <summary>Keep vehicles out of a passage without blocking pedestrians or items.</summary>
public sealed class CMUVehicleBarrierSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUVehicleBarrierComponent, PreventCollideEvent>(OnPreventCollide);
    }

    private void OnPreventCollide(Entity<CMUVehicleBarrierComponent> ent, ref PreventCollideEvent args)
    {
        if (!HasComp<VehicleComponent>(args.OtherEntity))
            args.Cancelled = true;
    }
}
