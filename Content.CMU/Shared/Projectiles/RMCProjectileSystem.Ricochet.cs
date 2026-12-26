using Content.Shared._RMC14.Projectiles.Penetration;
using Content.Shared.Projectiles;

namespace Content.Shared._RMC14.Projectiles;

public sealed partial class RMCProjectileSystem
{
    public void RuMCApplyShieldFalloff(EntityUid uid, ref ProjectileHitEvent hit)
    {
        if (TryComp<RMCProjectileDamageFalloffComponent>(uid, out var falloff))
            OnFalloffProjectileHit((uid, falloff), ref hit);
    }

    public void CMUContinueAfterRicochet(EntityUid uid, CMURicochetProjectileComponent bounce)
    {
        var here = _transform.GetMoverCoordinates(uid);
        if (TryComp<ProjectileMaxRangeComponent>(uid, out var range) &&
            range.Origin is { } origin && origin.TryDistance(EntityManager, _transform, here, out var leg))
        {
            range.Max = MathF.Max(0, range.Max - leg);
            range.Origin = here;
            Dirty(uid, range);
        }

        if (TryComp<RMCPenetratingProjectileComponent>(uid, out var piercing) &&
            piercing.ShotFrom is { } start && start.TryDistance(EntityManager, _transform, here, out var used))
        {
            piercing.Range -= used;
            piercing.ShotFrom = here;
            Dirty(uid, piercing);
        }

        if (TryComp<RMCProjectileDamageFalloffComponent>(uid, out var falloff) &&
            falloff.ShotFrom is { } from && from.TryDistance(EntityManager, _transform, here, out var distance))
        {
            bounce.Travelled += distance;
            falloff.ShotFrom = here;
            Dirty(uid, falloff);
        }
    }
}
