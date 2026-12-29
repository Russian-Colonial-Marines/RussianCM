using Content.Shared.Vehicle.Components;

namespace Content.Shared.Vehicle;

public sealed partial class GridVehicleMoverSystem
{
    // A deck lift changes position without changing grid, so OnMoverMove won't resync the mover.
    public void ResyncAfterDeckLift(Entity<GridVehicleMoverComponent> vehicle)
    {
        TrySyncMoverToCurrentGrid(vehicle, centerOnTile: false, force: true);
    }
}
