using Content.Server._RuMC14.DistressTelemetry;
using Content.Shared.Mobs;

namespace Content.IntegrationTests._RuMC14.DistressTelemetry;

// CMU14: RuCM Distress Signal telemetry.
[TestFixture]
public sealed class DistressTelemetryEventsTest
{
    [TestCase(MobState.Alive, MobState.Dead, true, "govfor_deaths")]
    [TestCase(MobState.Critical, MobState.Dead, true, "govfor_deaths")]
    [TestCase(MobState.Alive, MobState.Dead, false, "xeno_deaths")]
    [TestCase(MobState.Critical, MobState.Dead, false, "xeno_deaths")]
    [TestCase(MobState.Dead, MobState.Alive, true, "govfor_revives")]
    [TestCase(MobState.Dead, MobState.Critical, true, "govfor_revives")]
    [TestCase(MobState.Dead, MobState.Critical, false, null)]
    [TestCase(MobState.Critical, MobState.Alive, true, null)]
    [TestCase(MobState.Alive, MobState.Critical, true, null)]
    [TestCase(MobState.Invalid, MobState.Dead, true, null)]
    [TestCase(MobState.Dead, MobState.Dead, false, null)]
    public void CasualtiesCountDeathAndReturnFromDeathOnce(
        MobState previous, MobState current, bool govfor, string? expected)
    {
        Assert.That(DistressTelemetrySystem.CasualtyCounter(previous, current, govfor), Is.EqualTo(expected));
    }
}
