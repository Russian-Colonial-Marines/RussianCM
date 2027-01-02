using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Explosion;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Clothing;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests._RuMC14.Clothing;

[TestFixture, NonParallelizable]
public sealed class RuMCHeadgearKnockoffTest : GameTest
{
    [TestCase("RuMCHeadBeretVDV", BodyPartType.Head, true)]
    [TestCase("RuMCUPPNavalInfantryHeavyHelmet", BodyPartType.Head, true)]
    [TestCase("RuMCUPPHeavyHelmet", BodyPartType.Head, false)]
    [TestCase("RuMCHeadBeretVDV", BodyPartType.Torso, false)]
    public async Task Bullet(string id, BodyPartType part, bool falls)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inv = Server.System<InventorySystem>();
            var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var hat = SSpawnAtPosition(id, map.GridCoords);
            var config = SEntMan.EnsureComponent<RuMCHeadgearKnockoffComponent>(hat);
            config.HeadshotChance = 1;
            config.ExplosionChance = 0;
            Assert.That(inv.TryEquip(wearer, hat, "head", silent: true, force: true), Is.True);
            var bullet = SSpawnAtPosition("RMCBaseBullet", map.GridCoords);
            var hit = new DamageSpecifier();
            hit.DamageDict["Piercing"] = 40;
            Server.System<SharedHitLocationSystem>().SetForcedHit(wearer, part);
            var result = Server.System<DamageableSystem>().TryChangeDamage(wearer, hit,
                tool: bullet, impact: DamageImpact.ForProjectile(hit));
            Assert.That(result?.GetTotal().Float(), Is.GreaterThan(0f));
            Assert.That(inv.TryGetSlotEntity(wearer, "head", out _), Is.EqualTo(!falls));
            Assert.That(SEntMan.EntityExists(hat), Is.True);
        });
    }

    [TestCase("RuMCHeadBeretVDV", 3f, 20, true)]
    [TestCase("RuMCHeadBeretVDV", 3.1f, 20, false)]
    [TestCase("RuMCHeadBeretVDV", 1f, 0, false)]
    [TestCase("RuMCUPPHeavyHelmet", 1f, 20, false)]
    public async Task Blast(string id, float range, int amount, bool falls)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inv = Server.System<InventorySystem>();
            var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var hat = SSpawnAtPosition(id, map.GridCoords);
            var config = SEntMan.EnsureComponent<RuMCHeadgearKnockoffComponent>(hat);
            config.HeadshotChance = 0;
            config.ExplosionChance = 1;
            Assert.That(inv.TryEquip(wearer, hat, "head", silent: true, force: true), Is.True);
            var pos = Server.System<SharedTransformSystem>().GetMapCoordinates(wearer);
            var center = new MapCoordinates(pos.Position + Vector2.UnitX * range, pos.MapId);
            var damage = new DamageSpecifier();
            damage.DamageDict["Blunt"] = amount;
            var ev = new ExplosionReceivedEvent("Default", center, damage);
            SEntMan.EventBus.RaiseLocalEvent(wearer, ref ev);
            Assert.That(inv.TryGetSlotEntity(wearer, "head", out _), Is.EqualTo(!falls));
        });
    }
}
