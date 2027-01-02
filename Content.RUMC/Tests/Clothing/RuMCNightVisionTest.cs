using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.NightVision;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Clothing;

[TestFixture, NonParallelizable]
public sealed class RuMCNightVisionTest : GameTest
{
    [TestCase("RuMCUPPNightVisionRed")]
    [TestCase("RuMCUPPNightVisionBlue")]
    public async Task GogglesRunFiveMinutesAndRechargeLikeVisor(string id)
    {
        var map = await Pair.CreateTestMap();
        EntityUid goggles = default, visorCell = default;
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            goggles = SSpawnAtPosition(id, map.GridCoords);
            var visor = SSpawnAtPosition("RMCVisorNightVision", map.GridCoords);
            var cells = Server.System<PowerCellSystem>();
            Assert.That(cells.TryGetBatteryFromSlot(visor, out var cell));
            var battery = SComp<BatteryComponent>(goggles);
            Assert.That(battery.MaxCharge, Is.EqualTo(cell!.Value.Comp.MaxCharge));
            var power = Server.System<SharedBatterySystem>();
            Assert.That(power.GetCharge(goggles), Is.EqualTo(battery.MaxCharge));
            var inventory = Server.System<InventorySystem>();
            Assert.That(inventory.TryEquip(user, goggles, "eyes", true, true));
            Server.System<SharedNightVisionSystem>().EnableNightVisionItem((goggles, SComp<NightVisionItemComponent>(goggles)), user);
            Assert.That(battery.MaxCharge / -battery.ChargeRate, Is.EqualTo(300f).Within(0.01f));
            Assert.That(inventory.TryUnequip(user, "eyes", true, true));
            Assert.That(battery.ChargeRate, Is.Zero);

            power.SetCharge(goggles, 0);
            visorCell = cell.Value.Owner;
            power.SetCharge(visorCell, 0);
            var slots = Server.System<ItemSlotsSystem>();
            foreach (var item in new[] { goggles, visor })
            {
                var charger = SSpawnAtPosition("RMCRecharger", map.GridCoords);
                Assert.That(slots.TryInsert(charger, "charger_slot", item, null));
            }
        });

        // The charger's power receiver updates on the next simulation ticks.
        await Pair.RunSeconds(1f);
        await Server.WaitAssertion(() =>
        {
            var battery = SComp<BatteryComponent>(goggles);
            var reference = SComp<BatteryComponent>(visorCell);
            var power = Server.System<SharedBatterySystem>();
            Assert.That(reference.ChargeRate, Is.Positive, "Reference visor is not charging.");
            Assert.That(battery.ChargeRate, Is.EqualTo(reference.ChargeRate));
            Assert.That(power.GetCharge(goggles), Is.Positive);
            Assert.That(power.GetCharge(goggles), Is.EqualTo(power.GetCharge(visorCell)).Within(1f));
            Assert.That(battery.MaxCharge / battery.ChargeRate, Is.EqualTo(20f).Within(0.01f));
        });
    }

    [TestCase("RuMCUPPNightVisionRed")]
    [TestCase("RuMCUPPNightVisionBlue")]
    public async Task ClientReceivesCircularOpticsAndLosesThemOnUnequip(string id)
    {
        var map = await Pair.CreateTestMap();
        EntityUid user = default;
        NetEntity wearer = default;
        await Server.WaitAssertion(() =>
        {
            user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            wearer = SEntMan.GetNetEntity(user);
            var goggles = SSpawnAtPosition(id, map.GridCoords);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, goggles, "eyes", true, true));
            Server.System<SharedNightVisionSystem>().EnableNightVisionItem(
                (goggles, SComp<NightVisionItemComponent>(goggles)), user);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var vision = CComp<NightVisionComponent>(CEntMan.GetEntity(wearer));
            Assert.That(vision.Optics, Is.EqualTo(RuMCNightVisionOptics.Circular));
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<InventorySystem>().TryUnequip(user, "eyes", true, true));
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            if (CEntMan.TryGetComponent<NightVisionComponent>(CEntMan.GetEntity(wearer), out var vision))
                Assert.That(vision.Optics, Is.EqualTo(RuMCNightVisionOptics.Standard));
        });
    }
}
