using Content.IntegrationTests.Fixtures;
using Robust.Shared.ContentPack;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.CMU14.Localization;

public sealed class CMULoreNamesTest : GameTest
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: CMUTestLoreName
          name: UNMC kit
          description: A WeYa kit for xenonids.
          suffix: RCM-P, SPP
        """;

    [Test]
    public async Task ClientLoadsLoreNamesFromEngineResourceRoot()
    {
        await Client.WaitAssertion(() =>
        {
            var resources = Client.ResolveDependency<IResourceManager>();
            var localization = Client.ResolveDependency<ILocalizationManager>();
            var entity = localization.GetEntityData("CMUTestLoreName");
            Assert.That(resources.ContentFileExists("/Locale/en-US/cmu-lore-names.ftl"), Is.True);
            Assert.That(entity.Name, Is.EqualTo("USCM kit"));
            Assert.That(entity.Desc, Is.EqualTo("A WeYu kit for xenomorphs."));
            Assert.That(entity.Suffix, Is.EqualTo("RCM-P, UPP"));
        });
    }
}
