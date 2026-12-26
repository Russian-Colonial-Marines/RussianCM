using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Humanoid.Components;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.ThirdParty;

[TestFixture, NonParallelizable]
public sealed class RuMCUPPDeploymentTest : GameTest
{
    [Test]
    public async Task PartySelectsIntroEvenForSharedRoles()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var parties = Server.System<ThirdPartySystem>();
            var member = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var role = SEntMan.EnsureComponent<GhostRoleComponent>(member);
            Assert.That(role.JoinSound, Is.Null);
            foreach (var id in new[]
                     {
                         "CHTORM_PMC_BEAR", "GROZA_PMC_BEAR", "SKALA_PMC_BEAR", "Moskva", "Zvezda",
                         "Kupol", "Liquidators", "Hephaestus", "Hippocrates", "Hoplite",
                     })
            {
                var party = Server.ProtoMan.Index<ThirdPartyPrototype>(id);
                var spawn = Server.ProtoMan.Index(party.PartySpawn);
                foreach (var body in spawn.LeadersToSpawn.Keys.Concat(spawn.GruntsToSpawn.Keys))
                {
                    var prototype = Server.ProtoMan.Index<EntityPrototype>(body);
                    Assert.That(prototype.TryComp<GhostRoleComponent>(out _, SEntMan.ComponentFactory), Is.True, body);
                }

                parties.ConfigurePartyRole(member, party, false);
                var intro = role.JoinSound as SoundPathSpecifier;
                Assert.That(intro?.Path.ToString(), Is.EqualTo($"/Audio/_RuMC14/Music/UPP/{id.ToLowerInvariant()}.ogg"));
            }
        });
    }

    [Test]
    public async Task RandomAppearanceUsesOneInAThousandThreshold()
    {
        await Server.WaitAssertion(() =>
        {
            foreach (var id in new[]
                     {
                         "RuMCJobUPPVDVCommander", "RuMCJobUPPBEARRifleman", "RuMCJobUPPSOFCommander",
                         "CMUJobUPPTDPatrolRifleman", "AU14JobUPPGROMMachinegunner",
                         "AU14JobMSSInformalCollaborator", "RUMCJobUPPMedic",
                     })
            {
                var proto = Server.ProtoMan.Index<EntityPrototype>(id);
                if (!proto.TryComp<RandomHumanoidAppearanceWhitelistedComponent>(out var options, SEntMan.ComponentFactory))
                    Assert.Fail(id);
                Assert.That(options!.AlternateSkinChance, Is.EqualTo(0.001f), id);
                Assert.That(options.AllowedSkinColorsHex, Is.Not.Empty, id);
                Assert.That(options.AlternateSkinColorsHex, Is.Not.Empty, id);
                Assert.That(options.SkinPalette(0.00099f), Is.SameAs(options.AlternateSkinColorsHex), id);
                Assert.That(options.SkinPalette(0.001f), Is.SameAs(options.AllowedSkinColorsHex), id);
            }
        });
    }
}
