using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Round;
using Content.Shared._RMC14.Vendors;
using Content.Shared.CMU14.ForceOnForce;
using Content.Shared.CMU14.util;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Vendors;

[TestFixture, NonParallelizable]
public sealed class RuMCVDVPlatoonTest : GameTest
{
    [Test]
    public async Task AirborneUsesUnionLogisticsAndDedicatedEquipment()
    {
        await Server.WaitAssertion(() =>
        {
            var vdv = SProtoMan.Index<PlatoonPrototype>("VDV");
            var upp = SProtoMan.Index<PlatoonPrototype>("UPP");
            Assert.That(vdv.Allegiance?.Id, Is.EqualTo("UPP"));
            Assert.That(vdv.ShowInVote, Is.True);
            Assert.That(vdv.Reqlist, Is.EqualTo("UPPCargoCatalog"));
            Assert.That(vdv.TechTree, Is.EqualTo(upp.TechTree));
            Assert.That(vdv.CompatibleDropships, Is.EquivalentTo(upp.CompatibleDropships));
            Assert.That(vdv.ChevronOverrides!.Keys, Is.EquivalentTo(upp.ChevronOverrides!.Keys));
            Assert.That(vdv.StartingGearOverrides["CMSatchelMarine"].Id, Is.EqualTo("RuMCVDVParachute"));
            Assert.That(upp.StartingGearOverrides["CMSatchelMarine"].Id, Is.Not.EqualTo("RuMCVDVParachute"));

            var spawner = Server.System<PlatoonSpawnRuleSystem>();
            string Vendor(PlatoonPrototype platoon, PlatoonMarkerClass slot)
            {
                Assert.That(spawner.TryResolvePlatoonVendor(platoon, slot, out var vendor), Is.True, platoon.ID);
                return vendor.Id;
            }

            string[] Stock(string id)
            {
                var proto = SProtoMan.Index<EntityPrototype>(id);
                Assert.That(proto.TryComp<CMAutomatedVendorComponent>(out var vendor, Server.ResolveDependency<IComponentFactory>()),
                    Is.True, id);
                return vendor!.Sections.SelectMany(s => s.Entries).Where(e => e.Amount is null or > 0)
                    .Select(e => e.Id.Id).ToArray();
            }

            var uniform = SProtoMan.Index<ForceOnForceUniformPrototype>("VDV");
            foreach (var slot in SProtoMan.Index<PlatoonVendorSetPrototype>("UPP").Vendors.Keys)
            {
                var id = Vendor(vdv, slot);
                Assert.That(SProtoMan.HasIndex<EntityPrototype>(id), Is.True, id);
            }

            Assert.That(Vendor(vdv, PlatoonMarkerClass.Weapons), Is.EqualTo(Vendor(upp, PlatoonMarkerClass.Weapons)));
            var clothing = Stock(Vendor(vdv, PlatoonMarkerClass.Clothing));
            Assert.That(clothing, Does.Not.Contain("RMCParachute"));
            foreach (var item in new[] { "RuMCVDVParachute", "RuMCUPPInfantryHelmetVDV", "RuMCUPPArmorVDV",
                         "RuMCUPPArmorVDV_Heavy", "RuMCUPPArmorVDV_Light", "RuMCHeadBeretVDV", "RuMCPatchVDV" })
                Assert.That(clothing, Does.Contain(item));

            foreach (var item in new[] { "RuMCFatiguesVDV", "RuMCFatiguesVDV_eng", "RuMCFatiguesVDV_medic" })
            {
                Assert.That(uniform.Uniforms.Contains(item), Is.True);
                Assert.That(clothing, Does.Contain(item));
            }

            Assert.That(Stock(Vendor(vdv, PlatoonMarkerClass.OperationsOfficer)), Does.Contain("RuMCFatiguesVDV_officer"));
            Assert.That(Stock(Vendor(vdv, PlatoonMarkerClass.ShipsideUniform)), Does.Contain("RuMCFatiguesVDV"));

            foreach (var platoon in SProtoMan.EnumeratePrototypes<PlatoonPrototype>())
            {
                if (platoon.ID == "VDV" || Pair.IsTestPrototype(platoon))
                    continue;

                var stock = Stock(Vendor(platoon, PlatoonMarkerClass.Clothing));
                Assert.That(stock, Does.Contain("RMCParachute"), platoon.ID);
                Assert.That(stock, Does.Not.Contain("RuMCVDVParachute"), platoon.ID);
            }

            foreach (var id in new[] { "AU14CLFEquipmentVendor", "AU14CMBequipmentvendor", "AU14CWPSequipmentvendor",
                         "AU14NSPAequipmentvendor", "AU14PaPequipmentvendor", "CMUWYGuardequipmentvendor" })
                Assert.That(Stock(id), Does.Contain("RMCParachute"), id);
        });
    }
}
