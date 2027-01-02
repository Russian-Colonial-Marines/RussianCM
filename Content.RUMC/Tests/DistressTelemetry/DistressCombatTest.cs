using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Server._RuMC14.DistressTelemetry;
using Content.Server.Weapons.Ranged.Systems;
using Content.Shared._RMC14.Marines;
using Content.Shared.Stacks;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;

namespace Content.IntegrationTests._RuMC14.DistressTelemetry;

// CMU14: Distress Signal combat counters and server-side discharge boundary.
[TestFixture]
public sealed class DistressCombatTest
{
    [Test]
    public void ElapsedTimeStartsWithFirstHostileHitOfEachLife()
    {
        var combat = new DistressCombatLedger();
        var marine = new EntityUid(1);
        combat.GovforRevived(marine); // no observed death to reverse
        combat.Hit(marine, TimeSpan.FromSeconds(1.9), true, "Drone", 72, null);
        combat.Hit(marine, TimeSpan.FromSeconds(8), true, "Warrior", 323, null);
        combat.Death(marine, TimeSpan.FromSeconds(9.1), true);
        var first = combat.Freeze();
        combat.GovforRevived(marine);
        combat.GovforRevived(marine);
        Assert.That(combat.Freeze().GovforNetDeaths, Is.Zero);

        combat.Hit(marine, TimeSpan.FromSeconds(21), true, "Drone", 130, null);
        combat.Death(marine, TimeSpan.FromSeconds(21), true);
        combat.Death(new EntityUid(2), TimeSpan.FromSeconds(30), true);
        var last = combat.Freeze();
        Assert.That(first.GovforNetDeaths, Is.EqualTo(1));
        Assert.That(first.GovforReturns, Is.Zero);
        Assert.That(first.GovforTimeToDeathSeconds, Has.Count.EqualTo(1));
        Assert.That(first.CasteDealtCents["Drone"], Is.EqualTo(72));
        Assert.That(last.GovforReturns, Is.EqualTo(1));
        Assert.That(last.GovforNetDeaths, Is.EqualTo(2));
        Assert.That(last.GovforTimeToDeathSeconds, Has.Count.EqualTo(2));
        Assert.That(last.GovforTimeToDeathSeconds["7"], Is.EqualTo(1));
        Assert.That(last.GovforTimeToDeathSeconds["0"], Is.EqualTo(1));
        Assert.That(last.CasteDealtCents["Drone"], Is.EqualTo(202));
        Assert.That(last.CasteDealtCents["Warrior"], Is.EqualTo(323));
        Assert.That(last.WeaponDamageCents, Is.Empty);
    }

    [Test]
    public void EvolutionPreservesLifeButDamageUsesCasteAtImpact()
    {
        var combat = new DistressCombatLedger();
        var previous = new EntityUid(3);
        var current = new EntityUid(4);
        combat.Shot("Rifle", "AP");
        combat.Hit(previous, TimeSpan.FromSeconds(3), false, "Larva", 157, "Rifle");
        var checkpoint = combat.Freeze();
        combat.Evolve(previous, current);
        combat.Shot("Rifle", "Standard");
        combat.Hit(current, TimeSpan.FromSeconds(10), false, "Drone", 310, "Rifle");
        combat.Death(current, TimeSpan.FromSeconds(11), false);
        var last = combat.Freeze();
        Assert.That(checkpoint.WeaponDamageCents["Rifle"], Is.EqualTo(157));
        Assert.That(checkpoint.ShotsByWeapon["Rifle"], Is.EqualTo(1));
        Assert.That(checkpoint.XenoTimeToDeathSeconds, Is.Empty);
        Assert.That(last.ShotsByWeapon["Rifle"], Is.EqualTo(2));
        Assert.That(last.ShotsByAmmo["AP"], Is.EqualTo(1));
        Assert.That(last.ShotsByAmmo["Standard"], Is.EqualTo(1));
        Assert.That(last.WeaponDamageCents["Rifle"], Is.EqualTo(467));
        Assert.That(last.CasteTakenCents["Larva"], Is.EqualTo(157));
        Assert.That(last.CasteTakenCents["Drone"], Is.EqualTo(310));
        Assert.That(last.CasteDealtCents, Is.Empty);
        Assert.That(last.XenoTimeToDeathSeconds["8"], Is.EqualTo(1));
        Assert.That(last.GovforNetDeaths, Is.Zero);
    }
}

[TestFixture]
public sealed class DistressCombatGunTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task OneSignalPerFreshShellAndNoCollectionOutsideDistressSignal()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var telemetry = Server.System<DistressTelemetrySystem>();
            var probe = Server.System<DistressCombatProbeSystem>();
            var shooter = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<MarineComponent>(shooter).Faction = "govfor";
            const string weapon = "CMUWeaponRevolverLACNJudge";
            var gun = SSpawnAtPosition(weapon, map.GridCoords);
            var shell = SSpawnAtPosition("CMShellShotgunBuckshot1", map.GridCoords);
            Server.System<SharedStackSystem>().SetCount((shell, SComp<StackComponent>(shell)), 1);
            var ammo = SComp<CartridgeAmmoComponent>(shell);
            var before = probe.Shots;
            List<EntityUid>? Shoot() => Server.System<SharedGunSystem>().Shoot((gun, SComp<GunComponent>(gun)),
                [(shell, ammo)], map.GridCoords, map.GridCoords.Offset(Vector2.UnitX), out _, shooter);

            var pellets = Shoot();
            Assert.That(pellets, Has.Count.GreaterThan(1));
            Assert.That(telemetry.CombatWeapon(pellets![0]), Is.EqualTo(weapon));
            Assert.That(telemetry.CombatWeapon(null), Is.EqualTo("Unknown"));
            Assert.That(ammo.Spent, Is.True);
            Assert.That(Shoot(), Is.Empty);
            Assert.That(probe.Shots - before, Is.EqualTo(1));
            Assert.That(probe.Last, Is.EqualTo(new CMUAmmunitionDischargedEvent(shooter, gun, shell)));
            Assert.That(telemetry.FreezeCombat().ShotsByWeapon, Is.Empty);
        });
    }
}

public sealed class DistressCombatProbeSystem : EntitySystem
{
    internal int Shots;
    internal CMUAmmunitionDischargedEvent Last;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUAmmunitionDischargedEvent>(OnDischarge);
    }

    private void OnDischarge(ref CMUAmmunitionDischargedEvent ev)
    {
        Shots++;
        Last = ev;
    }
}
