using Content.Shared._RMC14.Damage;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._RuMC14.Chemistry;

public sealed partial class RuMCGradualRepairSystem : EntitySystem
{
    private static readonly ProtoId<DamageGroupPrototype> BruteGroup = "Brute";
    private static readonly ProtoId<DamageGroupPrototype> BurnGroup = "Burn";
    private static readonly ProtoId<DamageTypePrototype> StructuralType = "Structural";
    private static readonly ProtoId<RuMCGradualRepairPrototype> Settings = "RuMCRepairingContact";

    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedRMCDamageableSystem _rmcDamageable = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _timing = default!;

    /// <summary>
    /// Queues repair over time.
    /// </summary>
    public void AddRepair(EntityUid target, float level, FixedPoint2 quantity, bool structural)
    {
        if (_net.IsClient || !NeedsRepair(target, structural))
            return;

        var settings = ProtoMan.Index(Settings);
        var amount = (FixedPoint2) (level * settings.RepairPerUnit) * quantity;
        if (amount <= FixedPoint2.Zero)
            return;

        if (!EnsureComp<RuMCGradualRepairComponent>(target, out var repair))
            repair.NextRepair = _timing.CurTime + settings.Interval;

        repair.Remaining = FixedPoint2.Min(repair.Remaining + amount, settings.MaxRemaining);
        repair.Structural = structural;
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var settings = ProtoMan.Index(Settings);
        var time = _timing.CurTime;
        var query = EntityQueryEnumerator<RuMCGradualRepairComponent>();
        while (query.MoveNext(out var uid, out var repair))
        {
            if (time < repair.NextRepair)
                continue;

            repair.NextRepair += settings.Interval;

            var amount = FixedPoint2.Min(repair.Remaining, settings.RepairPerInterval);
            repair.Remaining -= amount;

            if (!TryRepair(uid, amount, repair.Structural) || repair.Remaining <= FixedPoint2.Zero ||
                !NeedsRepair(uid, repair.Structural))
                RemCompDeferred(uid, repair);
        }
    }

    // Contact repair cannot be banked on an intact target for the next attack.
    private bool NeedsRepair(EntityUid target, bool structural)
    {
        if (structural)
            return _damageable.GetAllDamage(target).DamageDict.TryGetValue(StructuralType, out var value) && value > 0;

        var groups = _damageable.GetDamagePerGroup(target);
        return groups.TryGetValue(BruteGroup, out var brute) && brute > 0 ||
               groups.TryGetValue(BurnGroup, out var burn) && burn > 0;
    }

    private bool TryRepair(EntityUid target, FixedPoint2 amount, bool structural)
    {
        var healing = new DamageSpecifier();
        if (structural)
        {
            healing.DamageDict[StructuralType] = -amount;
        }
        else
        {
            _rmcDamageable.DistributeHealingCached(target, BruteGroup, amount, healing);
            _rmcDamageable.DistributeHealingCached(target, BurnGroup, amount, healing);
        }

        var delta = _damageable.TryChangeDamage(target, healing, true, interruptsDoAfters: false);
        return delta != null && delta.GetTotal() < FixedPoint2.Zero;
    }
}
