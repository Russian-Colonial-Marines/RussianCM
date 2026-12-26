using Content.Shared._RMC14.Dropship;

namespace Content.Server._RMC14.Dropship;

public sealed partial class DropshipSystem
{
    internal string? GetLandingZoneOwner(Entity<DropshipDestinationComponent> destination)
    {
        if (destination.Comp.Home || destination.Comp.Destinationtype != DropshipDestinationComponent.DestinationType.Dropship)
            return null;

        return !string.IsNullOrWhiteSpace(destination.Comp.FactionController)
            ? destination.Comp.FactionController
            : CompOrNull<PrimaryLandingZoneComponent>(destination)?.Faction;
    }

    internal void RefreshNavigationComputer(Entity<DropshipNavigationComputerComponent> computer) => RefreshUI(computer);

    private void OnForceOnForceDestinationMapInit(Entity<DropshipDestinationComponent> destination, ref MapInitEvent args)
    {
        if (_gameTicker.CurrentPreset?.ID.Equals("ForceOnForce", StringComparison.OrdinalIgnoreCase) == true &&
            destination.Comp.ForceOnForceFaction is { } faction)
            SetFactionController(destination, faction);
    }
}
