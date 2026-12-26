using System.Numerics;
using Content.Client.CMU14.NightVision;
using Content.Client._RMC14.NightVision;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.NightVision;
using Content.Shared._RuMC14.BatteryDrain;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Clothing;

[TestFixture, NonParallelizable]
public sealed class RuMCUPPNightVisionTest : GameTest
{
    private static readonly ProtoId<ShaderPrototype> CircularShaderId = "RuMCCircularNightVision";
    private static readonly ProtoId<ShaderPrototype> MeterId = "RuMCNightVisionMeter";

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

    [TestCase("RuMCUPPNightVisionRed", CMUNightVisionOptics.Circular)]
    [TestCase("RuMCUPPNightVisionBlue", CMUNightVisionOptics.LifeOutline)]
    [TestCase("RMCGlassesSPPCommandoNightVision", CMUNightVisionOptics.Standard)]
    public async Task OpticsFollowToggle(string id, CMUNightVisionOptics mode)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var goggles = SSpawnAtPosition(id, map.GridCoords);
            Assert.That(Server.System<InventorySystem>().TryEquip(user, goggles, "eyes", true, true));
            var item = SComp<NightVisionItemComponent>(goggles);
            Assert.That(item.User, Is.Null);
            var system = Server.System<SharedNightVisionSystem>();
            system.EnableNightVisionItem((goggles, item), user);
            var vision = SComp<NightVisionComponent>(user);
            Assert.That(vision.Optics, Is.EqualTo(mode));
            Assert.That(vision.State, Is.Not.EqualTo(NightVisionState.Off));
            Assert.That(vision.Green, Is.True);
            Assert.That(vision.Overlay, Is.False);
            if (mode != CMUNightVisionOptics.Standard)
            {
                Assert.That(vision.NoiseStrength, Is.EqualTo(0.022f));
                Assert.That(vision.VignetteStrength, Is.EqualTo(0.94f));
            }
            if (mode == CMUNightVisionOptics.Circular)
                Assert.That(vision.Tint!.Value.R, Is.GreaterThan(vision.Tint.Value.B));
            if (mode == CMUNightVisionOptics.LifeOutline)
            {
                Assert.That(vision.Tint!.Value.B, Is.GreaterThan(vision.Tint.Value.R));
                Assert.That(SEntMan.HasComponent<BatteryComponent>(goggles), Is.True);
                Assert.That(SEntMan.HasComponent<PowerCellDrawComponent>(goggles), Is.True);
                Assert.That(SEntMan.HasComponent<RuMCBatteryDrainComponent>(goggles), Is.True);
                Assert.That(SEntMan.HasComponent<PowerCellSlotComponent>(goggles), Is.False);
            }
            system.DisableNightVisionItem((goggles, item), user);
            Assert.That(item.User, Is.Null);
        });
    }

    [TestCase("RuMCUPPNightVisionRed", CMUNightVisionOptics.Circular, 1.5f)]
    [TestCase("RuMCUPPNightVisionBlue", CMUNightVisionOptics.LifeOutline, 0.4f)]
    public async Task ClientReceivesCircularOpticsAndLosesThemOnUnequip(string id, CMUNightVisionOptics mode, float recovery)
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
            using var shader = Client.ResolveDependency<IPrototypeManager>()
                .Index(CircularShaderId).InstanceUnique();
            shader.SetParameter("preserve_channels", true);
            shader.SetParameter("preserve_channels", false);
            var vision = CComp<NightVisionComponent>(CEntMan.GetEntity(wearer));
            Assert.That(vision.Optics, Is.EqualTo(mode));
            Assert.That(Client.System<InventorySystem>().TryGetSlotEntity(CEntMan.GetEntity(wearer), "eyes", out var goggles));
            var effects = CComp<RuMCNightVisionEffectsComponent>(goggles!.Value);
            Assert.That(effects.RecoverySeconds, Is.EqualTo(recovery));
            Assert.That(effects.AttackSeconds, Is.LessThan(recovery));
            Assert.That(effects.MinGain, Is.LessThan(1f));
            Assert.That(effects.MaxGain, Is.GreaterThan(1f));
            Assert.That(effects.DarkNoiseMultiplier, Is.GreaterThan(1f));
            Assert.That(effects.BloomStrength, Is.Positive);
            shader.SetParameter("dark_noise", effects.DarkNoiseMultiplier);
            shader.SetParameter("bloom_strength", effects.BloomStrength);
            shader.SetParameter("bloom_threshold", effects.BloomThreshold);
            shader.SetParameter("bloom_radius", effects.BloomRadius);
            using var meter = Client.ResolveDependency<IPrototypeManager>().Index(MeterId).InstanceUnique();
            meter.SetParameter("limits", new Vector2(effects.MinGain, effects.MaxGain));
            foreach (var frequency in new[] { 10, 30 })
            {
                var attack = NightVisionFilterOverlay.Response(1f / frequency, effects.AttackSeconds);
                var release = NightVisionFilterOverlay.Response(1f / frequency, recovery);
                meter.SetParameter("response", new Vector2(attack, release));
                Assert.That(attack, Is.GreaterThan(release));
                Assert.That(MathF.Pow(1 - release, recovery * frequency), Is.EqualTo(0.05f).Within(0.001f));
            }
            shader.SetParameter("aspect", 16f / 9f);
            shader.SetParameter("noise_strength", vision.NoiseStrength);
            shader.SetParameter("vignette_strength", vision.VignetteStrength);
        });
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<InventorySystem>().TryUnequip(user, "eyes", true, true));
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            if (CEntMan.TryGetComponent<NightVisionComponent>(CEntMan.GetEntity(wearer), out var vision))
                Assert.That(vision.Optics, Is.EqualTo(CMUNightVisionOptics.Standard));
        });
    }

    [Test]
    public async Task LifeOutlineOnlyMarksVisibleLivingTargets()
    {
        var map = await Pair.CreateTestMap();
        NetEntity wearer = default, target = default, hidden = default;
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(-1, 0.5f)));
            Server.PlayerMan.SetAttachedEntity(ServerSession!, user);
            wearer = SEntMan.GetNetEntity(user);
            target = SEntMan.GetNetEntity(SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(-1, 2))));
            hidden = SEntMan.GetNetEntity(SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(2, 0.5f))));
            SSpawnAtPosition("CMWallMetal", map.GridCoords);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var user = CEntMan.GetEntity(wearer);
            var other = CEntMan.GetEntity(target);
            var behind = CEntMan.GetEntity(hidden);
            var outlines = Client.System<CMULifeOutlineSystem>();
            var sprites = Client.System<SpriteSystem>();
            var bounds = new Box2Rotated(new Box2(-5, -5, 5, 5), Angle.Zero);
            bool Highlighted(EntityUid uid) => sprites.TryGetPostShader(CComp<SpriteComponent>(uid), CMULifeOutlineSystem.ShaderKey, out _);
            outlines.Refresh(user, map.MapId, bounds);
            Assert.That(Highlighted(user), Is.False);
            Assert.That(Highlighted(behind), Is.False);
            Assert.That(Highlighted(other), Is.True);
            var mobs = Client.System<MobStateSystem>();
            mobs.ChangeMobState(other, MobState.Critical);
            outlines.Refresh(user, map.MapId, bounds);
            Assert.That(Highlighted(other), Is.True);
            mobs.ChangeMobState(other, MobState.Dead);
            outlines.Refresh(user, map.MapId, bounds);
            Assert.That(Highlighted(other), Is.False);
            mobs.ChangeMobState(other, MobState.Alive);
            outlines.Refresh(user, map.MapId, bounds);
            outlines.FrameUpdate(0f);
            Assert.That(Highlighted(other), Is.False);
        });
    }
}
