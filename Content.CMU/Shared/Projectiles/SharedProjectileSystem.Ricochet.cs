using System.Numerics;
using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Projectiles;
using Content.Shared._RMC14.Random;
using Content.Shared._RMC14.Weapons.Ranged.Prediction;
using Content.Shared.CMU14.Particles;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Dynamics;

namespace Content.Shared.Projectiles;

public abstract partial class SharedProjectileSystem
{
    [Dependency] private RMCProjectileSystem _cmuProjectiles = default!;
    [Dependency] private CMArmorSystem _cmuArmor = default!;

    [SubscribeLocalEvent]
    private void OnCMURicochetShot(Entity<CMURicochetProjectileComponent> ent, ref ProjectileShotEvent args)
    {
        var bounce = ent.Comp;
        var eligible = bounce.Remaining > 0 && bounce.Chance > 0f &&
            (bounce.Chance >= 1f || new Xoroshiro64S(RicochetShotId(ent.Owner)).NextFloat() < bounce.Chance);
        if (bounce.EligibleAtLaunch == eligible)
            return;

        bounce.EligibleAtLaunch = eligible;
        Dirty(ent);
    }

    private bool TryCMURicochet(Entity<ProjectileComponent, PhysicsComponent> projectile,
        EntityUid target, Fixture? surface)
    {
        var (uid, _, body) = projectile;
        if (!TryComp<CMURicochetProjectileComponent>(uid, out var bounce) ||
            !bounce.EligibleAtLaunch ||
            !HasComp<CMURicochetSurfaceComponent>(target) ||
            !CanRicochet(uid, target, bounce))
            return false;

        // A predicted hit has no fixture ID. Only accept an unambiguous solid shape.
        if (surface == null && TryComp<FixturesComponent>(target, out var fixtures))
        {
            foreach (var fixture in fixtures.Fixtures.Values)
            {
                if (!fixture.Hard)
                    continue;
                if (surface != null)
                    return false;
                surface = fixture;
            }
        }

        if (surface is not { Hard: true, Shape: PolygonShape polygon } ||
            !TryComp<FixturesComponent>(uid, out var bulletFixtures) ||
            !bulletFixtures.Fixtures.TryGetValue(ProjectileFixture, out var sensor) ||
            sensor.Shape is not PolygonShape shape)
            return false;

        var (position, rotation) = _transform.GetWorldPositionRotation(uid);
        var (center, facing) = _transform.GetWorldPositionRotation(target);
        var velocity = _physics.GetMapLinearVelocity(uid, body);
        var localVelocity = (-facing).RotateVec(velocity);
        var offset = (-facing).RotateVec(position - center);
        if (!TryEntryNormal(polygon, shape, offset, rotation - facing, localVelocity, out var normal))
            return false;

        var approach = -Vector2.Dot(localVelocity, normal);
        if (approach > localVelocity.Length() * MathF.Sin(bounce.MaxAngle * MathF.PI / 180f))
            return false;

        var reflected = facing.RotateVec(Vector2.Reflect(localVelocity, normal));
        return ApplyRicochet(projectile, target, bounce, velocity, reflected);
    }

    private bool CanRicochet(EntityUid uid, EntityUid target, CMURicochetProjectileComponent bounce)
    {
        return bounce.EligibleAtLaunch && bounce.Remaining > 0 && bounce.MaxAngle is > 0 and <= 90 &&
            (bounce.Chance >= 1f || bounce.Chance > 0f && PassesRicochetRoll(uid, target, bounce));
    }

    private bool ApplyRicochet(Entity<ProjectileComponent, PhysicsComponent> projectile, EntityUid target,
        CMURicochetProjectileComponent bounce, Vector2 velocity, Vector2 reflected)
    {
        var (uid, bullet, body) = projectile;
        PlayCMURicochetImpact(uid, bullet, reflected);
        _physics.SetLinearVelocity(uid, body.LinearVelocity + reflected - velocity, body: body);
        _transform.SetWorldRotationNoLerp(uid, reflected.ToWorldAngle() + bullet.Angle);
        bullet.Damage *= 0.5f;
        Dirty(uid, bullet);
        _cmuArmor.HalveRicochetPiercing(uid);
        bounce.Remaining--;
        bounce.LastSurface = target;
        _cmuProjectiles.CMUContinueAfterRicochet(uid, bounce);
        Dirty(uid, bounce);

        // Anchor the sound at impact, independent of the departing projectile.
        if (_net.IsServer && bounce.Sound != null)
            _audio.PlayPvs(bounce.Sound, _transform.GetMoverCoordinates(uid));

        // The original client hit report ends the predicted leg. Follow the authoritative copy.
        if (_net.IsServer && TryComp<PredictedProjectileServerComponent>(uid, out var predicted))
        {
            predicted.Hit = true;
            RemCompDeferred<PredictedProjectileServerComponent>(uid);
        }

        return true;
    }

    private void PlayCMURicochetImpact(EntityUid uid, ProjectileComponent bullet, Vector2 outgoing)
    {
        if (!_net.IsServer || bullet.ImpactEffect?.Id != "BulletImpactEffect" || outgoing.LengthSquared() <= 0.01f)
            return;

        EntityManager.System<CMUParticleEffectSystem>().PlayImpact(
            new CMUImpactParticles(_transform.GetMapCoordinates(uid), outgoing.ToAngle(),
                null, null, 1f, Surface: CMUImpactSurface.Ricochet));
    }

    private int RicochetShotId(EntityUid uid)
    {
        // The predicting client and server may reach the same contact on different ticks.
        // Use the shot identity shared by both copies, never the local tick or a global RNG.
        return TryComp<PredictedProjectileServerComponent>(uid, out var predicted)
            ? predicted.ClientId
            : HasComp<PredictedProjectileClientComponent>(uid) ? uid.Id : GetNetEntity(uid).Id;
    }

    private bool PassesRicochetRoll(EntityUid uid, EntityUid target, CMURicochetProjectileComponent bounce)
    {
        var seed = ((long) RicochetShotId(uid) << 32) | (uint) GetNetEntity(target).Id;
        var random = new Xoroshiro64S(unchecked(seed * 397 + bounce.Remaining));
        return random.NextFloat() < bounce.Chance;
    }

    // Soft fixtures have no contact manifold. Trace the leading edge backwards to
    // the most recently crossed face of the convex surface in its own coordinates.
    private static bool TryEntryNormal(PolygonShape wall, PolygonShape bullet, Vector2 offset,
        Angle relativeRotation, Vector2 velocity, out Vector2 normal)
    {
        normal = default;
        var nearest = float.PositiveInfinity;
        var ambiguous = false;
        for (var i = 0; i < wall.VertexCount; i++)
        {
            var n = wall.Normals[i];
            var speed = -Vector2.Dot(velocity, n);
            var axis = (-relativeRotation).RotateVec(n);
            var extent = float.PositiveInfinity;
            foreach (var vertex in bullet.Vertices)
                extent = MathF.Min(extent, Vector2.Dot(axis, vertex));

            var depth = Vector2.Dot(wall.Vertices[i] - offset, n) - extent + wall.Radius + bullet.Radius;
            if (depth < 0)
                return false;
            if (speed <= 0.0001f)
                continue;

            var time = depth / speed;
            if (MathF.Abs(time - nearest) < 0.00001f)
                ambiguous = true;
            else if (time < nearest)
            {
                nearest = time;
                normal = n;
                ambiguous = false;
            }
        }

        return !ambiguous && float.IsFinite(nearest);
    }
}
