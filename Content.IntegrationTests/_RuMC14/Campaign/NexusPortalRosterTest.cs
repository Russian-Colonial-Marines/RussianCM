using Content.Server.Administration;
using Content.Shared.Administration;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusPortalRosterTest
{
    [Test]
    public void RosterHonorsVisibilityAndActiveFlags()
    {
        foreach (var allowed in new[] { false, true })
        foreach (var active in new[] { false, true })
        foreach (var hidden in new[] { false, true })
        foreach (var admin in new[] { false, true })
        foreach (var mentor in new[] { false, true })
        {
            var viewer = new AdminData { Active = true, Flags = allowed ? AdminFlags.AdminWho : AdminFlags.None };
            var target = new AdminData { Active = active, Stealth = hidden, Flags = admin ? AdminFlags.Admin : AdminFlags.None };
            var visible = allowed && active && !hidden;
            Assert.That(ServerApi.PortalRosterFlags(viewer, target, mentor), Is.EqualTo((visible && admin, visible && mentor)));
            Assert.That(ServerApi.PortalRosterFlags(viewer, null, mentor), Is.EqualTo((false, allowed && mentor)));
        }
    }
}
