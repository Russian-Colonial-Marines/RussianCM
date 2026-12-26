using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Weapons.Shields;
using Content.Shared.Damage.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.CMU14.Weapons;

[TestFixture, NonParallelizable]
public sealed class RuMCBallisticShieldTest : GameTest
{
    private EntityUid _user;
    private EntityUid _shield;
    private float _baseSpeed;

    private async Task Equip(bool heavy)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            _user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            _baseSpeed = Speed();
            _shield = SSpawnAtPosition(heavy ? "RuMCBallisticShieldHeavy" : "RuMCBallisticShieldLight", map.GridCoords);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_user, _shield), Is.True);
            Use();
        });
    }

    private void Use()
    {
        var use = new UseInHandEvent(_user);
        SEntMan.EventBus.RaiseLocalEvent(_shield, use);
        Assert.That(use.Handled, Is.True);
    }

    private float Speed()
    {
        var ev = new RefreshMovementSpeedModifiersEvent();
        SEntMan.EventBus.RaiseLocalEvent(_user, ev);
        return ev.SprintSpeedModifier;
    }

    private float Damage(EntityUid uid) => Server.System<DamageableSystem>().GetTotalDamage(uid).Float();

    private void Fire(float degrees, float damage = 40, bool bounce = false)
    {
        var forward = Server.System<SharedTransformSystem>().GetWorldRotation(_user).ToWorldVec();
        var direction = Angle.FromDegrees(degrees).RotateVec(-forward);
        var bullet = SSpawnAtPosition(bounce ? "BulletRifle10x24mmAP" : "BulletRifle10x24mm",
            SComp<TransformComponent>(_user).Coordinates);
        if (bounce)
            SComp<CMURicochetProjectileComponent>(bullet).Chance = 1f;
        Server.System<SharedGunSystem>().ShootProjectile(bullet, direction, Vector2.Zero, null);
        var projectile = SComp<ProjectileComponent>(bullet);
        projectile.Damage *= damage / projectile.Damage.GetTotal().Float();
        var body = SComp<PhysicsComponent>(bullet);
        Server.System<SharedProjectileSystem>().ProjectileCollide((bullet, projectile, body), _user);
        if (bounce)
        {
            Assert.That(Vector2.Dot(forward, body.LinearVelocity), Is.Positive);
            Assert.That(projectile.ProjectileSpent, Is.False);
            Assert.That(projectile.Damage.GetTotal().Float(), Is.EqualTo(damage / 2).Within(0.1));
        }
        else
            Assert.That(projectile.ProjectileSpent, Is.True);
        SEntMan.DeleteEntity(bullet);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RaiseBlockAndLower(bool heavy)
    {
        await Equip(heavy);
        await Pair.RunSeconds(heavy ? 2f : 0.6f);
        var speed = 0f;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.False);
            speed = Speed();
            Assert.That(speed, Is.EqualTo(_baseSpeed * (heavy ? 0.85f : 1f)).Within(0.001f));
            Assert.That(Server.System<SharedHandsSystem>().CountFreeHands(_user), Is.EqualTo(heavy ? 0 : 1));
        });
        await Pair.RunSeconds(heavy ? 1.2f : 0.6f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.True);
            Assert.That(Speed(), Is.EqualTo(_baseSpeed * (heavy ? 0.65f : 0.9f)).Within(0.001f));
            if (!heavy)
                Server.System<SharedHandsSystem>().SwapHands(_user);
            Fire(0, 10);
            Fire(0, heavy ? 35 : 20);
            Assert.That(Damage(_shield), Is.Zero);
            Fire(65, bounce: true);
            Assert.That(Damage(_shield), Is.Zero);
            Fire(-45);
            Assert.That(Damage(_user), Is.Zero);
            Assert.That(Damage(_shield), Is.EqualTo(heavy ? 5 : 20).Within(0.1));
            if (!heavy)
                Server.System<SharedHandsSystem>().SwapHands(_user);
            Use();
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.False);
            Assert.That(Speed(), Is.EqualTo(speed));
            Fire(0);
            Assert.That(Damage(_user), Is.Positive);
        });
    }

    [TestCase(90)]
    [TestCase(180)]
    public async Task ExposedDirections(int angle)
    {
        await Equip(true);
        await Pair.RunSeconds(3.2f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.True);
            Fire(angle);
            Assert.That(Damage(_user), Is.Positive);
            Assert.That(Damage(_shield), Is.Zero);
        });
    }

    [Test]
    public async Task FrontalHitThroughPhysics()
    {
        await Equip(false);
        await Pair.RunSeconds(3.2f);
        EntityUid bullet = default;
        await Server.WaitAssertion(() =>
        {
            var origin = SComp<TransformComponent>(_user).Coordinates;
            var forward = Server.System<SharedTransformSystem>().GetWorldRotation(_user).ToWorldVec();
            var shooter = SSpawnAtPosition("CMMobHuman", origin.Offset(forward * 3));
            bullet = SSpawnAtPosition("BulletRifle10x24mm", origin.Offset(forward * 2));
            Server.System<SharedGunSystem>().ShootProjectile(bullet, -forward, Vector2.Zero, null, shooter, 10);
        });
        await Pair.RunSeconds(0.35f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(bullet), Is.False);
            Assert.That(Damage(_user), Is.Zero);
            Assert.That(Damage(_shield), Is.EqualTo(20).Within(0.1));
        });
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public async Task FireFromBehindThroughFormation(bool heavy, bool walking)
    {
        await Equip(heavy);
        await Pair.RunSeconds(3.2f);
        EntityUid bullet = default;
        await Server.WaitAssertion(() =>
        {
            var origin = SComp<TransformComponent>(_user).Coordinates;
            var forward = Server.System<SharedTransformSystem>().GetWorldRotation(_user).ToWorldVec();
            var shooter = SSpawnAtPosition("CMMobHuman", origin.Offset(-forward * 3));
            var movement = Server.System<SharedMoverController>();
            var mover = SComp<InputMoverComponent>(shooter);
            movement.SetSprinting((shooter, mover), 0, walking);
            Assert.That(mover.Sprinting, Is.EqualTo(!walking));
            bullet = SSpawnAtPosition("BulletRifle10x24mm", origin.Offset(-forward * 2));
            Server.System<SharedGunSystem>().ShootProjectile(bullet, forward, Vector2.Zero, null, shooter, 10);
            // Only the shooter's mode at launch matters, even when it changes in flight.
            movement.SetSprinting((shooter, mover), 1, !walking);
            Assert.That(mover.Sprinting, Is.EqualTo(walking));
        });
        await Pair.RunSeconds(0.35f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(_shield), Is.Zero);
            if (!walking)
            {
                Assert.That(Damage(_user), Is.Positive);
                Assert.That(SEntMan.EntityExists(bullet), Is.False);
                return;
            }
            Assert.That(Damage(_user), Is.Zero);
            Assert.That(SEntMan.EntityExists(bullet), Is.True);
            var transform = Server.System<SharedTransformSystem>();
            var offset = transform.GetWorldPosition(bullet) - transform.GetWorldPosition(_user);
            Assert.That(Vector2.Dot(offset, transform.GetWorldRotation(_user).ToWorldVec()), Is.Positive);
            Assert.That(SComp<ProjectileComponent>(bullet).Damage.GetTotal().Float(), Is.EqualTo(40));
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task BrokenShieldCanBeWelded(bool heavy)
    {
        await Equip(heavy);
        await Pair.RunSeconds(3.2f);
        await Server.WaitAssertion(() =>
        {
            Fire(0, heavy ? 635 : 200);
            Assert.That(Damage(_user), Is.Zero);
        });
        await Pair.RunSeconds(0.2f);
        await Server.WaitAssertion(() =>
        {
            var shield = SComp<RuMCBallisticShieldComponent>(_shield);
            Assert.That(shield.Broken, Is.True);
            Assert.That(shield.Raised, Is.False);
            Use();
            Assert.That(shield.Raising, Is.Null);
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.CountFreeHands(_user), Is.EqualTo(1));
            Fire(0);
            Assert.That(Damage(_user), Is.Positive);
            Assert.That(hands.TryDrop(_user, _shield), Is.True);
            var origin = SComp<TransformComponent>(_shield).Coordinates;
            var engineer = SSpawnAtPosition("CMMobHuman", origin.Offset(Vector2.UnitX));
            var welder = SSpawnAtPosition("CMWelder", origin);
            Assert.That(hands.TryPickupAnyHand(engineer, welder), Is.True);
            Assert.That(Server.System<ItemToggleSystem>().TryActivate(welder, engineer), Is.True);
            var use = new InteractUsingEvent(engineer, welder, _shield, origin);
            SEntMan.EventBus.RaiseLocalEvent(_shield, use);
            Assert.That(use.Handled, Is.True);
        });
        await Pair.RunSeconds(heavy ? 20f : 8f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(_shield), Is.Zero);
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Broken, Is.False);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_user, _shield), Is.True);
            Use();
        });
        await Pair.RunSeconds(3.2f);
        await Server.WaitAssertion(() =>
        {
            var shield = SComp<RuMCBallisticShieldComponent>(_shield);
            Assert.That(shield.Raised, Is.True);
            Fire(0, heavy ? 635 : 200);
            Assert.That(shield.Broken, Is.True);
        });
    }

    [Test]
    public async Task DroppingCancelsRaise()
    {
        await Equip(true);
        await Pair.RunSeconds(1f);
        await Server.WaitAssertion(() => Assert.That(Server.System<SharedHandsSystem>().TryDrop(_user, _shield), Is.True));
        await Pair.RunSeconds(3f);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.False);
            Assert.That(Server.System<SharedHandsSystem>().CountFreeHands(_user), Is.EqualTo(2));
            Assert.That(Speed(), Is.EqualTo(_baseSpeed).Within(0.001f));
        });
    }
}
