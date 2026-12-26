using System.Linq;
using System.Numerics;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Weapons.Ranged.IFF;
using Content.Shared.CMU14.Dropship.TacticalLand;
using Content.Shared.CMU14.Flag;
using Content.Shared.CMU14.ParaDrop;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server._RMC14.ParaDrop;

public sealed partial class ParaDropSystem
{
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private CMUFlagAuraSystem _flags = default!;
    [Dependency] private TurfSystem _deck = default!;
    [Dependency] private SharedPhysicsSystem _motion = default!;

    private const float ProtectionRadius = 60f;
    private readonly Dictionary<EntityUid, EntityCoordinates> _returns = new();

    // Snapshot once per jump. Scattered tiles only need distance checks.
    private List<Vector2> EnemyZones(EntityUid user, MapCoordinates point, float scatter)
    {
        var zones = new List<Vector2>();
        var sides = new HashSet<EntProtoId<IFFFactionComponent>>();
        _flags.GetFactions(user, sides);
        var faction = CompOrNull<MarineComponent>(user)?.Faction;
        var reach = ProtectionRadius + scatter;
        bool Nearby(MapCoordinates pos) => pos.MapId == point.MapId &&
            Vector2.DistanceSquared(pos.Position, point.Position) <= reach * reach;

        var pads = EntityQueryEnumerator<DropshipDestinationComponent>();
        while (pads.MoveNext(out var uid, out var pad))
        {
            if (HasComp<EphemeralDropshipDestinationComponent>(uid) ||
                _dropship.GetLandingZoneOwner((uid, pad)) is not { } owner ||
                string.IsNullOrWhiteSpace(owner) ||
                string.Equals(owner, faction, StringComparison.OrdinalIgnoreCase) ||
                sides.Any(side => string.Equals(side.Id, owner, StringComparison.OrdinalIgnoreCase)))
                continue;

            var pos = _transform.GetMapCoordinates(uid);
            if (Nearby(pos))
                zones.Add(pos.Position);
        }

        void CheckFlags<T>() where T : Component
        {
            var flags = EntityQueryEnumerator<T, TransformComponent>();
            while (flags.MoveNext(out var uid, out _, out var xform))
            {
                if (!xform.Anchored || xform.MapID != point.MapId)
                    continue;

                var pos = _transform.GetMapCoordinates(uid, xform);
                if (Nearby(pos) && _flags.IsHostilePlantedFlag(uid, user, sides))
                    zones.Add(pos.Position);
            }
        }

        CheckFlags<CMUFlagAuraComponent>();
        CheckFlags<CMUPlantedFlagComponent>();
        return zones;
    }

    private static bool Protected(List<Vector2> zones, Vector2 position)
    {
        foreach (var zone in zones)
        {
            if (Vector2.DistanceSquared(zone, position) <= ProtectionRadius * ProtectionRadius)
                return true;
        }

        return false;
    }

    protected override bool CanDropFromShip(EntityUid user, EntityUid ship, EntityCoordinates requested,
        EntityCoordinates landing)
    {
        if (!_inventory.TryGetSlotEntity(user, "back", out var item) || !HasComp<RuMCVDVParachuteComponent>(item))
            return true;

        var start = _transform.ToMapCoordinates(requested);
        var end = _transform.ToMapCoordinates(landing);
        var zones = EnemyZones(user, start, Vector2.Distance(start.Position, end.Position));
        if (!Protected(zones, start.Position) && !Protected(zones, end.Position))
            return true;

        DenyJump(user, ship);
        return false;
    }

    private void DenyJump(EntityUid user, EntityUid ship)
    {
        _feedback.PopupEntity(Loc.GetString("rumc-drop-protected"), user, user);
        // The parent change fires after crossing the last deck tile. Defer repositioning
        // until grid traversal finishes, and leave jumpers still on the ramp in place.
        if (!HasComp<FTLMapComponent>(Transform(user).ParentUid) || !TryComp<MapGridComponent>(ship, out var grid))
            return;

        var pos = _transform.GetMapCoordinates(user).Position;
        var best = float.MaxValue;
        void Consider(TileRef tile)
        {
            var distance = Vector2.DistanceSquared(pos, _maps.GridTileToWorldPos(ship, grid, tile.GridIndices));
            if (distance >= best || _deck.IsSpace(tile) || _deck.IsTileBlocked(tile, CollisionGroup.MobMask))
                return;

            best = distance;
            _returns[user] = _maps.GridTileToLocal(ship, grid, tile.GridIndices);
        }

        var nearby = _maps.GetTilesIntersecting(ship, grid, Box2.CenteredAround(pos, new Vector2(6)));
        while (nearby.MoveNext(out var tile))
            Consider(tile);

        if (best == float.MaxValue)
        {
            foreach (var fallback in _maps.GetAllTiles(ship, grid))
                Consider(fallback);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_returns.Count == 0)
            return;

        foreach (var (user, deck) in _returns)
        {
            if (TerminatingOrDeleted(user) || TerminatingOrDeleted(deck.EntityId) ||
                !HasComp<FTLMapComponent>(Transform(user).ParentUid) || Busy(user))
                continue;

            if (TryComp<PhysicsComponent>(user, out var body))
                _motion.SetLinearVelocity(user, Vector2.Zero, body: body);
            _transform.SetCoordinates(user, deck);
        }

        _returns.Clear();
    }
}
