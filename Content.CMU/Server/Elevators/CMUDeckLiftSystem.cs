using System.Numerics;
using Content.Shared._RMC14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared.CMU14.Elevators;
using Content.Shared.Ghost.Components;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Content.Shared.Vehicle;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Elevators;

/// <summary>Moves a platform between two offset ship sections on the same grid.</summary>
public sealed class CMUDeckLiftSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedRequisitionsSystem _requisitions = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private GridVehicleMoverSystem _vehicles = default!;

    private readonly HashSet<EntityUid> _nearby = new();
    private readonly HashSet<EntityUid> _load = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUDeckLiftComponent, ActivateInWorldEvent>(OnSend);
        SubscribeLocalEvent<CMUDeckLiftCallComponent, ActivateInWorldEvent>(OnCall);
    }

    private void OnSend(Entity<CMUDeckLiftComponent> lift, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || !_interaction.InRangeUnobstructed(args.User, lift.Owner))
            return;

        args.Handled = true;
        Request(lift, args.User, null);
    }

    private void OnCall(Entity<CMUDeckLiftCallComponent> button, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || !_interaction.InRangeUnobstructed(args.User, button.Owner))
            return;

        args.Handled = true;
        var grid = Transform(button).GridUid;
        var query = EntityQueryEnumerator<CMUDeckLiftComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var lift, out var xform))
        {
            if (xform.GridUid != grid || button.Comp.Landing != lift.Lower && button.Comp.Landing != lift.Upper)
                continue;

            Request((uid, lift), args.User, button.Comp.Landing);
            return;
        }

        Popup(args.User, "cmu-elevator-call-no-elevator");
    }

    private void Request(Entity<CMUDeckLiftComponent> lift, EntityUid user, string? requested)
    {
        if (lift.Comp.ArriveAt != null)
        {
            Popup(user, "cmu-elevator-moving");
            return;
        }

        if (!TryRoute(lift, out var route))
        {
            Popup(user, "cmu-elevator-call-no-elevator");
            return;
        }

        if (requested == route.From.Id)
        {
            Popup(user, "cmu-elevator-call-already-here");
            return;
        }

        if (!CanTravel(lift, route, out var failure))
        {
            Popup(user, failure);
            return;
        }

        lift.Comp.Caller = user;
        lift.Comp.ArriveAt = _timing.CurTime + lift.Comp.TravelTime;
        SetGates(route, null);
        _audio.PlayPvs("/Audio/_RMC14/Machines/asrs_raising.ogg", route.From.Marker);
        _audio.PlayPvs("/Audio/_RMC14/Machines/asrs_raising.ogg", route.To.Marker);
        Popup(user, "cmu-elevator-call-coming");
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<CMUDeckLiftComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.ArriveAt is not { } time || time > _timing.CurTime)
                continue;

            var user = comp.Caller;
            comp.ArriveAt = null;
            comp.Caller = null;
            Entity<CMUDeckLiftComponent> lift = (uid, comp);
            if (!TryRoute(lift, out var route))
                continue;

            // The load may have changed, or someone may have climbed into the other bay.
            if (!CanTravel(lift, route, out var failure))
            {
                SetGates(route, route.From.Id);
                Popup(user, failure);
                continue;
            }

            MovePlatform(lift, route);
            SetGates(route, route.To.Id);
            Popup(user, "cmu-elevator-call-arrived");
        }
    }

    private bool TryRoute(Entity<CMUDeckLiftComponent> lift, out Route route)
    {
        route = default;
        var control = Transform(lift);
        var size = lift.Comp.Size;
        if (control.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp) ||
            size.X <= 0 || size.Y <= 0 || size.X > 32 || size.Y > 32)
            return false;

        Landing? source = null;
        Landing? target = null;
        var query = EntityQueryEnumerator<CMUDeckLiftLandingComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var marker, out var xform))
        {
            if (xform.GridUid != grid || marker.Id != lift.Comp.Lower && marker.Id != lift.Comp.Upper)
                continue;

            var origin = _map.TileIndicesFor(grid, gridComp, xform.Coordinates);
            var landing = new Landing(uid, marker.Id, origin, new Box2(origin, origin + size));
            if (landing.Bounds.Contains(control.LocalPosition))
                source = landing;
            else
                target = landing;
        }

        if (source is not { } from || target is not { } to || from.Id == to.Id || from.Bounds.Intersects(to.Bounds))
            return false;

        route = new Route((grid, gridComp), from, to);
        return true;
    }

    private bool CanTravel(Entity<CMUDeckLiftComponent> lift, Route route, out string failure)
    {
        failure = "cmu-elevator-destination-blocked";
        for (var x = 0; x < lift.Comp.Size.X; x++)
        for (var y = 0; y < lift.Comp.Size.Y; y++)
        {
            var offset = new Vector2i(x, y);
            if (_map.GetTileRef(route.Grid, route.From.Origin + offset).Tile.IsEmpty ||
                _map.GetTileRef(route.Grid, route.To.Origin + offset).Tile.IsEmpty)
                return false;
        }

        _load.Clear();
        if (!CheckLanding(route.Grid.Owner, route.To.Bounds, false))
            return false;

        failure = "cmu-deck-lift-check-load";
        if (!CheckLanding(route.Grid.Owner, route.From.Bounds, true))
            return false;

        // A joint crossing the gates would drag a load across the ship after arrival.
        foreach (var uid in _load)
        {
            if (TryComp<PullableComponent>(uid, out var pulled) && pulled.Puller is { } puller && !_load.Contains(puller) ||
                TryComp<PullerComponent>(uid, out var pulling) && pulling.Pulling is { } cargo && !_load.Contains(cargo))
                return false;
        }

        return true;
    }

    private bool CheckLanding(EntityUid grid, Box2 bounds, bool boarding)
    {
        _nearby.Clear();
        _lookup.GetLocalEntitiesIntersecting(grid, bounds.Enlarged(-0.05f), _nearby, LookupFlags.Uncontained);
        foreach (var uid in _nearby)
        {
            if (TerminatingOrDeleted(uid) || HasComp<CMUDeckLiftComponent>(uid))
                continue;

            // Move roots once. Inventory, seated occupants and attached objects follow their parent.
            var xform = Transform(uid);
            if (xform.ParentUid != grid)
                continue;

            // Observers ride from inside the car, but never obstruct an arriving lift.
            if (HasComp<GhostComponent>(uid))
            {
                if (boarding && !xform.Anchored && bounds.Contains(xform.LocalPosition))
                    _load.Add(uid);
                continue;
            }

            var vehicle = HasComp<VehicleComponent>(uid);
            var solid = TryComp<PhysicsComponent>(uid, out var body) && body.CanCollide && body.Hard;
            if (!vehicle && !solid && !HasComp<MobStateComponent>(uid) && !HasComp<ItemComponent>(uid))
                continue;

            if (!boarding || xform.Anchored || body?.BodyType == BodyType.Static)
            {
                if (solid || vehicle || HasComp<MobStateComponent>(uid))
                {
                    Log.Debug($"Deck lift blocked by {ToPrettyString(uid)} at {xform.LocalPosition} in {bounds}");
                    return false;
                }

                continue;
            }

            if (vehicle && !bounds.Contains(_lookup.GetAABBNoContainer(uid, xform.LocalPosition, xform.LocalRotation)))
                return false;

            if (bounds.Contains(xform.LocalPosition))
                _load.Add(uid);
        }

        return true;
    }

    private void MovePlatform(Entity<CMUDeckLiftComponent> lift, Route route)
    {
        // Exchange the deck plating with the car. Both sides stay floored on the shared grid.
        for (var x = 0; x < lift.Comp.Size.X; x++)
        for (var y = 0; y < lift.Comp.Size.Y; y++)
        {
            var offset = new Vector2i(x, y);
            var from = route.From.Origin + offset;
            var to = route.To.Origin + offset;
            var tile = _map.GetTileRef(route.Grid, from).Tile;
            _map.SetTile(route.Grid, from, _map.GetTileRef(route.Grid, to).Tile);
            _map.SetTile(route.Grid, to, tile);
        }

        Vector2 delta = route.To.Origin - route.From.Origin;
        foreach (var uid in _load)
        {
            if (TerminatingOrDeleted(uid))
                continue;

            _transform.SetLocalPosition(uid, Transform(uid).LocalPosition + delta);
            if (TryComp<GridVehicleMoverComponent>(uid, out var mover))
                _vehicles.ResyncAfterDeckLift((uid, mover));
        }

        var panel = Transform(lift);
        _transform.Unanchor(lift, panel);
        _transform.SetLocalPosition(lift, panel.LocalPosition + delta, panel);
        _transform.AnchorEntity((lift.Owner, panel));
    }

    private void SetGates(Route route, string? open)
    {
        var rails = EntityQueryEnumerator<CMUElevatorRailComponent, RequisitionsRailingComponent, TransformComponent>();
        while (rails.MoveNext(out var uid, out var rail, out var railing, out var xform))
        {
            if (xform.GridUid != route.Grid.Owner ||
                rail.ElevatorId != route.From.Id && rail.ElevatorId != route.To.Id)
                continue;

            var mode = rail.ElevatorId == open ? RequisitionsRailingMode.Lowering : RequisitionsRailingMode.Raising;
            _requisitions.SetRailingMode((uid, railing), mode);
        }
    }

    private void Popup(EntityUid? user, string message)
    {
        if (user is { } uid && !TerminatingOrDeleted(uid))
            _popup.PopupEntity(Loc.GetString(message), uid, uid);
    }

    private readonly record struct Landing(EntityUid Marker, string Id, Vector2i Origin, Box2 Bounds);
    private readonly record struct Route(Entity<MapGridComponent> Grid, Landing From, Landing To);
}
