using System.Numerics;
using Content.Shared._RMC14.Weapons.Ranged;
using Content.Shared.CMU14.Particles;
using Content.Shared.CMU14.Weapons.Shields;
using Content.Shared.Hands.Components;
using Robust.Shared.Audio;
using Robust.Shared.Physics.Components;

namespace Content.Shared.Projectiles;

public abstract partial class SharedProjectileSystem
{
    private static readonly SoundSpecifier ShieldImpact = new SoundCollectionSpecifier("MetalBulletImpact");

    // Skip contact altogether so a shot through the formation retains its range and penetration.
    // Direct and lag-compensated hits also call this because they bypass PreventCollideEvent.
    private bool RuMCClearsShield(EntityUid uid, ProjectileComponent bullet, EntityUid target, PhysicsComponent? body = null)
    {
        if (!bullet.RuMCFiredWalking || bullet.Shooter is not { } shooter || shooter == target ||
            !TryComp<HandsComponent>(target, out var hands))
            return false;

        foreach (var item in _hands.EnumerateHeld((target, hands)))
        {
            if (!TryComp<RuMCBallisticShieldComponent>(item, out var shield) || !shield.Raised || shield.Broken)
                continue;

            if (!Exists(shooter) || TryComp<CMURicochetProjectileComponent>(uid, out var bounce) && bounce.LastSurface != null)
                return false;

            var (position, rotation) = _transform.GetWorldPositionRotation(target);
            var forward = rotation.ToWorldVec();
            var behind = position - _transform.GetWorldPosition(shooter);
            var velocity = _physics.GetMapLinearVelocity(uid, body);
            var limit = MathF.Cos(shield.Arc * MathF.PI / 360f);
            if (Vector2.Dot(behind, forward) > behind.Length() * limit &&
                Vector2.Dot(velocity, forward) > velocity.Length() * limit)
                return true;
        }
        return false;
    }

    private bool TryRuMCShield(Entity<ProjectileComponent, PhysicsComponent> projectile, EntityUid target)
    {
        var (uid, bullet, body) = projectile;
        if (!TryComp<HandsComponent>(target, out var hands) || !HasComp<RMCBulletComponent>(uid))
            return false;

        foreach (var item in _hands.EnumerateHeld((target, hands)))
        {
            if (!TryComp<RuMCBallisticShieldComponent>(item, out var shield) || !shield.Raised || shield.Broken || TerminatingOrDeleted(item))
                continue;

            var velocity = _physics.GetMapLinearVelocity(uid, body);
            var speed = velocity.Length();
            if (speed < 0.001f)
                return false;

            var normal = _transform.GetWorldRotation(target).ToWorldVec();
            var incidence = -Vector2.Dot(velocity, normal) / speed;
            if (incidence <= 0 || incidence < MathF.Cos(shield.Arc * MathF.PI / 360f))
                continue;

            // The holder is the physical contact for penetrating rounds.
            if (TryComp<CMURicochetProjectileComponent>(uid, out var bounce) &&
                CanRicochet(uid, target, bounce) &&
                incidence <= MathF.Sin(bounce.MaxAngle * MathF.PI / 180f))
                return ApplyRicochet(projectile, target, bounce, velocity, Vector2.Reflect(velocity, normal));

            bullet.ProjectileSpent = true;
            Dirty(uid, bullet);
            if (_net.IsServer)
            {
                var before = new BeforeProjectileHitEvent(bullet.Damage, item, bullet.Shooter);
                RaiseLocalEvent(uid, ref before);
                var hit = new ProjectileHitEvent(before.Damage * _damageableSystem.UniversalProjectileDamageModifier,
                    target, bullet.Shooter);
                _cmuProjectiles.RuMCApplyShieldFalloff(uid, ref hit);
                var damage = hit.Damage.GetTotal();
                if (damage > 0 && damage > shield.Threshold)
                {
                    var wear = hit.Damage * ((damage - shield.Threshold).Float() / damage.Float());
                    _damageableSystem.TryChangeDamage(item, wear, origin: bullet.Shooter, tool: uid);
                }

                _audio.PlayPvs(ShieldImpact, _transform.GetMoverCoordinates(uid));
                EntityManager.System<CMUParticleEffectSystem>().PlayImpact(
                    new CMUImpactParticles(_transform.GetMapCoordinates(uid), normal.ToAngle(),
                        null, null, 1f, Surface: CMUImpactSurface.Metal));
            }

            // Even penetrating rounds stop here. Do not run living-target hit or penetration handlers.
            if (_net.IsServer || IsClientSide(uid))
                QueueDel(uid);
            return true;
        }

        return false;
    }
}
