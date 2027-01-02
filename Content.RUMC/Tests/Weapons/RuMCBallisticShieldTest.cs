using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Projectiles;
using Content.Shared.Blocking;
using Content.Shared.Blocking.Components;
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

namespace Content.IntegrationTests._RuMC14.Weapons;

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

    private void Fire(float degrees, float damage = 40, bool armorPiercing = false)
    {
        var forward = Server.System<SharedTransformSystem>().GetWorldRotation(_user).ToWorldVec();
        var direction = Angle.FromDegrees(degrees).RotateVec(-forward);
        var bullet = SSpawnAtPosition(armorPiercing ? "BulletRifle10x24mmAP" : "BulletRifle10x24mm",
            SComp<TransformComponent>(_user).Coordinates);
        Server.System<SharedGunSystem>().ShootProjectile(bullet, direction, Vector2.Zero, null);
        var projectile = SComp<ProjectileComponent>(bullet);
        projectile.Damage *= damage / projectile.Damage.GetTotal().Float();
        var body = SComp<PhysicsComponent>(bullet);
        Server.System<SharedProjectileSystem>().ProjectileCollide((bullet, projectile, body), _user);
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
            Fire(65, armorPiercing: true);
            Assert.That(Damage(_shield), Is.EqualTo(heavy ? 5 : 20).Within(0.1));
            Fire(-45);
            Assert.That(Damage(_user), Is.Zero);
            Assert.That(Damage(_shield), Is.EqualTo(heavy ? 10 : 40).Within(0.1));
            if (!heavy)
                Server.System<SharedHandsSystem>().SwapHands(_user);
            Use();
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.False);
            Assert.That(Speed(), Is.EqualTo(speed));
            Fire(0);
            Assert.That(Damage(_user), Is.Positive);
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyOneShieldCanFinishRaising(bool riotFirst)
    {
        await Equip(false);
        EntityUid riot = default;
        await Server.WaitAssertion(() =>
        {
            riot = SSpawnAtPosition("RiotShield", SComp<TransformComponent>(_user).Coordinates);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(_user, riot), Is.True);
            if (riotFirst)
                Assert.That(Server.System<BlockingSystem>().RaiseShield((riot, SComp<BlockingComponent>(riot)), _user), Is.True);
        });

        await Pair.RunSeconds(1.2f);
        await Server.WaitAssertion(() =>
        {
            var blocking = SComp<BlockingComponent>(riot);
            if (!riotFirst)
                Assert.That(Server.System<BlockingSystem>().RaiseShield((riot, blocking), _user), Is.False);
            Assert.That(blocking.IsRaised, Is.EqualTo(riotFirst));
            Assert.That(SComp<RuMCBallisticShieldComponent>(_shield).Raised, Is.EqualTo(!riotFirst));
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
            Server.System<RMCProjectileSystem>().SetProjectileAccuracy(bullet, 1000); // rule out a random miss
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
            Server.System<RMCProjectileSystem>().SetProjectileAccuracy(bullet, 1000); // rule out a random miss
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
