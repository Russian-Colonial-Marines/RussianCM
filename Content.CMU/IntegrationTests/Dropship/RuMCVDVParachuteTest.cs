using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server.Shuttles.Components;
using Content.Server._RMC14.Dropship;
using Content.Shared.Doors.Components;
using Content.Shared._RMC14.Weapons.Ranged.IFF;
using Content.Shared.Hands.EntitySystems;
using Content.Shared._RMC14.CrashLand;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.ParaDrop;
using Content.Shared.Inventory;
using Content.Shared.ParaDrop;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Dropship;

[TestFixture, NonParallelizable]
public sealed class RuMCVDVParachuteTest : GameTest
{
    private const RuMCVDVParachuteUi Key = RuMCVDVParachuteUi.Key;

    private void Send(EntityUid pack, EntityUid actor, Vector2i target) =>
        SEntMan.EventBus.RaiseLocalEvent(pack, new RuMCVDVParachuteMessage(target) { Actor = actor, UiKey = Key });

    [TestCase("RuMCVDVParachute", true)]
    [TestCase("RMCParachute", false)]
    public async Task SaveOnlyOnDeckAndDropOnExitWithoutFlare(string packId, bool hasStorage)
    {
        var ship = await Pair.CreateTestMap();
        var ground = await Pair.CreateTestMap();
        var offset = new Vector2i(320, -175);
        var center = new Vector2i(38, 21);
        var target = center + offset;
        EntityUid user = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            SEntMan.EnsureComponent<RMCPlanetComponent>(ground.MapUid).Offset = offset;
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            // The centre is blocked. Only one of the two remaining tiles is within ten tiles.
            maps.SetTile(ground.Grid, center, floor);
            maps.SetTile(ground.Grid, center + new Vector2i(9, 0), floor);
            maps.SetTile(ground.Grid, center + new Vector2i(9, 9), floor);
            SSpawnAtPosition("CMWallMetal", maps.GridTileToLocal(ground.Grid, ground.Grid.Comp, center));
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            Assert.That(Server.System<RMCPlanetSystem>().TryPlanetToCoordinates(target, out var point), Is.True, "planet");
            Assert.That(point.Position, Is.EqualTo(new Vector2(38, 21)), "offset");
            var safe = point.Offset(new Vector2(9.5f, 0.5f));
            Assert.That(maps.TryFindGridAt(safe, out var grid, out var gridComp), Is.True, "landing grid");
            var tile = maps.GetTileRef(grid, gridComp!, safe);
            Assert.That(Server.System<SharedCrashLandSystem>().IsLandableTile((grid, gridComp!), tile), Is.True, "landing tile");
            user = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            var pack = SSpawnAtPosition(packId, ship.GridCoords);
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryEquip(user, pack, "back", true, true), Is.True);
            var ui = Server.System<SharedUserInterfaceSystem>();
            Assert.That(ui.HasUi(pack, Key), Is.True);
            Assert.That(SEntMan.HasComponent<StorageComponent>(pack), Is.EqualTo(hasStorage));
            Assert.That(ui.HasUi(pack, StorageComponent.StorageUiKey.Key), Is.EqualTo(hasStorage));
            Assert.That(SEntMan.HasComponent<ParaDroppableComponent>(user), Is.True);
            var guidance = SComp<RuMCVDVParachuteComponent>(pack);
            Send(pack, user, target);
            Assert.That(guidance.Target, Is.EqualTo(target));
            Send(pack, user, new Vector2i(int.MaxValue, 0));
            Assert.That(guidance.Target, Is.EqualTo(target));
            SEntMan.EnsureComponent<DropshipComponent>(ship.Grid);
            SEntMan.RemoveComponent<ShuttleComponent>(ship.Grid);
            var ftl = SEntMan.EnsureComponent<FTLComponent>(ship.Grid);
            ftl.State = FTLState.Travelling;
            Send(pack, user, target);
            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.False);
            SEntMan.EnsureComponent<DropshipInFlyByComponent>(ship.Grid);
            ftl.State = FTLState.Starting;
            Send(pack, user, target);
            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.False);
            ftl.State = FTLState.Travelling;
            Send(pack, user, target);
            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.False);
            Assert.That(SComp<TransformComponent>(user).GridUid, Is.EqualTo(ship.Grid.Owner));
            // Stepping beyond the last tile reparents the jumper from the ship to its transit map.
            SEntMan.EnsureComponent<FTLMapComponent>(ship.MapUid);
            Server.System<SharedTransformSystem>().SetCoordinates(user, new EntityCoordinates(ship.MapUid, 5f, 0.5f));

            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.True, "jump started");
            var landing = SComp<SkyFallingComponent>(user).TargetCoordinates!.Value;
            Assert.That(Server.System<SharedTransformSystem>().ToMapCoordinates(landing), Is.EqualTo(safe));
            Send(pack, user, offset);
            Assert.That(SComp<SkyFallingComponent>(user).TargetCoordinates, Is.EqualTo(landing));
            SEntMan.RemoveComponent<FTLComponent>(ship.Grid);
        });
        await Pair.RunSeconds(6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(user).MapID, Is.EqualTo(ground.MapId));
            Assert.That(SEntMan.HasComponent<ParaDroppingComponent>(user), Is.False);
        });
    }

    [TestCase("RMCParachute", "enemy", 60f, false)]
    [TestCase("RuMCVDVParachute", "enemy", 60f, false)]
    [TestCase("RMCParachute", "enemy", 61f, true)]
    [TestCase("RMCParachute", "ally", 0f, true)]
    [TestCase("RMCParachute", "neutral", 0f, true)]
    [TestCase("RMCParachute", "carried", 0f, true)]
    [TestCase("RMCParachute", "planted", 0f, false)]
    [TestCase("RMCParachute", "friendlyFlag", 0f, true)]
    [TestCase("RMCParachute", "scatter", 65f, false)]
    [TestCase("RMCParachute", "beacon", 0f, false)]
    public async Task ProtectedExit(string packId, string scenario, float distance, bool allowed)
    {
        var ship = await Pair.CreateTestMap();
        var ground = await Pair.CreateTestMap();
        var target = new Vector2i(38, 21);
        EntityUid user = default;
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            SEntMan.EnsureComponent<RMCPlanetComponent>(ground.MapUid).Offset = Vector2i.Zero;
            var floor = new Tile(Server.ResolveDependency<ITileDefinitionManager>()["Plating"].TileId);
            maps.SetTile(ship.Grid, Vector2i.Zero, floor);
            maps.SetTile(ground.Grid, target + new Vector2i(scenario == "scatter" ? 9 : 0, 0), floor);
        });
        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            user = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            var pack = SSpawnAtPosition(packId, ship.GridCoords);
            var iff = Server.System<GunIFFSystem>();
            iff.SetUserFaction(user, "OPFOR");
            Assert.That(Server.System<InventorySystem>().TryEquip(user, pack, "back", true, true), Is.True);
            if (scenario != "beacon")
                Send(pack, user, target);

            SEntMan.EnsureComponent<DropshipComponent>(ship.Grid);
            SEntMan.RemoveComponent<ShuttleComponent>(ship.Grid);
            SEntMan.EnsureComponent<DropshipInFlyByComponent>(ship.Grid);
            SEntMan.EnsureComponent<FTLComponent>(ship.Grid).State = FTLState.Travelling;
            SEntMan.EnsureComponent<FTLMapComponent>(ship.MapUid);
            var xform = Server.System<SharedTransformSystem>();
            if (scenario is "carried" or "planted" or "friendlyFlag")
            {
                var pos = new EntityCoordinates(ground.Grid, 38.5f, 21.5f);
                var bearer = SSpawnAtPosition("CMMobHuman", pos);
                iff.SetUserFaction(bearer, scenario == "friendlyFlag" ? "OPFOR" : "GOVFOR");
                var flag = SSpawnAtPosition("AU14FlagCarriableUA", pos);
                var hands = Server.System<SharedHandsSystem>();
                Assert.That(hands.TryPickupAnyHand(bearer, flag), Is.True);
                if (scenario != "carried")
                {
                    Assert.That(hands.TryDrop(bearer, flag), Is.True);
                    xform.SetCoordinates(flag, pos);
                    xform.AnchorEntity(flag);
                    Assert.That(SComp<TransformComponent>(flag).Anchored, Is.True);
                }
            }
            else
            {
                var pad = SEntMan.SpawnEntity(null, new EntityCoordinates(ground.Grid, 38f + distance, 21f));
                SEntMan.EnsureComponent<DropshipDestinationComponent>(pad);
                var dropships = Server.System<DropshipSystem>();
                dropships.SetFactionController(pad, "govfor");
                if (scenario is "ally" or "neutral")
                    dropships.SetFactionController(pad, scenario == "ally" ? "opfor" : string.Empty);
                if (scenario == "beacon")
                    SEntMan.EnsureComponent<ActiveParaDropComponent>(ship.Grid).DropTarget = pad;
            }

            xform.SetCoordinates(user, new EntityCoordinates(ship.MapUid, 5f, 0.5f));
            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.EqualTo(allowed));
            SEntMan.RemoveComponent<FTLComponent>(ship.Grid);
        });
        if (allowed)
        {
            await Pair.RunSeconds(6f);
            await Server.WaitAssertion(() =>
                Assert.That(SComp<TransformComponent>(user).MapID, Is.EqualTo(ground.MapId)));
            return;
        }

        await Pair.RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<TransformComponent>(user).GridUid, Is.EqualTo(ship.Grid.Owner));
            Assert.That(SEntMan.HasComponent<ParaDroppingComponent>(user), Is.False);
        });
    }

    [TestCase("RMCSPPDoorAft")]
    [TestCase("RMCSPPDoorPort")]
    public async Task FlyByExitsAreControlledOnlyInTransit(string doorId)
    {
        var ship = await Pair.CreateTestMap();
        var grid = ship.Grid.Owner;
        EntityUid console = default, door = default, actor = default;
        DoorState State() => SComp<DoorComponent>(door).State;
        void Command(bool open) => SEntMan.EventBus.RaiseLocalEvent(console,
            new DropshipFlyByExitsMsg(open) { Actor = actor, UiKey = DropshipNavigationUiKey.Key });

        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<DropshipComponent>(grid);
            SEntMan.RemoveComponent<ShuttleComponent>(grid);
            var maps = Server.System<SharedMapSystem>();
            maps.SetTile(ship.Grid, new Vector2i(1, 0), ship.Tile.Tile);
            console = SEntMan.SpawnAttachedTo("CMComputerDropshipNavigationERTThirdParty", ship.GridCoords);
            door = SEntMan.SpawnAttachedTo(doorId, new EntityCoordinates(grid, 1.5f, 0.5f));
            actor = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            var ftl = SEntMan.EnsureComponent<FTLComponent>(grid);

            ftl.State = FTLState.Travelling;
            Command(true);
            Assert.That(State(), Is.EqualTo(DoorState.Closed), "ordinary flight");
            SEntMan.EnsureComponent<DropshipInFlyByComponent>(grid);
            ftl.State = FTLState.Starting;
            Command(true);
            Assert.That(State(), Is.EqualTo(DoorState.Closed), "takeoff");
            ftl.State = FTLState.Travelling;
            Command(true);
            Assert.That(State(), Is.AnyOf(DoorState.Opening, DoorState.Open));
            Assert.That(SComp<DoorBoltComponent>(door).BoltsDown, Is.True);
        });
        await Pair.RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State(), Is.EqualTo(DoorState.Open));
            Command(false);
            Assert.That(State(), Is.AnyOf(DoorState.Closing, DoorState.Closed));
            Assert.That(SComp<DoorBoltComponent>(door).BoltsDown, Is.True);
        });
        await Pair.RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(State(), Is.EqualTo(DoorState.Closed));
            Command(true);
            Assert.That(State(), Is.AnyOf(DoorState.Opening, DoorState.Open));
            SComp<FTLComponent>(grid).State = FTLState.Arriving;
            Server.System<DropshipSystem>().RaiseUpdate(grid);
            Assert.That(State(), Is.AnyOf(DoorState.Closing, DoorState.Closed));
        });
        await Pair.RunSeconds(1.5f);
        await Server.WaitAssertion(() =>
        {
            Command(true);
            Assert.That(State(), Is.AnyOf(DoorState.Closing, DoorState.Closed));
            SEntMan.RemoveComponent<FTLComponent>(grid);
        });
    }

    [TestCase("RuMCVDVParachute")]
    [TestCase("RMCParachute")]
    public async Task WornPackOpensAndReplicatesCoordinates(string packId)
    {
        var ship = await Pair.CreateTestMap();
        NetEntity netPack = default;
        var target = new Vector2i(-322, 267);
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            var pack = SSpawnAtPosition(packId, ship.GridCoords);
            netPack = SEntMan.GetNetEntity(pack);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, pack, "back", true, true), Is.True);
            Assert.That(Server.System<SharedUserInterfaceSystem>().TryOpenUi(pack, Key, user), Is.True);
            Send(pack, user, target);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var pack = CEntMan.GetEntity(netPack);
            Assert.That(CComp<RuMCVDVParachuteComponent>(pack).Target, Is.EqualTo(target));
            Assert.That(Client.System<SharedUserInterfaceSystem>().IsUiOpen(pack, Key), Is.True);
        });
    }

    [TestCase("RuMCVDVParachute")]
    [TestCase("RMCParachute")]
    public async Task OnlyWearerCanSaveAndInvalidLandingDoesNotLaunch(string packId)
    {
        var ship = await Pair.CreateTestMap();
        var ground = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            SEntMan.EnsureComponent<RMCPlanetComponent>(ground.MapUid).Offset = Vector2i.Zero;
            var user = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            var other = SSpawnAtPosition("CMMobHuman", ship.GridCoords);
            var pack = SSpawnAtPosition(packId, ship.GridCoords);
            var guidance = SComp<RuMCVDVParachuteComponent>(pack);
            Send(pack, user, Vector2i.One);
            Assert.That(guidance.Target, Is.Null);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, pack, "back", true, true), Is.True);
            Send(pack, other, Vector2i.One);
            Assert.That(guidance.Target, Is.Null);
            SEntMan.EnsureComponent<DropshipComponent>(ship.Grid);
            SEntMan.EnsureComponent<DropshipInFlyByComponent>(ship.Grid);
            SEntMan.EnsureComponent<FTLComponent>(ship.Grid).State = FTLState.Travelling;
            Send(pack, user, new Vector2i(9999, -9999));
            Assert.That(SEntMan.HasComponent<SkyFallingComponent>(user), Is.False);
            Assert.That(SComp<TransformComponent>(user).GridUid, Is.EqualTo(ship.Grid.Owner));
            SEntMan.RemoveComponent<FTLComponent>(ship.Grid);
        });
    }
}
