using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Projectiles.Penetration;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Weapons;

[TestFixture, NonParallelizable]
public sealed class CMURicochetTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  id: CMUTestRicochetBullet
  parent: BaseBullet
  components:
  - type: CMURicochetProjectile
    maxAngle: 30
    chance: 1
    remaining: 1

- type: entity
  id: CMUTestRicochetPanel
  components:
  - type: Physics
    bodyType: Static
  - type: Fixtures
    fixtures:
      panel:
        shape: !type:PhysShapeAabb
          bounds: '-0.5,-0.5,0.5,0.5'
        layer: [WallLayer]
  - type: CMURicochetSurface

- type: entity
  id: CMUTestPenetratingRicochet
  parent: CMUTestRicochetBullet
  components:
  - type: RMCPenetratingProjectile
    range: 32
  - type: RMCProjectileDamageFalloff
  - type: ProjectileMaxRange
    max: 12
";

    [Test]
    public async Task ArmorPiercingCartridgesFireRicochetingProjectiles()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var panel = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            foreach (var cartridge in SProtoMan.EnumeratePrototypes<EntityPrototype>())
            {
                if (cartridge.Abstract || !cartridge.Components.TryGetValue("CartridgeAmmo", out var entry))
                    continue;

                var id = cartridge.ID;
                var bulletId = ((CartridgeAmmoComponent) entry.Component).Prototype.Id;
                if (id is "CMCartridgeRifle10x24mm" or "CMCartridge10x20mm" or "RMCCartridgeRevolverMatebaHE")
                    Assert.That(SProtoMan.Index<EntityPrototype>(bulletId).Components.ContainsKey("CMURicochetProjectile"), Is.False, id);

                if (!id.EndsWith("AP", StringComparison.Ordinal) &&
                    !id.Contains("APFSDS", StringComparison.Ordinal) &&
                    id is not ("RMCCartridgeRifleM5SPRHVP" or "RMCCartridgeRifleM5SPRHVHIP" or
                        "RMCCartridgeSniperType88" or "RMCCartridgeRifle10x24mmWP" or
                        "RuMCCartridgeHMG127x108mm" or "RuMCCartridgeHMG127x108mmTracer"))
                    continue;

                var bullet = SSpawnAtPosition(bulletId, map.GridCoords.Offset(new Vector2(0, 0.51f)));
                var bounce = SComp<CMURicochetProjectileComponent>(bullet);
                Assert.That(bounce.Chance, Is.EqualTo(0.35f), id);
                Assert.That(bounce.MaxAngle, Is.EqualTo(30f), id);
                Assert.That(bounce.Remaining, Is.EqualTo(3), id);
                bounce.Chance = 1f;
                Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f), Vector2.Zero, null);
                var body = SComp<PhysicsComponent>(bullet);
                Server.System<SharedProjectileSystem>().ProjectileCollide(
                    (bullet, SComp<ProjectileComponent>(bullet), body), panel, true);
                Assert.That(body.LinearVelocity.Y, Is.Positive, id);
                Assert.That(bounce.Remaining, Is.EqualTo(2), id);
                SEntMan.DeleteEntity(bullet);
            }
        });
    }

    [Test]
    public async Task SurfaceMarkerFollowsMaterialAcrossWallFamilies()
    {
        await Server.WaitAssertion(() =>
        {
            string[] excluded =
            {
                "WallWood", "CMWallWood", "AU14BuildWallWood", "CMUWallWoodReinforcedHeavy",
                "WoodenSupportWall", "WoodenSupportWallBroken", "Cardwall",
                "CMWallJungle", "CMWallForest", "RMCWallJungleStrata",
                "RUMCClayWall", "RUMCClayWallCoal", "WallRockSnowGold", "WallRockSand",
                "RCMWallShivaIce", "RMCWallStrataIceDirty", "CMUWallMineableLV376",
                "WallMeat", "WallWeb", "WallSolidChitin", "WallReinforcedChitin",
                "AU14BiomorphFleshWall", "WallXenoResin", "WallXenoResinReflective",
                "RMCWallBoneResin", "WallXenoMembrane", "CMU14XenoMyceliumWall",
                "CMU14XenoMyceliumMembrane", "RMCWallPrefabOrange2", "RCMWallShivaFab",
                "RMCWallContainmentWindow", "RMCTornadoWindow86", "RMCWallLifeboatWindow1",
                "RMCWallSandstone", "CMUYautjaTempleWall", "CMUYautjaPreserveSandstoneTemple",
            };
            string[] included =
            {
                "WallSolid", "CMWallMetal", "AU14BuildWallMetal", "CMWallReinforced", "CMWallReinforcedHeavy",
                "WallConcrete", "RUMCReinforcedConcreteWall", "WallRock", "RUMCStoneWall",
                "mineablesolarisrock", "mineablesolarisrocksteel", "CMUWallMineableLV376Steel",
                "RMCWallStrataRock", "CMUWallLamentRockDark", "RMCWallUranium", "RCMWallShivaReinforcedFab",
            };
            foreach (var id in excluded)
                Assert.That(SProtoMan.Index<EntityPrototype>(id).Components.ContainsKey("CMURicochetSurface"), Is.False, id);
            foreach (var id in included)
                Assert.That(SProtoMan.Index<EntityPrototype>(id).Components.ContainsKey("CMURicochetSurface"), Is.True, id);
        });
    }

    [Test]
    public async Task WoodCannotBounceEvenWithGuaranteedRoll()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var wall = SSpawnAtPosition("CMWallWood", map.GridCoords);
            var center = SComp<TransformComponent>(wall).Coordinates;
            var bullet = SSpawnAtPosition("CMUTestRicochetBullet", center.Offset(new Vector2(0, 0.55f)));
            Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f), Vector2.Zero, null);
            var projectile = SComp<ProjectileComponent>(bullet);
            var body = SComp<PhysicsComponent>(bullet);
            var sounds = CountSounds();
            Server.System<SharedProjectileSystem>().ProjectileCollide((bullet, projectile, body), wall);
            Assert.That(projectile.ProjectileSpent, Is.True);
            Assert.That(SComp<CMURicochetProjectileComponent>(bullet).Remaining, Is.EqualTo(1));
            Assert.That(body.LinearVelocity.Y, Is.Negative);
            Assert.That(CountSounds(), Is.EqualTo(sounds));
        });
    }

    [TestCase("CMUTestRicochetPanel")]
    [TestCase("CMWallMetal")]
    public async Task GlancingContactThroughPhysics(string prototype)
    {
        var map = await Pair.CreateTestMap();
        EntityUid bullet = default;
        NetEntity bulletNet = default;
        EntityUid shooter = default;
        EntityUid wall = default;
        await Server.WaitAssertion(() =>
        {
            wall = SSpawnAtPosition(prototype, map.GridCoords);
            Assert.That(SEntMan.HasComponent<CMURicochetSurfaceComponent>(wall), Is.True);
            var center = SComp<TransformComponent>(wall).Coordinates;
            shooter = SSpawnAtPosition("CMMobHuman", center.Offset(new Vector2(-3, 1)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, shooter);
            bullet = SSpawnAtPosition("CMUTestRicochetBullet", center.Offset(new Vector2(-1.5f, 1.15f)));
            bulletNet = SEntMan.GetNetEntity(bullet);
            Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f),
                Vector2.Zero, null, shooter, 10);
        });

        await Pair.RunSeconds(0.35f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(bullet), Is.True);
            var state = SComp<CMURicochetProjectileComponent>(bullet);
            Assert.That(state.Remaining, Is.Zero);
            Assert.That(state.LastSurface, Is.EqualTo(wall));
            Assert.That(SComp<ProjectileComponent>(bullet).Shooter, Is.EqualTo(shooter));
            var velocity = SComp<PhysicsComponent>(bullet).LinearVelocity;
            Assert.That(velocity.X, Is.Positive);
            Assert.That(velocity.Y, Is.Positive);
            Assert.That(velocity.Length(), Is.EqualTo(10).Within(0.01));
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var copy = CEntMan.GetEntity(bulletNet);
            var state = CEntMan.GetComponent<CMURicochetProjectileComponent>(copy);
            Assert.That(state.EligibleAtLaunch, Is.True);
            Assert.That(state.Remaining, Is.Zero);
            Assert.That(CEntMan.GetComponent<PhysicsComponent>(copy).LinearVelocity.Y, Is.Positive);
        });
    }

    [Test]
    public async Task RicochetUsesDistanceButNotPenetrationAndCanHitNextPanel()
    {
        var map = await Pair.CreateTestMap();
        EntityUid bullet = default;
        EntityUid second = default;
        await Server.WaitAssertion(() =>
        {
            SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            second = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords.Offset(new Vector2(3, 1.5f)));
            bullet = SSpawnAtPosition("CMUTestPenetratingRicochet", map.GridCoords.Offset(new Vector2(-1.5f, 1.15f)));
            Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f),
                Vector2.Zero, null, speed: 10);
        });

        await Pair.RunSeconds(0.27f);
        await Server.WaitAssertion(() =>
        {
            var piercing = SComp<RMCPenetratingProjectileComponent>(bullet);
            var bounce = SComp<CMURicochetProjectileComponent>(bullet);
            Assert.That(bounce.Travelled, Is.InRange(1f, 2.2f));
            Assert.That(piercing.Range, Is.EqualTo(32f - bounce.Travelled).Within(0.001f));
            Assert.That(piercing.HitTargetIds, Is.Empty);
            Assert.That(SComp<ProjectileComponent>(bullet).Damage.GetTotal().Float(), Is.EqualTo(7f));
        });
        await Pair.RunSeconds(0.35f);
        await Server.WaitAssertion(() =>
        {
            var hits = SComp<RMCPenetratingProjectileComponent>(bullet).HitTargetIds;
            Assert.That(hits, Is.EqualTo(new[] { SEntMan.GetNetEntity(second).Id }));
        });
    }

    [Test]
    public async Task PredictedContactResolvesSingleSolidFixture()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var panel = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            var bullet = SSpawnAtPosition("CMUTestRicochetBullet", map.GridCoords.Offset(new Vector2(0, 0.55f)));
            Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f), Vector2.Zero, null);
            var projectile = SComp<ProjectileComponent>(bullet);
            var body = SComp<PhysicsComponent>(bullet);
            Server.System<SharedProjectileSystem>().ProjectileCollide((bullet, projectile, body), panel, true);
            Assert.That(projectile.ProjectileSpent, Is.False);
            Assert.That(body.LinearVelocity.Y, Is.Positive);
            Assert.That(SComp<CMURicochetProjectileComponent>(bullet).Remaining, Is.Zero);
        });
    }

    [Test]
    public async Task RepeatedBouncesHalveDamageAndPiercingAndPlayOneSoundEach()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var lower = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            var upper = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords.Offset(new Vector2(0, 1.1f)));
            var bullet = SSpawnAtPosition("BulletRifle10x24mmAP", map.GridCoords.Offset(new Vector2(0, 0.55f)));
            var bounce = SComp<CMURicochetProjectileComponent>(bullet);
            Assert.That(bounce.Chance, Is.EqualTo(0.35f));
            Assert.That(bounce.MaxAngle, Is.EqualTo(30f));
            bounce.Chance = 1f;
            var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(-2, 0)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, shooter);
            Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f), Vector2.Zero, null, shooter);
            var projectile = SComp<ProjectileComponent>(bullet);
            var body = SComp<PhysicsComponent>(bullet);
            var system = Server.System<SharedProjectileSystem>();
            var sounds = CountSounds();
            foreach (var (panel, damage, piercing) in new[] { (lower, 15f, 20), (upper, 7.5f, 10), (lower, 3.75f, 5) })
            {
                system.ProjectileCollide((bullet, projectile, body), panel);
                var ev = new CMGetArmorPiercingEvent(panel);
                SEntMan.EventBus.RaiseLocalEvent(bullet, ref ev);
                Assert.That(ev.Piercing, Is.EqualTo(piercing));
                Assert.That(projectile.Damage.GetTotal().Float(), Is.EqualTo(damage));
                Assert.That(CountSounds(), Is.EqualTo(++sounds));
            }
        });
    }

    private int CountSounds()
    {
        var count = 0;
        var audio = SEntMan.EntityQueryEnumerator<AudioComponent>();
        while (audio.MoveNext(out _, out var sound))
        {
            string path = sound.FileName;
            if (path.StartsWith("/Audio/Weapons/Guns/Hits/ric", StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    [Test]
    public async Task SameTickImpactsRollPerBulletAndOnlySuccessConsumesABounce()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var panel = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            var position = map.GridCoords.Offset(new Vector2(0, 0.55f));
            var eligible = 0;
            var hits = 0;
            var system = Server.System<SharedProjectileSystem>();
            const int shots = 192;
            for (var i = 0; i < shots; i++)
            {
                var bullet = SSpawnAtPosition("CMUTestRicochetBullet", position);
                var state = SComp<CMURicochetProjectileComponent>(bullet);
                state.Chance = 0.35f;
                state.Sound = null;
                Server.System<SharedGunSystem>().ShootProjectile(bullet, new Vector2(1, -0.3f), Vector2.Zero, null);
                if (state.EligibleAtLaunch)
                    eligible++;
                else
                    state.Chance = 1f; // A failed launch must stay ineligible even with a guaranteed contact roll.
                var projectile = SComp<ProjectileComponent>(bullet);
                var body = SComp<PhysicsComponent>(bullet);
                system.ProjectileCollide((bullet, projectile, body), panel);
                var reflected = body.LinearVelocity.Y > 0;
                if (reflected)
                {
                    Assert.That(state.EligibleAtLaunch, Is.True);
                    hits++;
                }
                Assert.That(state.Remaining, Is.EqualTo(reflected ? 0 : 1));
                Assert.That(projectile.ProjectileSpent, Is.EqualTo(!reflected));
                Assert.That(projectile.Damage.GetTotal().Float(), Is.EqualTo(reflected ? 7f : 14f));
                SEntMan.DeleteEntity(bullet);
            }

            Assert.That(eligible, Is.InRange(2, shots - 1));
            Assert.That(hits, Is.InRange(1, eligible - 1));
        });
    }

    [TestCase(false, true, false, false, 1f)]
    [TestCase(true, true, false, false, 0f)]
    [TestCase(true, false, false, false, 1f)]
    [TestCase(true, true, true, false, 1f)]
    [TestCase(true, true, false, true, 1f)]
    public async Task NormalImpactsDoNotBounce(bool enabled, bool surface, bool headOn, bool exhausted, float chance)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var wall = SSpawnAtPosition("CMUTestRicochetPanel", map.GridCoords);
            if (!surface)
                SEntMan.RemoveComponent<CMURicochetSurfaceComponent>(wall);
            var bullet = SSpawnAtPosition(enabled ? "CMUTestRicochetBullet" : "BulletRifle10x24mm",
                map.GridCoords.Offset(new Vector2(0, 0.55f)));
            if (enabled)
                SComp<CMURicochetProjectileComponent>(bullet).Chance = chance;
            if (exhausted)
                SComp<CMURicochetProjectileComponent>(bullet).Remaining = 0;
            var direction = headOn ? -Vector2.UnitY : new Vector2(1, -0.3f);
            Server.System<SharedGunSystem>().ShootProjectile(bullet, direction, Vector2.Zero, null);
            var projectile = SComp<ProjectileComponent>(bullet);
            var body = SComp<PhysicsComponent>(bullet);
            var damage = projectile.Damage.GetTotal();
            Server.System<SharedProjectileSystem>().ProjectileCollide((bullet, projectile, body), wall);
            Assert.That(projectile.Damage.GetTotal(), Is.EqualTo(damage));
            Assert.That(projectile.ProjectileSpent, Is.True);
            Assert.That(body.LinearVelocity.Y, Is.Negative);
        });
    }
}
