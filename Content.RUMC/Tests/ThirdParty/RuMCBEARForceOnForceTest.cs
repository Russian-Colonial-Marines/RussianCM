using System.Linq;
using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Vendors;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests._RuMC14.ThirdParty;

[TestFixture, NonParallelizable]
public sealed class RuMCBEARForceOnForceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Dirty = true };

    [Test]
    public async Task UnionPartiesFollowTheMatchingPlatoon()
    {
        await Server.WaitAssertion(() =>
        {
            typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!.SetValue(Server.System<GameTicker>(),
                SProtoMan.Index<GamePresetPrototype>("ForceOnForce"));
            var platoons = Server.System<PlatoonSpawnRuleSystem>();
            var parties = Server.System<ThirdPartySystem>();
            var resolve = typeof(ThirdPartySystem).GetMethod("ResolveFoFAlignedSide",
                BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var id in new[] { "CHTORM_PMC_BEAR", "GROZA_PMC_BEAR", "SKALA_PMC_BEAR", "Zvezda", "Kupol" })
            {
                var party = SProtoMan.Index<ThirdPartyPrototype>(id);
                var spawn = SProtoMan.Index(party.PartySpawn);
                Assert.That(party.GhostsNeeded, Is.EqualTo(spawn.LeadersToSpawn.Values.Sum() + spawn.GruntsToSpawn.Values.Sum()), id);
                Assert.That(party.Allegiance?.Id, Is.EqualTo("UPP"), id);
                foreach (var (gov, op, expected) in new[]
                         {
                             ("USCM", "BEAR", "opfor"), ("BEAR", "USCM", "govfor"),
                             ("USCM", "UPP", "opfor"), ("VDV", "USCM", "govfor"),
                             ("UPP", "BEAR", (string?) null),
                         })
                {
                    platoons.SelectedGovforPlatoon = SProtoMan.Index<PlatoonPrototype>(gov);
                    platoons.SelectedOpforPlatoon = SProtoMan.Index<PlatoonPrototype>(op);
                    Assert.That(AuRoundSelectionRules.IsThirdPartyAllowed(party, "ForceOnForce", null, gov, op, 80),
                        Is.True, id);
                    Assert.That(resolve.Invoke(parties, new object[] { party }), Is.EqualTo(expected), $"{id}: {gov}/{op}");
                }
            }
        });
    }

    [Test]
    public async Task UnionVendorsIssueTheCorrectFlagAndLeaderKit()
    {
        await Server.WaitAssertion(() =>
        {
            var spawner = Server.System<PlatoonSpawnRuleSystem>();
            CMAutomatedVendorComponent Vendor(string platoonId, PlatoonMarkerClass slot, string expected)
            {
                var platoon = SProtoMan.Index<PlatoonPrototype>(platoonId);
                Assert.That(platoon.ShowInVote, Is.True, platoonId);
                Assert.That(spawner.TryResolvePlatoonVendor(platoon, slot, out var id), Is.True);
                Assert.That(id.Id, Is.EqualTo(expected));
                var entity = SProtoMan.Index<EntityPrototype>(id.Id);
                Assert.That(entity.TryComp<CMAutomatedVendorComponent>(out var vendor, SEntMan.ComponentFactory), Is.True);
                return vendor!;
            }

            foreach (var platoon in new[] { "BEAR", "UPP", "VDV" })
            {
                var vendor = Vendor(platoon, PlatoonMarkerClass.combattech,
                    platoon == "BEAR" ? "RuMCBEARComtechGearVendor" : "AU14ComtechGearVendorUPP");
                var items = vendor.Sections.SelectMany(s => s.Entries).Select(e => e.Id.Id).ToArray();
                Assert.That(items, Does.Contain("CMUPlantedFlagUPP"));
                Assert.That(items, Does.Not.Contain("CMUPlantedFlag"));
            }

            var leader = Vendor("BEAR", PlatoonMarkerClass.SquadSergeant, "RuMCBEARSquadLeaderVendor");
            Assert.That(leader.Jobs.Select(j => j.Id), Does.Contain("AU14JobOPFORSquadSergeant"));
            Assert.That(leader.Jobs.Select(j => j.Id), Does.Contain("AU14JobGOVFORSquadSergeant"));
            var kit = leader.Sections.SelectMany(s => s.Entries).Select(e => e.Id.Id).ToArray();
            Assert.That(kit, Does.Contain("RuMCBEARCapBlack"));
            Assert.That(kit, Does.Contain("RMCVendorBundleCrewLeader"));
        });
    }
}
