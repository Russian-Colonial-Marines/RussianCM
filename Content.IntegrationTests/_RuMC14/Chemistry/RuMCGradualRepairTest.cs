using Content.Shared._RuMC14.Chemistry;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.Chemistry;

[TestFixture]
public sealed class RuMCGradualRepairTest
{
    private static readonly ProtoId<RuMCGradualRepairPrototype> Settings = "RuMCRepairingContact";

    [Test]
    public async Task IntactBarricadeCannotStoreRepairForAFutureHit()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        var damage = pair.Server.System<DamageableSystem>();
        EntityUid barricade = default;
        FixedPoint2 afterHit = default;
        await pair.Server.WaitAssertion(() =>
        {
            barricade = entities.SpawnEntity("CMBarricadeMetal", map.GridCoords);
            pair.Server.System<RuMCGradualRepairSystem>().AddRepair(barricade, 2, 1, false);
            Assert.That(entities.HasComponent<RuMCGradualRepairComponent>(barricade), Is.False);
            damage.TryChangeDamage(barricade, new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } }, true);
            afterHit = damage.GetTotalDamage(barricade);
            Assert.That(afterHit, Is.GreaterThan(FixedPoint2.Zero));
        });
        await pair.RunSeconds(1.5f);
        await pair.Server.WaitAssertion(() => Assert.That(damage.GetTotalDamage(barricade), Is.EqualTo(afterHit)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RepeatedContactIsCappedAndDoesNotSpeedUpRepair()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var entities = pair.Server.EntMan;
        var damageable = pair.Server.System<DamageableSystem>();
        var settings = pair.Server.ProtoMan.Index(Settings);
        EntityUid barricade = default;
        FixedPoint2 before = default;

        await pair.Server.WaitAssertion(() =>
        {
            var repair = pair.Server.System<RuMCGradualRepairSystem>();
            barricade = entities.SpawnEntity("CMBarricadeMetal", map.GridCoords);
            damageable.TryChangeDamage(barricade, new DamageSpecifier { DamageDict = { ["Blunt"] = 30, ["Heat"] = 30 } }, true);
            before = damageable.GetTotalDamage(barricade);

            for (var i = 0; i < 5; i++)
                repair.AddRepair(barricade, 5, 10, false);

            Assert.That(entities.GetComponent<RuMCGradualRepairComponent>(barricade).Remaining, Is.EqualTo(settings.MaxRemaining));
        });

        await pair.RunSeconds(3.5f);

        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(damageable.GetTotalDamage(barricade), Is.EqualTo(before - settings.RepairPerInterval * 6),
                "three intervals repair brute and burn equally, regardless of repeated contact");

            damageable.TryChangeDamage(barricade, new DamageSpecifier { DamageDict = { ["Blunt"] = -30, ["Heat"] = -30 } }, true);
        });

        await pair.RunSeconds(1.5f);

        await pair.Server.WaitAssertion(() =>
            Assert.That(entities.HasComponent<RuMCGradualRepairComponent>(barricade), Is.False,
                "leftover repair is dropped at full health"));

        await pair.CleanReturnAsync();
    }
}
