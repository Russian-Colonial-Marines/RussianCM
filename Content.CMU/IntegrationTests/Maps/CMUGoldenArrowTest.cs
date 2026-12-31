using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Elevators;
using Content.Server.CMU14.Lobby;
using Content.Server.Spawners.Components;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.VendorMarker;
using Content.Server.GameTicking;
using Content.Server.Station.Systems;
using Content.Shared.Access.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Storage.Components;
using Content.Shared._RMC14.Power;
using Content.Shared.Preferences;
using Content.Shared._RMC14.Marines.Skills;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Overwatch;
using Content.Shared._RMC14.SupplyDrop;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Doors;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Ladder;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Elevators;
using Content.Shared.CMU14.Placement;
using Content.Shared.CMU14.util;
using Content.Shared.CMU14.Vehicle;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Vehicle.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Maps;

[TestFixture]
public sealed class CMUGoldenArrowTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: CMUGoldenArrowTestOperation
          components:
          - type: RMCPlanetMapPrototype
            mapId: CMUGoldenArrow
            govforinship: true
            govfordropships: 2
            opfordropships: 0
            govforfighters: 0
            opforfighters: 0
        """;

    [Test]
    public async Task BothHangarsAcceptUsmcTransports()
    {
        await Server.WaitAssertion(() =>
        {
            var ticker = Server.System<GameTicker>();
            var platoons = Server.System<PlatoonSpawnRuleSystem>();
            platoons.SelectedGovforPlatoon = SProtoMan.Index<PlatoonPrototype>("USCM");
            platoons.OpforOff = true;
            var round = Server.System<AuRoundSystem>();
            Assert.That(round.SetPlanet("CMUGoldenArrowTestOperation"), Is.True);
            round.SetOperationShips("CMUGoldenArrow", "");

            var prototype = SProtoMan.Index<GameMapPrototype>("CMUGoldenArrow");
            var grids = ticker.LoadGameMap(prototype, out _, DeserializationOptions.Default with { InitializeMaps = true });
            foreach (var grid in grids)
                SEntMan.EnsureComponent<ShipFactionComponent>(grid).Faction = "govfor";

            var unit = SProtoMan.Index<PlatoonPrototype>("USCM");
            Assert.That(unit.PossibleShips, Does.Contain("CMUGoldenArrow"));
            bool OnShip(EntityUid uid) => SComp<TransformComponent>(uid).GridUid is { } grid && grids.Contains(grid);
            var deployment = Server.System<CMUOperationDeploymentSystem>();
            var starts = SEntMan.QueryEntities<SpawnPointComponent>()
                .Where(e => OnShip(e.Owner) && e.Comp.SpawnType != SpawnPointType.Observer).ToArray();
            Assert.That(starts.Count(e => e.Comp.Job != null), Is.EqualTo(16));
            Assert.That(starts.Count(e => e.Comp.Job == null), Is.EqualTo(16));
            var vendors = SEntMan.QueryEntities<VendorMarkerComponent>()
                .Where(e => OnShip(e.Owner) && e.Comp.Ship && e.Comp.Class != PlatoonMarkerClass.DropshipDestination)
                .ToArray();
            Assert.That(vendors, Has.Length.EqualTo(20));
            Assert.That(ticker.StartGameRule(new EntProtoId("PlatoonSpawn")), Is.True);
            var spawned = SEntMan.QueryEntities<TransformComponent>()
                .Where(e => OnShip(e.Owner))
                .ToLookup(e => e.Comp.Coordinates, e => SComp<MetaDataComponent>(e.Owner).EntityPrototype?.ID);
            foreach (var start in starts)
            {
                var point = SComp<TransformComponent>(start.Owner).Coordinates;
                Assert.That(deployment.Valid(point), Is.True, $"Blocked spawn {start.Comp} at {point}");
            }
            foreach (var marker in vendors)
            {
                var point = SComp<TransformComponent>(marker.Owner).Coordinates;
                Assert.That(platoons.TryResolvePlatoonVendor(unit, marker.Comp.Class, out var id), Is.True, marker.Comp.Class.ToString());
                Assert.That(spawned[point], Does.Contain(id.ToString()), marker.Comp.Class.ToString());
                Assert.That(new[] { Vector2.UnitX, -Vector2.UnitX, Vector2.UnitY, -Vector2.UnitY }
                    .Any(offset => deployment.Valid(point.Offset(offset))), Is.True, $"Blocked vendor {id} at {point}");
            }
            var assigned = SEntMan.QueryEntities<DropshipComponent>()
                .Select(e => e.Comp.Destination)
                .OfType<EntityUid>()
                .Where(uid => SEntMan.GetComponent<TransformComponent>(uid).GridUid is { } grid && grids.Contains(grid))
                .Distinct()
                .ToArray();
            Assert.That(assigned, Has.Length.EqualTo(2));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CrewSpawnWithAccessAndCanUseOverwatch(bool opfor)
    {
        var side = opfor ? "OPFOR" : "GOVFOR";
        var faction = side.ToLowerInvariant();
        EntityUid ship = default;
        await Server.WaitAssertion(() =>
        {
            var platoons = Server.System<PlatoonSpawnRuleSystem>();
            platoons.SelectedGovforPlatoon = SProtoMan.Index<PlatoonPrototype>("USCM");
            platoons.SelectedOpforPlatoon = SProtoMan.Index<PlatoonPrototype>("UPP");
            platoons.GovforOff = opfor;
            platoons.OpforOff = !opfor;
            var round = Server.System<AuRoundSystem>();
            Assert.That(round.SetPlanet("CMUGoldenArrowTestOperation"), Is.True);
            round.SetOperationShips(opfor ? "-" : "CMUGoldenArrow", opfor ? "CMUGoldenArrow" : "-");
            var ticker = Server.System<GameTicker>();
            var prototype = SProtoMan.Index<GameMapPrototype>("CMUGoldenArrow");
            ship = ticker.LoadGameMap(prototype, out _, DeserializationOptions.Default with { InitializeMaps = true }).Single();
            SEntMan.EnsureComponent<ShipFactionComponent>(ship).Faction = faction;
            Assert.That(ticker.StartGameRule(new EntProtoId("PlatoonSpawn")), Is.True);
        });

        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            bool OnShip(EntityUid uid) => SComp<TransformComponent>(uid).GridUid == ship;
            var starts = SEntMan.QueryEntities<SpawnPointComponent>().Where(e => OnShip(e.Owner) && e.Comp.Job != null).ToArray();
            var crew = new Dictionary<string, EntityUid>();
            foreach (var role in new[] { "PlatCo", "PlatOp", "SquadSergeant", "SectionSergeant", "SquadRifleman",
                         "PlatoonCorpsman", "SquadAutomaticRifleman" })
            {
                var job = "AU14Job" + side + role;
                var mob = Server.System<StationSpawningSystem>().SpawnPlayerCharacterOnStation(null, job, new HumanoidCharacterProfile());
                Assert.That(mob, Is.Not.Null, job);
                var position = SComp<TransformComponent>(mob!.Value).Coordinates;
                Assert.That(starts.Any(e => e.Comp.Job?.ToString() == job &&
                    SComp<TransformComponent>(e.Owner).Coordinates == position), Is.True, $"{job} at {position}");
                crew.Add(role, mob.Value);
            }

            var co = crew["PlatCo"];
            var ops = crew["PlatOp"];
            var medic = crew["PlatoonCorpsman"];
            var leader = crew["SquadSergeant"];
            var rifleman = crew["SquadRifleman"];
            var synthetic = Server.System<StationSpawningSystem>().SpawnPlayerCharacterOnStation(null,
                "AU14Job" + side + "AuxSupportSynth", new HumanoidCharacterProfile());
            Assert.That(synthetic, Is.Not.Null);
            Assert.That(OnShip(synthetic!.Value), Is.True);
            var doors = Server.System<SharedDoorSystem>();
            var readers = Server.System<AccessReaderSystem>();
            var restricted = SEntMan.QueryEntities<AccessReaderComponent>().Where(e => OnShip(e.Owner) &&
                SComp<MetaDataComponent>(e.Owner).EntityPrototype?.ID.StartsWith("CMUGoldenArrow") == true).ToArray();
            Assert.That(restricted, Has.Length.EqualTo(12));
            foreach (var (uid, _) in restricted)
            {
                var name = SComp<MetaDataComponent>(uid).EntityPrototype!.ID;
                var medical = name.Contains("Medical");
                var secure = name.Contains("Core");
                var synth = name.Contains("Synth");
                var glass = name.Contains("Glass");
                bool Allowed(EntityUid player) => SEntMan.HasComponent<RMCDoorButtonComponent>(uid)
                    ? readers.IsAllowed(player, uid)
                    : doors.CanOpen(uid, user: player);
                Assert.That(Allowed(co), Is.EqualTo(!synth), name);
                Assert.That(Allowed(ops), Is.EqualTo(!secure && !synth), name);
                Assert.That(Allowed(synthetic.Value), Is.EqualTo(!secure), name);
                Assert.That(Allowed(leader), Is.EqualTo(!secure && !synth && !glass), name);
                Assert.That(Allowed(medic), Is.EqualTo(medical), name);
                Assert.That(Allowed(rifleman), Is.False, name);
            }

            var buttons = SEntMan.QueryEntities<RMCDoorButtonComponent>().Where(e => OnShip(e.Owner)).ToArray();
            foreach (var (uid, button) in buttons)
                Assert.That(Server.System<SharedRMCPowerSystem>().IsPowered(uid), Is.True, button.Id);

            var privacy = buttons.Single(e => e.Comp.Id == "CMUGoldenArrow_platco-privacy");
            var nextToButton = SComp<TransformComponent>(privacy.Owner).Coordinates.Offset(-Vector2.UnitY);
            var interaction = Server.System<SharedInteractionSystem>();
            var transform = Server.System<SharedTransformSystem>();
            transform.SetCoordinates(rifleman, nextToButton);
            interaction.InteractionActivate(rifleman, privacy.Owner);
            Assert.That(privacy.Comp.Used, Is.False);
            transform.SetCoordinates(leader, nextToButton);
            interaction.InteractionActivate(leader, privacy.Owner);
            Assert.That(privacy.Comp.Used, Is.True);

            var console = SEntMan.QueryEntities<OverwatchConsoleComponent>().Single(e => OnShip(e.Owner));
            Assert.That(console.Comp.Group, Is.EqualTo(side));
            Assert.That(SComp<TacticalMapComputerComponent>(console.Owner).Faction, Is.EqualTo(faction));
            var skills = Server.System<SkillsSystem>();
            Assert.That(skills.HasSkill(co, "RMCSkillOverwatch", 1), Is.True);
            Assert.That(skills.HasSkill(ops, "RMCSkillOverwatch", 1), Is.True);
            var ui = Server.System<SharedUserInterfaceSystem>();
            var atConsole = SComp<TransformComponent>(console.Owner).Coordinates.Offset(-Vector2.UnitY);
            transform.SetCoordinates(rifleman, atConsole);
            interaction.InteractionActivate(rifleman, console.Owner);
            Assert.That(ui.IsUiOpen(console.Owner, OverwatchConsoleUI.Key, rifleman), Is.False);
            transform.SetCoordinates(co, atConsole);
            interaction.InteractionActivate(co, console.Owner);
            Assert.That(ui.IsUiOpen(console.Owner, OverwatchConsoleUI.Key, co), Is.True);

            var supply = Server.System<SharedSupplyDropSystem>();
            var computer = SComp<SupplyDropComputerComponent>(console.Owner);
            var pad = SEntMan.QueryEntities<SupplyDropPadComponent>().First(e => OnShip(e.Owner));
            var crate = SEntMan.SpawnEntity("RMCCrateGreen", SComp<TransformComponent>(pad.Owner).Coordinates);
            foreach (var suffix in new[] { "", "Bravo", "Charlie", "Intel" })
            {
                var team = (opfor ? "SquadOpfor" : "SquadGovfor") + suffix;
                Assert.That(Server.System<SquadSystem>().TryEnsureSquad(team, out var squad), Is.True);
                var net = SEntMan.GetNetEntity(squad.Owner);
                ui.RaiseUiMessage(console.Owner, OverwatchConsoleUI.Key, new OverwatchConsoleSelectSquadBuiMsg(net) { Actor = co });
                Assert.That(console.Comp.Squad, Is.EqualTo(net), team);
                Assert.That(supply.TryFindCrate((console.Owner, computer), out var found), Is.True, team);
                Assert.That(found.Owner, Is.EqualTo(crate));
            }
        });
    }


    [Test]
    public async Task DeckLiftsCarryTheirLoadsAndReturnOnCall()
    {
        EntityUid ship = default, rider = default;
        var observers = new List<(EntityUid Uid, Vector2 Lower, Vector2 Upper)>();
        var trips = new List<(EntityUid Panel, EntityUid Load, EntityUid Operator, EntityUid Call,
            Vector2 Start, Vector2 Delta, Vector2 PanelStart)>();
        await Server.WaitAssertion(() =>
        {
            var path = SProtoMan.Index<GameMapPrototype>("CMUGoldenArrow").MapPath;
            Assert.That(Server.System<MapLoaderSystem>().TryLoadMap(path, out var map, out _,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);
            ship = map!.Value.Owner;
            bool OnShip(EntityUid uid) => SComp<TransformComponent>(uid).GridUid == ship;
            var landings = SEntMan.QueryEntities<CMUDeckLiftLandingComponent>()
                .Where(e => OnShip(e.Owner))
                .ToDictionary(e => e.Comp.Id, e => SComp<TransformComponent>(e.Owner).LocalPosition);
            var calls = SEntMan.QueryEntities<CMUDeckLiftCallComponent>()
                .Where(e => OnShip(e.Owner)).ToDictionary(e => e.Comp.Landing, e => e.Owner);
            Assert.That(landings.Keys, Is.EquivalentTo(calls.Keys));
            Assert.That(landings, Has.Count.EqualTo(6));

            foreach (var (panel, lift) in SEntMan.QueryEntities<CMUDeckLiftComponent>().Where(e => OnShip(e.Owner)).ToArray())
            {
                var lower = landings[lift.Lower];
                var upper = landings[lift.Upper];
                var start = lower + new Vector2(3, 2);
                var panelStart = SComp<TransformComponent>(panel).LocalPosition;
                var user = SEntMan.SpawnEntity("CMMobHuman", new EntityCoordinates(ship, panelStart - Vector2.UnitX));
                var cargo = lift.Lower.Contains("cargo");
                var jeep = lift.Lower.Contains("one");
                var watch = start + new Vector2(0.25f, 1.25f);
                var destination = watch + upper - lower;
                observers.Add((SEntMan.SpawnEntity("MobObserver", new EntityCoordinates(ship, watch)), watch, destination));
                observers.Add((SEntMan.SpawnEntity("RMCAdminObserver", new EntityCoordinates(ship, destination)), watch, destination));
                var load = SEntMan.SpawnEntity(cargo ? "RMCCrateGreen" : jeep ? "CMUVehicleJeepGunner" : "VehicleAPC",
                    new EntityCoordinates(ship, start));
                if (jeep)
                {
                    var seat = SComp<CMUVehicleSeatsComponent>(load).SeatEntities[1];
                    rider = SEntMan.SpawnEntity("CMMobHuman", SComp<TransformComponent>(seat).Coordinates);
                    Server.System<CMUVehicleSeatSystem>().ClickSeat(seat, rider);
                }

                Assert.That(lift.TravelTime, Is.EqualTo(TimeSpan.FromSeconds(6)));
                lift.TravelTime = TimeSpan.FromSeconds(0.2);
                trips.Add((panel, load, user, calls[lift.Lower], start, upper - lower, panelStart));
            }

            Assert.That(trips, Has.Count.EqualTo(3));
            var barriers = SEntMan.QueryEntities<CMUVehicleBarrierComponent>().Where(e => OnShip(e.Owner)).ToArray();
            Assert.That(barriers, Has.Length.EqualTo(7));
            var barrier = barriers[0].Owner;
            var vehicle = trips.Single(t => SComp<CMUDeckLiftComponent>(t.Panel).Lower.Contains("two"));
            Assert.That(Server.System<SharedPhysicsSystem>().IsHardCollidable(
                SComp<FixturesComponent>(barrier), SComp<FixturesComponent>(vehicle.Load)), Is.True);
            Assert.That(CanPass(vehicle.Operator), Is.True);
            Assert.That(CanPass(vehicle.Load), Is.False);

            bool CanPass(EntityUid other)
            {
                var contact = new PreventCollideEvent(barrier, other,
                    SComp<PhysicsComponent>(barrier), SComp<PhysicsComponent>(other),
                    SComp<FixturesComponent>(barrier).Fixtures.Values.First(f => f.Hard),
                    SComp<FixturesComponent>(other).Fixtures.Values.First(f => f.Hard));
                SEntMan.EventBus.RaiseLocalEvent(barrier, ref contact);
                return contact.Cancelled;
            }
        });

        await RunSeconds(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<BuckleComponent>(rider).Buckled, Is.True);
            var interaction = Server.System<SharedInteractionSystem>();
            foreach (var trip in trips)
            {
                var lift = SComp<CMUDeckLiftComponent>(trip.Panel);
                Assert.That(interaction.InteractionActivate(trip.Operator, trip.Panel), Is.True, lift.Lower);
                Assert.That(lift.ArriveAt, Is.Not.Null, lift.Lower);
                AssertGates(lift, null);
                var arrival = lift.ArriveAt;
                interaction.InteractionActivate(trip.Operator, trip.Panel);
                Assert.That(lift.ArriveAt, Is.EqualTo(arrival));
            }
        });

        await Server.WaitRunTicks(20);
        await Server.WaitAssertion(() =>
        {
            foreach (var observer in observers)
                AssertPosition(observer.Uid, observer.Upper);
            foreach (var trip in trips)
            {
                var lift = SComp<CMUDeckLiftComponent>(trip.Panel);
                Assert.That(lift.ArriveAt, Is.Null);
                AssertGates(lift, lift.Upper);
                AssertPosition(trip.Load, trip.Start + trip.Delta);
                AssertPosition(trip.Operator, trip.PanelStart - Vector2.UnitX + trip.Delta);
                AssertPosition(trip.Panel, trip.PanelStart + trip.Delta);
                Assert.That(SComp<TransformComponent>(trip.Panel).Anchored, Is.True);
                var button = SComp<TransformComponent>(trip.Call);
                var caller = SEntMan.SpawnEntity("CMMobHuman", button.Coordinates.Offset(-Vector2.UnitY));
                Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(caller, trip.Call), Is.True, lift.Lower);
                Assert.That(lift.ArriveAt, Is.Not.Null, lift.Lower);
            }
            Assert.That(SComp<BuckleComponent>(rider).Buckled, Is.True);
        });

        await Server.WaitRunTicks(20);
        await Server.WaitAssertion(() =>
        {
            foreach (var observer in observers)
                AssertPosition(observer.Uid, observer.Lower);
            foreach (var trip in trips)
            {
                var lift = SComp<CMUDeckLiftComponent>(trip.Panel);
                AssertGates(lift, lift.Lower);
                AssertPosition(trip.Load, trip.Start);
                AssertPosition(trip.Operator, trip.PanelStart - Vector2.UnitX);
                AssertPosition(trip.Panel, trip.PanelStart);
            }
            Assert.That(SComp<BuckleComponent>(rider).Buckled, Is.True);
            foreach (var trip in trips)
            {
                var lift = SComp<CMUDeckLiftComponent>(trip.Panel);
                var button = SEntMan.QueryEntities<CMUDeckLiftCallComponent>().Single(e => e.Comp.Landing == lift.Upper);
                var approach = lift.Upper.Contains("cargo") ? Vector2.UnitX : -Vector2.UnitY;
                var caller = SEntMan.SpawnEntity("CMMobHuman", SComp<TransformComponent>(button.Owner).Coordinates.Offset(approach));
                Assert.That(Server.System<SharedInteractionSystem>().InteractionActivate(caller, button.Owner), Is.True, lift.Upper);
                Assert.That(lift.ArriveAt, Is.Not.Null, lift.Upper);
            }
        });

        void AssertPosition(EntityUid uid, Vector2 expected)
        {
            var xform = SComp<TransformComponent>(uid);
            Assert.That(xform.GridUid, Is.EqualTo(ship));
            Assert.That(Vector2.Distance(xform.LocalPosition, expected), Is.LessThan(0.05f),
                $"{SEntMan.ToPrettyString(uid)} at {xform.LocalPosition}, expected {expected}");
            if (SEntMan.TryGetComponent<GridVehicleMoverComponent>(uid, out var mover))
                Assert.That(Vector2.Distance(mover.Position, expected), Is.LessThan(0.05f));
        }

        void AssertGates(CMUDeckLiftComponent lift, string? open)
        {
            foreach (var id in new[] { lift.Lower, lift.Upper })
            {
                var rails = SEntMan.QueryEntities<CMUElevatorRailComponent>().Where(e => e.Comp.ElevatorId == id).ToArray();
                Assert.That(rails, Is.Not.Empty);
                foreach (var rail in rails)
                {
                    Assert.That(SComp<PhysicsComponent>(rail.Owner).Hard, Is.EqualTo(id != open), id);
                }
            }
        }
    }

    [Test]
    public async Task OccupiedLandingCancelsTripAndReopensSourceGates()
    {
        EntityUid panel = default, crate = default;
        Vector2 start = default;
        await Server.WaitAssertion(() =>
        {
            var path = SProtoMan.Index<GameMapPrototype>("CMUGoldenArrow").MapPath;
            Assert.That(Server.System<MapLoaderSystem>().TryLoadMap(path, out var map, out _,
                DeserializationOptions.Default with { InitializeMaps = true }), Is.True);
            var ship = map!.Value.Owner;
            var lift = SEntMan.QueryEntities<CMUDeckLiftComponent>()
                .Single(e => e.Comp.Lower.Contains("cargo") && SComp<TransformComponent>(e.Owner).GridUid == ship);
            panel = lift.Owner;
            start = SComp<TransformComponent>(panel).LocalPosition;
            var landing = SEntMan.QueryEntities<CMUDeckLiftLandingComponent>()
                .Single(e => e.Comp.Id == lift.Comp.Upper && SComp<TransformComponent>(e.Owner).GridUid == ship);
            var user = SEntMan.SpawnEntity("CMMobHuman", new EntityCoordinates(ship, start - Vector2.UnitX));
            var position = SComp<TransformComponent>(landing.Owner).Coordinates.Offset(new Vector2(2, 2));
            crate = SEntMan.SpawnEntity("RMCCrateGreen", position);
            lift.Comp.TravelTime = TimeSpan.FromSeconds(0.2);
            var interaction = Server.System<SharedInteractionSystem>();
            Assert.That(interaction.InteractionActivate(user, panel), Is.True);
            Assert.That(lift.Comp.ArriveAt, Is.Null);
            Server.System<SharedTransformSystem>().SetLocalPosition(crate, start - Vector2.UnitY);
            Assert.That(interaction.InteractionActivate(user, panel), Is.True);
            Assert.That(lift.Comp.ArriveAt, Is.Not.Null);
            SEntMan.SpawnEntity("CMMobHuman", position);
        });

        await Server.WaitRunTicks(20);
        await Server.WaitAssertion(() =>
        {
            var lift = SComp<CMUDeckLiftComponent>(panel);
            Assert.That(lift.ArriveAt, Is.Null);
            Assert.That(SComp<TransformComponent>(panel).LocalPosition, Is.EqualTo(start));
            Assert.That(SComp<TransformComponent>(crate).LocalPosition, Is.EqualTo(start - Vector2.UnitY));
            foreach (var rail in SEntMan.QueryEntities<CMUElevatorRailComponent>().Where(e => e.Comp.ElevatorId == lift.Lower))
                Assert.That(SComp<PhysicsComponent>(rail.Owner).Hard, Is.False);
        });
    }

    [Test]
    public async Task ShipLinksSurviveMapRoundTrip()
    {
        EntityUid ship = default;
        await Server.WaitAssertion(() =>
        {
            var loader = Server.System<MapLoaderSystem>();
            var path = SProtoMan.Index<GameMapPrototype>("CMUGoldenArrow").MapPath;
            Assert.That(loader.TryLoadMap(path, out var source, out _), Is.True);
            using var writer = new StringWriter();
            Assert.That(loader.TrySaveMap(source!.Value.Owner, writer), Is.True);
            Server.System<SharedMapSystem>().DeleteMap(source.Value.Comp.MapId);

            using var reader = new StringReader(writer.ToString());
            var options = DeserializationOptions.Default with { InitializeMaps = true };
            Assert.That(loader.TryLoadMap(reader, path.ToString(), out var map, out _, options), Is.True);
            ship = map!.Value.Owner;
        });

        await Server.WaitRunTicks(2);
        await Server.WaitAssertion(() =>
        {
            bool OnShip(EntityUid uid) => SEntMan.GetComponent<TransformComponent>(uid).GridUid == ship;

            var fixtures = SEntMan.QueryEntities<CMUFreePlacementComponent>()
                .Where(e => OnShip(e.Owner) && e.Comp.Offset != Vector2.Zero).ToArray();
            Assert.That(fixtures, Has.Length.EqualTo(433));
            foreach (var (uid, placement) in fixtures)
            {
                var xform = SComp<TransformComponent>(uid);
                var pos = xform.LocalPosition;
                var center = new Vector2(MathF.Floor(pos.X), MathF.Floor(pos.Y)) + new Vector2(0.5f);
                Assert.That(xform.Anchored, Is.True, $"{SEntMan.ToPrettyString(uid)}");
                Assert.That(pos - center, Is.EqualTo(placement.Offset), $"{SEntMan.ToPrettyString(uid)}");
            }

            var ladders = SEntMan.QueryEntities<LadderComponent>().Where(e => OnShip(e.Owner)).ToArray();
            Assert.That(ladders, Has.Length.EqualTo(4));
            foreach (var ladder in ladders)
            {
                var other = ladders.Single(e => e.Owner == ladder.Comp.Other);
                Assert.That(other.Owner, Is.Not.EqualTo(ladder.Owner));
                Assert.That(other.Comp.Other, Is.EqualTo(ladder.Owner));
            }

            var storage = SEntMan.QueryEntities<EntityStorageComponent>().Where(e => OnShip(e.Owner)).ToArray();
            foreach (var (name, count) in new[] { ("long-life food storage", 12), ("gym equipment", 16) })
            {
                var locker = storage.Single(e => SComp<MetaDataComponent>(e.Owner).EntityName == name);
                Assert.That(locker.Comp.Contents.ContainedEntities, Has.Count.EqualTo(count), name);
            }

            // Check real pairing after serialization. Each leaf must open its neighbor across the doorway.
            var leaves = SEntMan.QueryEntities<CMDoubleDoorComponent>().Where(e => OnShip(e.Owner))
                .Select(e => e.Owner).ToHashSet();
            Assert.That(leaves, Has.Count.EqualTo(12));
            while (leaves.Count > 0)
            {
                var leaf = leaves.First();
                leaves.Remove(leaf);
                var transform = SComp<TransformComponent>(leaf);
                var adjacent = transform.LocalPosition + transform.LocalRotation.RotateVec(-Vector2.UnitY);
                var other = leaves.Single(uid => Vector2.Distance(SComp<TransformComponent>(uid).LocalPosition, adjacent) < 0.01f);
                leaves.Remove(other);
                Server.System<SharedDoorSystem>().StartOpening(leaf, SComp<DoorComponent>(leaf));
                Assert.That(SComp<DoorComponent>(other).State, Is.EqualTo(DoorState.Opening));
            }

            var doors = SEntMan.QueryEntities<RMCPodDoorComponent>()
                .Where(e => OnShip(e.Owner)).Select(e => e.Comp.Id).ToHashSet();
            var buttons = SEntMan.QueryEntities<RMCDoorButtonComponent>()
                .Where(e => OnShip(e.Owner)).Select(e => e.Comp.Id).ToArray();
            Assert.That(buttons, Is.Not.Empty);
            foreach (var button in buttons)
            {
                Assert.That(button, Is.Not.Null.And.Not.Empty);
                Assert.That(doors, Does.Contain(button));
            }

            var pads = SEntMan.QueryEntities<VendorMarkerComponent>()
                .Count(e => OnShip(e.Owner) && e.Comp.Class == PlatoonMarkerClass.DropshipDestination);
            Assert.That(pads, Is.EqualTo(2));
        });
    }
}
