using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.CMU14.Threats;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Threats;

public sealed class CMUDistressSurvivorSpawnTest : GameTest
{
    private static readonly ProtoId<ThreatPrototype> Threat = "CMUTestSurvivorThreat";
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: CMUTestSurvivorStation
          components:
          - type: StationSpawning
          - type: StationJobs
            availableJobs: {}
        - type: entity
          id: CMUTestSurvivorPlanet
          components:
          - type: RMCPlanetMapPrototype
            mapId: USSBushRedux
            roundstartthirdpartiesonground: true
            threats: [ CMUTestSurvivorThreat ]
            thirdparties: [ CMUTestLobbySurvivors ]
        - type: threat
          id: CMUTestSurvivorThreat
          roundstartspawns: XenoThreatSpawns
          threatratio: 1
          thirdpartyratio: 1
        - type: thirdParty
          id: CMUTestLobbySurvivors
          partyspawn: CMUTestLobbySurvivorSpawn
          roundstart: true
          announceAsSurvivors: true
          minplayers: 1
          announcearrival: ""
        - type: partySpawn
          id: CMUTestLobbySurvivorSpawn
          leadersToSpawn: {}
          gruntsToSpawn:
            CMUBosenmoriColonistHunter: 2
          scaling:
            CMUBosenmoriColonistHunter: { benchmark: 0, whenToBeginScaling: 0, scale: 1, maximum: 2 }
        """;

    [TestCase(false)]
    [TestCase(true)]
    public async Task SpawnUsesAnnouncedPopulationWithOrWithoutThreat(bool withThreat)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var ticker = Server.System<GameTicker>();
            var round = Server.System<AuRoundSystem>();
            ticker.SetGamePreset("DistressSignal");
            ticker.ToggleReady(ServerSession!, false);
            Assert.That(ticker.ReadyPlayerCount(), Is.Zero);
            Assert.That(round.SetPlanet("CMUTestSurvivorPlanet"), Is.True);
            Assert.That(round.TryLockDistressSignalThirdParties(out var announced), Is.True);
            Assert.That(announced, Is.EqualTo(1));
            for (var i = 0; i < 2; i++)
                SEntMan.SpawnAtPosition("thirdpartymemberspawnmarker", map.GridCoords);

            var threat = SProtoMan.Index(Threat);
            var parties = Server.System<ThirdPartySystem>();
            if (withThreat)
                parties.StartThirdPartySpawning(threat);
            else
            {
                // Exercise round-start job assignment on the test map without loading a full planet.
                SEntMan.SpawnAtPosition("CMUTestSurvivorStation", map.GridCoords);
                typeof(GameTicker).GetMethod("SpawnPlayers", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(ticker, [new List<ICommonSession>(), new Dictionary<NetUserId, HumanoidCharacterProfile>(), false]);
                Assert.That(round.SelectedThreat, Is.Null);
            }

            Assert.That(Survivors(), Is.EqualTo(announced));
            Assert.That(ticker.ReadyPlayerCount(), Is.Zero);

            parties.StartThirdPartySpawning(threat);
            Assert.That(Survivors(), Is.EqualTo(announced), "Starting the threat queue must not duplicate survivors.");

            var party = round.SelectedThirdParties.Single();
            Assert.That(round.SpawnedThirdParties, Does.Contain(party));
            ticker.RestartRound();
            Assert.That(round.SpawnedThirdParties, Does.Not.Contain(party),
                "A new round must be able to select the same survivors even before a full preset vote.");
        });

        int Survivors() => SEntMan.EntityQuery<GhostRoleComponent, MetaDataComponent>()
            .Count(pair => pair.Item2.EntityPrototype?.ID == "CMUBosenmoriColonistHunter");
    }
}
