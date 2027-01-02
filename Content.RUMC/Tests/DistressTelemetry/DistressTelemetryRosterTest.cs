using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Rules;
using Content.Server._RuMC14.DistressTelemetry;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.Synth;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Mobs;
using Content.Shared.NPC.Components;
using Content.Shared.Preferences;

namespace Content.IntegrationTests._RuMC14.DistressTelemetry;

// CMU14: exercise the CMU job profiles and hive assignment with a connected player.
[TestFixture]
public sealed class DistressTelemetryRosterTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task RosterCountsConsciousPlayersSeparatelyFromBodiesAndExcludesOtherSides()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var telemetry = Server.System<DistressTelemetrySystem>();
            var distress = Server.System<CMDistressSignalRuleSystem>();
            var hives = Server.System<SharedXenoHiveSystem>();
            var spawning = Server.System<StationSpawningSystem>();
            var session = ServerSession!;
            var originalBody = session.AttachedEntity;
            var originalHive = distress.TheHive;
            try
            {
                SEntMan.EnsureComponent<RMCPlanetComponent>(map.MapUid);
                var hive = SSpawnAtPosition("CMXenoHive", map.GridCoords);
                distress.TheHive = hive;
                var empty = telemetry.CaptureSnapshot(0);
                Assert.That(empty.Govfor, Is.Zero);
                Assert.That(empty.Xenos, Is.Zero);
                Assert.That(empty.Experience, Is.Empty);

                EntityUid SpawnJob(string job) =>
                    spawning.SpawnPlayerMob(map.GridCoords, job, new HumanoidCharacterProfile(), station: null);

                var marine = SpawnJob("AU14JobGOVFORSquadRifleman");
                var opponent = SpawnJob("AU14JobOPFORSquadRifleman");
                var synth = SpawnJob("AU14JobGOVFORAuxSupportSynth");
                Assert.That(SComp<MarineComponent>(marine).Faction, Is.EqualTo("govfor"));
                Assert.That(SComp<MarineComponent>(opponent).Faction, Is.EqualTo("opfor"));
                Assert.That(SEntMan.HasComponent<SynthComponent>(synth), Is.True);

                var otherHive = SSpawnAtPosition("CMXenoHive", map.GridCoords);
                var queen = SSpawnAtPosition("CMXenoQueen", map.GridCoords);
                // Combat observes DamageChangedEvent on this component before lethal transitions.
                Assert.That(SEntMan.HasComponent<NpcFactionMemberComponent>(marine), Is.True);
                Assert.That(SEntMan.HasComponent<NpcFactionMemberComponent>(queen), Is.True);
                var larva = SSpawnAtPosition("CMXenoLarva", map.GridCoords);
                var lesser = SSpawnAtPosition("CMXenoLesserDrone", map.GridCoords);
                Assert.That(hives.GetHive(queen)?.Owner, Is.EqualTo(hive));
                Assert.That(hives.GetHive(larva)?.Owner, Is.EqualTo(hive));
                Assert.That(hives.GetHive(lesser)?.Owner, Is.EqualTo(hive));
                hives.SetHive(SSpawnAtPosition("CMXenoDrone", map.GridCoords), otherHive);

                Server.PlayerMan.SetAttachedEntity(session, marine);
                var first = telemetry.CaptureSnapshot(60);
                telemetry.SampleField(60);
                var field = telemetry.FreezeField();
                Assert.That(field.Samples[0].GovforSectors, Is.EqualTo(1));
                Assert.That(field.Samples[0].XenoSectors, Is.Zero);
                Assert.That(field.Parameters.WarriorCritical, Is.Positive);
                Assert.That(field.Parameters.WarriorDead, Is.GreaterThan(field.Parameters.WarriorCritical));
                Assert.That(first.Govfor, Is.EqualTo(1), "OPFOR and the GOVFOR synthetic must be excluded.");
                Assert.That(first.GovforActive, Is.EqualTo(1));
                Assert.That(first.GovforGround, Is.EqualTo(1));
                Assert.That(first.Experience["govfor"].Count, Is.EqualTo(1));
                Assert.That(first.Xenos, Is.EqualTo(2), "Only the primary hive's queen and larva occupy slots.");
                Assert.That(first.Larvae, Is.EqualTo(1));
                Assert.That(first.QueenAlive, Is.True);
                Assert.That(first.QueenActive, Is.False);
                Assert.That(first.XenosActive, Is.Zero);
                Assert.That(first.XenoCastes, Is.Empty);

                Server.System<MobStateSystem>().ChangeMobState(marine, MobState.Critical);
                var critical = telemetry.CaptureSnapshot(120);
                Assert.That(critical.Govfor, Is.EqualTo(1));
                Assert.That(critical.GovforCritical, Is.EqualTo(1));
                Assert.That(critical.GovforActive, Is.Zero);
                Assert.That(critical.GovforGround, Is.Zero);
                Assert.That(critical.GovforRoles, Is.Empty);

                Server.PlayerMan.SetAttachedEntity(session, queen);
                var last = telemetry.CaptureSnapshot(180);
                telemetry.SampleField(180);
                Assert.That(telemetry.FreezeField().Samples[^1].XenoSectors, Is.EqualTo(1));
                Assert.That(field.Samples, Has.Length.EqualTo(1));
                Assert.That(last.QueenActive, Is.True);
                Assert.That(last.XenosActive, Is.EqualTo(1));
                Assert.That(last.XenosGround, Is.EqualTo(1));
                Assert.That(last.XenoCastes["CMXenoQueen"], Is.EqualTo(1));
                Assert.That(last.Experience["queen"].Count, Is.EqualTo(1));
                Assert.That(last.Experience["xenos"].Count, Is.EqualTo(1));
            }
            finally
            {
                distress.TheHive = originalHive;
                Server.PlayerMan.SetAttachedEntity(session, originalBody);
            }
        });
    }
}
