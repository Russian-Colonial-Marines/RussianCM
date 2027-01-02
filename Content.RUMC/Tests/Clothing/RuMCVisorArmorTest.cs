using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Armor;
using Content.Shared.Body.Part;
using Content.Shared.Clothing.Components;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Clothing;

[TestFixture, NonParallelizable]
public sealed class RuMCVisorArmorTest : GameTest
{
    private CMGetArmorEvent Read(EntityUid entity, bool head = true)
    {
        var ev = new CMGetArmorEvent(SlotFlags.HEAD,
            TargetPart: head ? BodyPartType.Head : BodyPartType.Torso,
            TargetZone: head ? TargetBodyZone.Head : TargetBodyZone.Chest);
        SEntMan.EventBus.RaiseLocalEvent(entity, ref ev);
        return ev;
    }

    [TestCase("AU14Altyn")]
    [TestCase("AU14AltynCustom")]
    [TestCase("RuMCUPPNavalInfantryHeavyHelmet")]
    [TestCase("RuMCUPPNavalInfantryHeavyHelmet2")]
    [TestCase("CMUArmorHelmetPMCRiotSWAT", true)]
    [TestCase("RMCArmorHelmetM10CMBVisorSWAT", true)]
    public async Task ArmorFollowsVisor(string id, bool accessory = false)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var inv = Server.System<InventorySystem>();
            var toggle = Server.System<ItemToggleSystem>();
            var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var bare = Read(wearer);
            var helmet = SSpawnAtPosition(id, map.GridCoords);
            var shell = SComp<CMArmorComponent>(helmet);
            var visor = accessory
                ? SComp<StorageComponent>(helmet).Container.ContainedEntities.Single(e => SEntMan.HasComponent<RuMCVisorArmorComponent>(e))
                : helmet;
            Assert.That(inv.TryEquip(wearer, helmet, "head", silent: true, force: true), Is.True);
            var bullet = shell.Bullet;
            var melee = shell.Melee;
            Assert.That(toggle.IsActivated(visor), Is.True);
            var chest = Read(wearer, false);
            foreach (var lowered in new[] { true, false, true, false, true })
            {
                if (toggle.IsActivated(visor) != lowered)
                    Assert.That(toggle.TrySetActive(visor, lowered, wearer), Is.True);

                if (!accessory)
                    Assert.That(SComp<ClothingComponent>(helmet).EquippedPrefix == "on", Is.EqualTo(lowered));
                var expectedBullet = bullet + (lowered ? accessory ? 5 : 10 : 0);
                var expectedMelee = melee + (lowered ? accessory ? 10 : 5 : 0);
                var worn = Read(wearer);
                Assert.That(worn.Bullet, Is.EqualTo(bare.Bullet + expectedBullet));
                Assert.That(worn.Melee, Is.EqualTo(bare.Melee + expectedMelee));
                Assert.That(Read(helmet).Bullet, Is.EqualTo(expectedBullet));
                Assert.That(Read(wearer, false).Bullet, Is.EqualTo(chest.Bullet));
            }

            Assert.That(inv.TryUnequip(wearer, "head", true, true), Is.True);
            Assert.That(Read(wearer).Bullet, Is.EqualTo(bare.Bullet));
        });
    }

    [TestCase("AU14Altyn")]
    [TestCase("AU14AltynCustom")]
    [TestCase("RuMCUPPNavalInfantryHeavyHelmet")]
    [TestCase("RuMCUPPNavalInfantryHeavyHelmet2")]
    public async Task BuiltInVisorDoesNotMakeHelmetAnAccessory(string id)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var storage = Server.System<SharedStorageSystem>();
            var holder = SSpawnAtPosition("RMCArmorHelmetM10CMB", map.GridCoords);
            var helmet = SSpawnAtPosition(id, map.GridCoords);
            var visor = SSpawnAtPosition("RMCVisorSWAT", map.GridCoords);
            Assert.That(storage.CanInsert(holder, helmet, out _), Is.False);
            Assert.That(storage.CanInsert(holder, visor, out _), Is.True);
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task LoweredVisorReducesHeadDamage(bool ranged)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var tool = SSpawnAtPosition(ranged ? "RMCBaseBullet" : "Crowbar", map.GridCoords);
            var damage = Server.System<DamageableSystem>();
            var hit = new DamageSpecifier();
            hit.DamageDict[ranged ? "Piercing" : "Blunt"] = 40;
            var impact = ranged ? DamageImpact.ForProjectile(hit) : DamageImpact.ForMelee(hit);
            var inv = Server.System<InventorySystem>();
            var targeting = Server.System<SharedHitLocationSystem>();

            float Measure(bool lowered)
            {
                var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                var helmet = SSpawnAtPosition("RuMCUPPNavalInfantryHeavyHelmet", map.GridCoords);
                Assert.That(inv.TryEquip(wearer, helmet, "head", silent: true, force: true), Is.True);
                if (!lowered)
                    Assert.That(Server.System<ItemToggleSystem>().TryDeactivate(helmet, wearer), Is.True);
                targeting.SetForcedHit(wearer, BodyPartType.Head);
                var result = damage.TryChangeDamage(wearer, hit, tool: tool, impact: impact);
                Assert.That(result, Is.Not.Null);
                return result!.GetTotal().Float();
            }

            Assert.That(Measure(true), Is.LessThan(Measure(false)));
        });
    }
}
