using System.Numerics;
using Content.Shared._RMC14.CrashLand;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.ParaDrop;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.ParaDrop;
using Content.Shared.Popups;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;

namespace Content.Server._RMC14.ParaDrop;

public sealed partial class ParaDropSystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private RMCPlanetSystem _planet = default!;
    [Dependency] private SharedCrashLandSystem _landing = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private IRobustRandom _rng = default!;
    [Dependency] private SharedPopupSystem _feedback = default!;

    private const RuMCVDVParachuteUi Key = RuMCVDVParachuteUi.Key;

    private void InitializeVDV()
    {
        SubscribeLocalEvent<RuMCVDVParachuteComponent, GetVerbsEvent<Verb>>(OnVDVVerbs);
        SubscribeLocalEvent<RuMCVDVParachuteComponent, GotUnequippedEvent>(OnVDVRemoved);
        Subs.BuiEvents<RuMCVDVParachuteComponent>(Key, subs =>
            subs.Event<RuMCVDVParachuteMessage>(OnVDVMessage));
    }

    private bool Worn(EntityUid wearer, EntityUid pack) =>
        _inventory.TryGetSlotEntity(wearer, "back", out var back) && back == pack;

    private void OnVDVVerbs(Entity<RuMCVDVParachuteComponent> pack, ref GetVerbsEvent<Verb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !Worn(user, pack))
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("rumc-vdv-drop-title"),
            Act = () =>
            {
                if (Worn(user, pack))
                    _ui.TryOpenUi(pack.Owner, Key, user);
            },
        });
    }

    private void OnVDVRemoved(Entity<RuMCVDVParachuteComponent> pack, ref GotUnequippedEvent args)
    {
        _ui.CloseUi(pack.Owner, Key, args.EquipTarget);
    }

    private void OnVDVMessage(Entity<RuMCVDVParachuteComponent> pack, ref RuMCVDVParachuteMessage args)
    {
        var user = args.Actor;
        if (!Worn(user, pack) || !Blocker.CanInteract(user, pack) || Busy(user))
            return;

        const int limit = RuMCVDVParachuteComponent.Limit;
        if (args.Target.X is < -limit or > limit || args.Target.Y is < -limit or > limit)
            return;

        pack.Comp.Target = args.Target;
        Dirty(pack);
        _feedback.PopupEntity(Loc.GetString("rumc-vdv-drop-saved", ("x", args.Target.X), ("y", args.Target.Y)), user, user);
    }

    private bool InFlyBy(EntityUid ship) =>
        HasComp<DropshipInFlyByComponent>(ship) &&
        TryComp<FTLComponent>(ship, out var ftl) && ftl.State == FTLState.Travelling;

    private bool Busy(EntityUid user) =>
        HasComp<ParaDroppingComponent>(user) || HasComp<SkyFallingComponent>(user) || HasComp<CrashLandingComponent>(user);

    protected override bool TryGuidedDrop(EntityUid user, EntityUid ship)
    {
        // On physical exit the jumper has already left the grid. Fall back to the
        // regular parachute if the saved solution is absent or no longer viable.
        return InFlyBy(ship) && _inventory.TryGetSlotEntity(user, "back", out var item) &&
            TryComp<RuMCVDVParachuteComponent>(item, out var pack) && pack.Target is { } target &&
            Launch(user, ship, target, pack.Scatter);
    }

    private bool Launch(EntityUid user, EntityUid ship, Vector2i target, int scatter)
    {
        if (Busy(user) || !HasComp<ParaDroppableComponent>(user) ||
            !_planet.TryPlanetToCoordinates(target, out var point))
            return false;

        // Sample without replacement. Only check roofs and collisions until the first safe tile.
        var radius = Math.Clamp(scatter, 0, 32);
        var zones = EnemyZones(user, point, radius + 1);
        if (Protected(zones, point.Position))
        {
            DenyJump(user, ship);
            return true; // Exit handled. Never fall through to a flare or a random drop.
        }

        var excluded = false;
        var bounds = Box2.CenteredAround(point.Position, new Vector2(2 * radius + 2));
        // A river or a hole can split the terrain into several grids. Always measure in map space.
        var grids = new List<Entity<MapGridComponent>>();
        _maps.FindGridsIntersecting(point.MapId, bounds, ref grids, approx: true, includeMap: true);
        var candidates = new List<(Entity<MapGridComponent> Grid, TileRef Tile)>();
        foreach (var grid in grids)
        {
            if (HasComp<DropshipComponent>(grid))
                continue;
            var tiles = _maps.GetTilesIntersecting(grid, grid.Comp, bounds);
            while (tiles.MoveNext(out var tile))
            {
                var center = _maps.GridTileToWorldPos(grid, grid.Comp, tile.GridIndices);
                if (radius == 0 ? tile.GridIndices == _maps.CoordinatesToTile(grid, grid.Comp, point) :
                    Vector2.DistanceSquared(center, point.Position) <= radius * radius)
                {
                    if (Protected(zones, center))
                        excluded = true;
                    else
                        candidates.Add((grid, tile));
                }
            }
        }

        while (candidates.Count > 0)
        {
            var index = _rng.Next(candidates.Count);
            var (grid, tile) = candidates[index];
            candidates[index] = candidates[^1];
            candidates.RemoveAt(candidates.Count - 1);
            if (!_landing.IsLandableTile(grid, tile))
                continue;

            return TryDrop(user, _maps.GridTileToLocal(grid, grid.Comp, tile.GridIndices), scatter: false);
        }

        if (!excluded)
            return false;

        DenyJump(user, ship);
        return true;
    }
}
