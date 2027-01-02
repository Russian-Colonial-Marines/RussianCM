using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Emplacements;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.IntegrationTests._RuMC14.Weapons;

[TestFixture, NonParallelizable]
public sealed class RuMCBeltReloadTest : GameTest
{
    [Test]
    public async Task WrongBeltDoesNotStartReload()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mount = SSpawnAtPosition("RMCM2CMount", map.GridCoords);
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var belt = SSpawnAtPosition("RuMCMagazineUTES-C", map.GridCoords);
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(user, belt));
            var ev = new InteractUsingEvent(user, belt, mount, map.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(mount, ev);
            Assert.That(SComp<DoAfterComponent>(user).DoAfters.Values.Any(a => a.Args.Event is CMUBeltReloadDoAfterEvent), Is.False);
            Assert.That(hands.IsHolding(user, belt));
        });
    }

    [TestCase("RMCM2CMount", "RMCMagazineM2C", false)]
    [TestCase("RuMCUTES-CMount", "RuMCMagazineUTES-CTracter", false)]
    [TestCase("RMCMachineGunM2C", "AU14MagazineM2CTracter", false)]
    [TestCase("RuMCMachineGunUTES-C", "RuMCMagazineUTES-C", true)]
    [TestCase("CMUM2CDoorGunDropship", "RMCMagazineM2C", false)]
    [TestCase("CMUM2CDoorGunDropship", "AU14MagazineM2CTracter", true)]
    public async Task LoadBelt(string targetId, string beltId, bool interrupt)
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default, belt = default, gun = default;
        EntityUid? old = null;
        DoAfter action = default!;
        var rate = 0;

        EntityUid? Loaded()
        {
            Assert.That(Server.System<ItemSlotsSystem>().TryGetSlot(gun, "gun_magazine", out var slot));
            return slot!.Item;
        }

        await Server.WaitAssertion(() =>
        {
            rate = Server.ResolveDependency<IGameTiming>().TickRate;
            var target = SSpawnAtPosition(targetId, map.GridCoords);
            gun = SEntMan.TryGetComponent<WeaponMountComponent>(target, out var mount)
                ? mount.MountedEntity!.Value
                : target;
            old = Loaded();
            if (targetId == "CMUM2CDoorGunDropship")
                Assert.That(old, Is.Not.Null);

            var coords = SComp<TransformComponent>(target).Coordinates;
            // Stand clear of the tripod collision box on the single plating tile.
            user = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0.92f)));
            belt = SSpawnAtPosition(beltId, SComp<TransformComponent>(user).Coordinates);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(user, belt));
            var ev = new InteractUsingEvent(user, belt, target, coords);
            SEntMan.EventBus.RaiseLocalEvent(target, ev);
            Assert.That(ev.Handled, Is.True);
            action = SComp<DoAfterComponent>(user).DoAfters.Values.Single(a => a.Args.Event is CMUBeltReloadDoAfterEvent);
            Assert.That(action.Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(3)));
            Assert.That(Loaded(), Is.EqualTo(old));
        });

        await Server.WaitRunTicks(rate * 2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Cancelled, Is.False, $"Cancelled at {action.CancelledTime - action.StartTime}, user at {SComp<TransformComponent>(user).Coordinates}");
            Assert.That(Loaded(), Is.EqualTo(old));
            var hands = Server.System<SharedHandsSystem>();
            Assert.That(hands.IsHolding(user, belt));
            if (interrupt)
                Assert.That(hands.TryDrop(user, belt));
        });

        await Server.WaitRunTicks(rate + 5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(action.Cancelled, Is.EqualTo(interrupt));
            if (!interrupt)
                Assert.That(action.Args.Event.Handled, Is.True, $"Completed: {action.Completed}");
            Assert.That(Loaded(), Is.EqualTo(interrupt ? old : belt));
            if (!interrupt && old is { } replaced)
                Assert.That(Server.System<SharedHandsSystem>().IsHolding(user, replaced));
        });
    }
}
