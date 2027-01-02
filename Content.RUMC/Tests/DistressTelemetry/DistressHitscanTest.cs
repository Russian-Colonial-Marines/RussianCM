using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Rules;
using Content.Server._RuMC14.DistressTelemetry;
using Content.Shared._RMC14.Marines;
using Content.Shared.CMU14.Mobs;
using Content.Shared.Mobs;
using Content.Shared.Weapons.Hitscan.Events;
using Content.Shared.Weapons.Hitscan.Systems;

namespace Content.IntegrationTests._RuMC14.DistressTelemetry;

// CMU14: use the real ray damage path, including the gun Origin used by the medical systems.
[TestFixture]
public sealed class DistressHitscanTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task Xm99HitUsesShooterAndGunOnlyWhileTheTargetIsAlive()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var distress = Server.System<CMDistressSignalRuleSystem>();
            var probe = Server.System<DistressHitscanProbeSystem>();
            var originalHive = distress.TheHive;
            try
            {
                distress.TheHive = SSpawnAtPosition("CMXenoHive", map.GridCoords);
                var queen = SSpawnAtPosition("CMXenoQueen", map.GridCoords);
                var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                SEntMan.EnsureComponent<MarineComponent>(shooter).Faction = "govfor";
                var gun = SSpawnAtPosition("AU14WeaponXM99A", map.GridCoords);
                var ray = SSpawnAtPosition("AU14PlasmaShot", map.GridCoords);
                probe.Telemetry = Server.System<DistressTelemetrySystem>();
                probe.Target = queen;
                var hit = new HitscanRaycastFiredEvent
                {
                    Data = new HitscanRaycastFiredData { Shooter = shooter, Gun = gun, Hitscan = ray, HitEntity = queen },
                };
                SEntMan.EventBus.RaiseLocalEvent(ray, ref hit);
                Assert.That(hit.CMUDamage.Float(), Is.Positive);
                Assert.That(probe.Hit, Is.EqualTo(new DistressTelemetrySystem.CombatHit(shooter, gun, false, true)));
                Assert.That(Server.System<DistressTelemetrySystem>().CombatWeapon(probe.Hit?.Tool), Is.EqualTo("AU14WeaponXM99A"));
                Assert.That(Server.System<HitscanBasicDamageSystem>().CMUImpactShooter(queen, gun), Is.Null);

                Server.System<MobStateSystem>().ChangeMobState(queen, MobState.Dead);
                probe.Hit = null;
                SEntMan.EventBus.RaiseLocalEvent(ray, ref hit);
                Assert.That(probe.Hit, Is.Null, "Shooting a corpse is not a new hostile contact.");
            }
            finally
            {
                probe.Telemetry = null;
                probe.Target = null;
                probe.Hit = null;
                distress.TheHive = originalHive;
            }
        });
    }
}

public sealed class DistressHitscanProbeSystem : EntitySystem
{
    // Test systems load on both peers. Only the server owns telemetry.
    internal DistressTelemetrySystem? Telemetry;
    internal EntityUid? Target;
    internal DistressTelemetrySystem.CombatHit? Hit;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUMobDamageChangedEvent>(OnDamage);
    }

    private void OnDamage(ref CMUMobDamageChangedEvent ev)
    {
        if (ev.Mob.Owner == Target && ev.Args.DamageIncreased)
            Hit ??= Telemetry?.ResolveCombatHit(ev.Mob.Owner, ev.Args);
    }
}
