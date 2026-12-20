using System.Text.Json.Nodes;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Comms;
using Content.Server.CMU14.Hub;
using Content.Server.CMU14.Ops.ForceOnForce;
using Content.Server.CMU14.Round.ColonyShift;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Evacuation;
using Content.Shared.CMU14;
using Robust.Shared.Configuration;

namespace Content.IntegrationTests.CMU14.Hub;

[TestFixture]
[TestOf(typeof(CMUHubDispatchSystem))]
public sealed partial class CMUHubDispatchTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    private CMUHubDispatchSystem Hub => Server.System<CMUHubDispatchSystem>();

    private void Start(string id, string? decoy = null)
    {
        // The dummy ticker ignores SetGamePreset. Don't start gameplay rules for a status request.
        var ticker = Server.System<GameTicker>();
        typeof(GameTicker).GetProperty(nameof(GameTicker.CurrentPreset))!
            .SetValue(ticker, SProtoMan.Index<GamePresetPrototype>(id));
        typeof(GameTicker).GetProperty(nameof(GameTicker.Decoy))!
            .SetValue(ticker, decoy == null ? null : SProtoMan.Index<GamePresetPrototype>(decoy));
        Hub.OnRunLevel(new GameRunLevelChangedEvent(GameRunLevel.PreRoundLobby, GameRunLevel.InRound));
    }

    private string Read()
    {
        var info = new JsonObject { ["desc"] = "configured", ["links"] = "untouched" };
        Hub.WriteInfo(info);
        Assert.That(info["links"]!.GetValue<string>(), Is.EqualTo("untouched"));
        return info["desc"]!.GetValue<string>();
    }

    private string Expect(string topic)
    {
        var description = Read();
        var parts = description.Split("\n\n");
        Assert.That(parts, Has.Length.EqualTo(3), description);
        var loc = Server.ResolveDependency<ILocalizationManager>();
        var lines = loc.GetString($"cmu-hub-{topic}").Split('\n', StringSplitOptions.TrimEntries);
        Assert.That(lines, Does.Contain(parts[1]), description);
        Assert.That(description, Does.Not.Contain("cmu-"));
        Assert.That(Read(), Is.EqualTo(description), "HTTP reads must not consume another dispatch.");
        return description;
    }

    [Test]
    public async Task PresetsAndPublicAnnouncements()
    {
        await Server.WaitAssertion(() =>
        {
            Start("DistressSignal");
            Expect("distress");
            Start("Insurgency");
            Expect("insurgency");
            Start("ForceOnForce");
            Expect("deployment");
            var overtime = new FoFOvertimeEvent();
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref overtime);
            Expect("overtime");

            Start("ColonyShift");
            Expect("shift");
            Transport(ColonyRotationTransportStatus.Inbound, "inbound");
            Transport(ColonyRotationTransportStatus.Scheduled, "recalled");
            Transport(ColonyRotationTransportStatus.Docked, "docked");
            Transport(ColonyRotationTransportStatus.Departing, "departed");

            Start("ColonyFall");
            var first = Expect("fall");
            var siren = new ColonySirenChangedEvent(true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref siren);
            Expect("siren");
            siren = new ColonySirenChangedEvent(false);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref siren);
            Assert.That(Expect("fall"), Is.Not.EqualTo(first));

            Hub.OnRunLevel(new GameRunLevelChangedEvent(GameRunLevel.InRound, GameRunLevel.PostRound));
            Expect("archive");
            Hub.OnRunLevel(new GameRunLevelChangedEvent(GameRunLevel.PostRound, GameRunLevel.PreRoundLobby));
            Expect("lobby");
        });
    }

    private void Transport(ColonyRotationTransportStatus status, string topic)
    {
        var ev = new ColonyTransportEvent(status);
        SEntMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        Expect(topic);
    }

    [Test]
    public async Task OnlyMilitaryLandingsChangeTheEdition()
    {
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var map = maps.CreateMap(out var mapId, runMapInit: true);
            var grid = maps.CreateGridEntity(mapId);
            var ship = SEntMan.AddComponent<DropshipComponent>(grid);
            var faction = SEntMan.AddComponent<ShipFactionComponent>(grid);
            var landed = new DropshipLandedOnPlanetEvent((grid, ship));
            Start("DistressSignal");
            var before = Expect("distress");
            faction.Faction = "civilian";
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref landed);
            Assert.That(Read(), Is.EqualTo(before));
            faction.Faction = "govfor";
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref landed);
            var after = Expect("surface");
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref landed);
            Assert.That(Read(), Is.EqualTo(after));

            Start("Insurgency");
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref landed);
            Expect("streets");
            Start("ForceOnForce");
            faction.Faction = "opfor";
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref landed);
            Expect("front");

            var evac = new EvacuationEnabledEvent(map);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref evac);
            Expect("evac");
            var recall = new EvacuationDisabledEvent(map);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref recall);
            Expect("recall");
        });
    }

    [Test]
    public async Task MaskedRoundAndDisabledDescription()
    {
        await Server.WaitAssertion(() =>
        {
            Start("Jailbreak");
            Expect("jailbreak");
            Start("Prometheus");
            Expect("prometheus");
            Start("Criminal");
            Expect("criminal");
            Start("ForceOnForce", "Insurgency");
            var masked = Expect("general");
            var loc = Server.ResolveDependency<ILocalizationManager>();
            Assert.That(masked, Does.StartWith(loc.GetString("cmu-gamemode-insurgency-name")));
            var overtime = new FoFOvertimeEvent();
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref overtime);
            Assert.That(Read(), Is.EqualTo(masked));

            var cfg = Server.ResolveDependency<IConfigurationManager>();
            cfg.SetCVar(CMUHubCVars.DynamicDescription, false);
            Assert.That(Read(), Is.EqualTo("configured"));
            cfg.SetCVar(CMUHubCVars.DynamicDescription, true);
            Expect("general");
        });
    }
}
