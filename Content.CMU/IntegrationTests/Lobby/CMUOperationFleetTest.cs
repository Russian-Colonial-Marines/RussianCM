using Content.Server.Atmos.EntitySystems;
using Content.Server.CMU14.Lobby;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.Maps;
using Content.Server.Spawners.Components;
using Content.Shared.Atmos;
using Content.Shared._RMC14.Dropship;
using Content.Shared.CCVar;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.util;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMUOperationFleetTest
{
    [TestCase("Daybreak")]
    [TestCase("CMUGoldenArrow")]
    [TestCase("Riptide")]
    [TestCase("USSBush")]
    public async Task AlternativeCarrierHasAUsableTransportPad(string carrier)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var ticker = entities.System<GameTicker>();
            var round = entities.System<AuRoundSystem>();
            var platoons = entities.System<PlatoonSpawnRuleSystem>();
            platoons.SelectedGovforPlatoon = server.ProtoMan.Index<PlatoonPrototype>("USCM");
            platoons.OpforOff = true;
            Assert.That(round.SetPlanet("AuPlanetChances"), Is.True);
            var proto = server.ProtoMan.Index<GameMapPrototype>(carrier);
            Assert.That(proto.PveShip, Is.True);
            round.SetOperationShips(carrier, "");
            Assert.That(round.ResolveGovforShip(null), Is.EqualTo(carrier));
            var grids = ticker.LoadGameMap(proto, out var map, DeserializationOptions.Default with { InitializeMaps = true });
            var spawns = entities.QueryEntities<SpawnPointComponent>().Where(point =>
                point.Comp.SpawnType == SpawnPointType.LateJoin &&
                entities.GetComponent<TransformComponent>(point.Owner).MapID == map).ToArray();
            Assert.That(spawns, Is.Not.Empty);
            foreach (var spawn in spawns)
            {
                var air = entities.System<AtmosphereSystem>().GetTileMixture(spawn.Owner);
                Assert.That(air, Is.Not.Null);
                Assert.That(air!.Pressure, Is.GreaterThan(Atmospherics.WarningLowPressure));
                Assert.That(air.GetMoles(Gas.Oxygen), Is.GreaterThan(0));
            }
            foreach (var grid in grids)
                entities.EnsureComponent<ShipFactionComponent>(grid).Faction = "govfor";
            Assert.That(ticker.StartGameRule(new EntProtoId("PlatoonSpawn")), Is.True);
            Assert.That(entities.QueryEntities<DropshipComponent>().Any(ship =>
                ship.Comp.Destination is { } pad &&
                entities.GetComponent<DropshipDestinationComponent>(pad).FactionController == "govfor"), Is.True);
            server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public async Task OperationDeploysTransportsToTheSelectedCarrier(bool custom, bool switchToRaijin)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            entities.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var ticker = entities.System<GameTicker>();
            var round = entities.System<AuRoundSystem>();
            var platoons = entities.System<PlatoonSpawnRuleSystem>();
            var access = entities.System<CMUEventAccessSystem>();
            var unit = server.ProtoMan.Index<PlatoonPrototype>("USCM");
            platoons.SelectedGovforPlatoon = unit;
            platoons.OpforOff = true;
            Assert.That(round.SetPlanet("AuPlanetChances"), Is.True);
            round.SetOperationShips("-", "-");
            Assert.That(round.GetSelectedPlanet()!.GovforInShip, Is.False);
            Assert.That(round.ResolveGovforShip(null), Is.Null);
            round.SetOperationShips("", "");
            Assert.That(round.GetSelectedPlanet()!.GovforInShip, Is.True);
            Assert.That(round.ResolveGovforShip(null), Is.EqualTo("USSBushRedux"));
            Assert.That(round.ResolveOpforShip(null), Is.Null);
            Assert.That(round.GetSelectedPlanet()!.OpforInShip, Is.False);

            if (custom)
            {
                var fleet = new CMUOperationFleet { Revision = access.GovFleet.Revision, CustomAircraft = true };
                Assert.That(CMUOperationAircraft.Dropships("AUTrijentMap", unit.CompatibleDropships, fleet), Is.Empty);
                fleet.Aircraft.Add(unit.CompatibleDropships.Single(p => p.Filename == "dynamic_gunship.yml").ToString());
                Assert.That(access.SetFleet(true, unit.ID, fleet), Is.True);
                round.SetOperationShips("-", "");
                round.SetGovforShip("USSBushRedux");
                Assert.That(round.GetSelectedPlanet()!.GovforInShip, Is.True);
                Assert.That(round.SetPlanet("CMUPlanetStableGarrisonDistress"), Is.True);
                Assert.That(round.GetSelectedPlanet()!.GovforInShip, Is.True);
                round.SetOperationShips("USSBushRedux", "");
                Assert.That(round.GetSelectedPlanet()!.GovforInShip, Is.True);
                if (switchToRaijin)
                {
                    Assert.That(round.SetPlanet("AUPlanetTrijent"), Is.True);
                    Assert.That(access.SetFleet(true, unit.ID, fleet), Is.False);
                    var available = CMUOperationAircraft.Dropships(round.GetSelectedPlanet()!.MapId, unit.CompatibleDropships, fleet);
                    Assert.That(available.Single().Filename, Is.EqualTo("omaha_deployment.yml"));
                }
                else
                    Assert.That(round.SetPlanet("AuPlanetChances"), Is.True);
            }

            var carrier = round.ResolveGovforShip(null);
            Assert.That(carrier, Is.EqualTo("USSBushRedux"));
            var grids = ticker.LoadGameMap(server.ProtoMan.Index<GameMapPrototype>(carrier!),
                out _, DeserializationOptions.Default with { InitializeMaps = true });
            foreach (var grid in grids)
                entities.EnsureComponent<ShipFactionComponent>(grid).Faction = "govfor";
            Assert.That(ticker.StartGameRule(new EntProtoId("PlatoonSpawn")), Is.True);
            var ships = entities.QueryEntities<DropshipComponent>().ToArray();
            Assert.That(ships, Has.Length.EqualTo(custom ? 1 : 2));
            var pads = new HashSet<EntityUid>();
            foreach (var ship in ships)
            {
                Assert.That(ship.Comp.Destination, Is.Not.Null);
                var pad = ship.Comp.Destination!.Value;
                Assert.That(pads.Add(pad), Is.True);
                Assert.That(entities.GetComponent<DropshipDestinationComponent>(pad).FactionController, Is.EqualTo("govfor"));
                if (custom)
                    Assert.That(entities.GetComponent<MetaDataComponent>(ship.Owner).EntityName == "Omaha", Is.EqualTo(switchToRaijin));
            }
            server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
        await pair.CleanReturnAsync();
    }
}
