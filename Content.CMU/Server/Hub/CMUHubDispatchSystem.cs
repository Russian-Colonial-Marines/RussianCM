using System.Text.Json.Nodes;
using System.Threading;
using Content.Server.CMU14.Comms;
using Content.Server.CMU14.Ops.ForceOnForce;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Round.ColonyShift;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Evacuation;
using Content.Shared.CMU14;
using Robust.Server.ServerStatus;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Hub;

[CVarDefs]
public sealed class CMUHubCVars
{
    public static readonly CVarDef<bool> DynamicDescription =
        CVarDef.Create("cmu.hub.dynamic_description", true, CVar.SERVERONLY);
}

public sealed partial class CMUHubDispatchSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedDropshipSystem _dropships = default!;
    [Dependency] private ILocalizationManager _loc = default!;
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private IStatusHost _status = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<string, Queue<string>> _decks = new();
    private readonly HashSet<EntityUid> _evacuating = new();
    private TimeSpan _nextEdition;
    private string? _topic;
    private GameRunLevel _level;
    private string? _description;
    private bool _landed;
    private bool _hijacked;
    private bool _overtime;
    private bool _siren;
    private ColonyRotationTransportStatus _transport;

    public override void Initialize()
    {
        base.Initialize();
        _level = _ticker.RunLevel;
        _status.OnInfoRequest += WriteInfo;
        SubscribeLocalEvent<GameRunLevelChangedEvent>(OnRunLevel);
        SubscribeLocalEvent<DropshipLandedOnPlanetEvent>(OnLanding);
        SubscribeLocalEvent<DropshipHijackStartEvent>((ref DropshipHijackStartEvent _) =>
        {
            _hijacked = true;
            Publish();
        });
        SubscribeLocalEvent<DropshipHijackLandedEvent>((ref DropshipHijackLandedEvent _) =>
        {
            _hijacked = false;
            Publish("impact");
        });
        SubscribeLocalEvent<EvacuationEnabledEvent>((ref EvacuationEnabledEvent ev) =>
        {
            if (_evacuating.Add(ev.Map))
                Publish();
        });
        SubscribeLocalEvent<EvacuationDisabledEvent>((ref EvacuationDisabledEvent ev) =>
        {
            if (_evacuating.Remove(ev.Map) && _evacuating.Count == 0)
                Publish("recall");
        });
        SubscribeLocalEvent<EvacuationLaunchedEvent>((ref EvacuationLaunchedEvent _) => Publish("launch"));
        SubscribeLocalEvent<ColonySirenChangedEvent>((ref ColonySirenChangedEvent ev) =>
        {
            _siren = ev.Active;
            Publish();
        });
        SubscribeLocalEvent<ColonyTransportEvent>((ref ColonyTransportEvent ev) =>
        {
            _transport = ev.Status;
            Publish();
        });
        SubscribeLocalEvent<FoFOvertimeEvent>((ref FoFOvertimeEvent _) =>
        {
            _overtime = true;
            Publish();
        });
        Subs.CVar(_cfg, CMUHubCVars.DynamicDescription, _ => Publish(force: true), true);
    }

    private void OnLanding(ref DropshipLandedOnPlanetEvent ev)
    {
        // Civilian and third-party flights use the same landing event.
        var ship = ev.Dropship;
        if (_landed || ship.Comp.Crashed || ship.Comp.HijackLandAt != null
            || !_dropships.TryGetGridFaction(ship, out var faction)
            || !(faction == "govfor" || faction == "opfor" && _ticker.CurrentPreset?.ID == "ForceOnForce"))
            return;

        _landed = true;
        Publish();
    }

    public override void Shutdown()
    {
        _status.OnInfoRequest -= WriteInfo;
        base.Shutdown();
    }

    // The HTTP worker must never access game state, localization or the RNG.
    internal void WriteInfo(JsonNode info)
    {
        if (Volatile.Read(ref _description) is { } text)
            info["desc"] = text;
    }

    internal void OnRunLevel(GameRunLevelChangedEvent ev)
    {
        _level = ev.New;
        _evacuating.Clear();
        _landed = _hijacked = _overtime = _siren = false;
        _transport = default;
        Publish(force: true);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime >= _nextEdition)
            Publish(force: true);
    }

    // A one-off bulletin (impact, launch or cancellation) lasts until the next edition.
    private void Publish(string? bulletin = null, bool force = false)
    {
        var preset = _ticker.Decoy ?? _ticker.CurrentPreset ?? _ticker.Preset;
        var topic = _level switch
        {
            GameRunLevel.PreRoundLobby => "lobby",
            GameRunLevel.PostRound => "archive",
            _ when _ticker.Decoy != null => "general",
            _ => bulletin ?? CurrentTopic(preset?.ID),
        };

        if (!force && topic == _topic)
            return;

        _topic = topic;
        _nextEdition = _timing.CurTime + TimeSpan.FromMinutes(8);
        string? text = null;
        if (_cfg.GetCVar(CMUHubCVars.DynamicDescription) && Draw(topic) is { } line)
        {
            var title = topic switch
            {
                "lobby" => _loc.GetString("cmu-hub-lobby-title"),
                "archive" => _loc.GetString("cmu-hub-archive-title"),
                _ => preset != null && _loc.TryGetString(preset.ModeTitle, out var name)
                    ? name
                    : preset?.ModeTitle ?? "RuCM",
            };
            if (topic != "lobby")
            {
                if (!string.IsNullOrWhiteSpace(_round.SelectedPlanetMapName))
                    title += $" · {_round.SelectedPlanetMapName}";
                if (_ticker.RoundId > 0)
                    title += $" · №{_ticker.RoundId}";
            }

            text = $"{title}\n\n{line}\n\n{_loc.GetString("cmu-hub-footer")}";
        }

        Volatile.Write(ref _description, text);
    }

    private string CurrentTopic(string? mode)
    {
        if (_hijacked)
            return "hijack";
        if (_evacuating.Count > 0)
            return "evac";
        if (_siren)
            return "siren";
        if (mode == "ColonyShift" && _transport != ColonyRotationTransportStatus.None)
        {
            return _transport switch
            {
                ColonyRotationTransportStatus.Inbound => "inbound",
                ColonyRotationTransportStatus.Docked => "docked",
                ColonyRotationTransportStatus.Departing => "departed",
                _ => "recalled",
            };
        }

        return mode switch
        {
            "ColonyFall" => "fall",
            "ColonyShift" => "shift",
            "DistressSignal" or "CMDistressSignal" => _landed ? "surface" : "distress",
            "Insurgency" => _landed ? "streets" : "insurgency",
            "ForceOnForce" when _overtime => "overtime",
            "ForceOnForce" => _landed ? "front" : "deployment",
            "Jailbreak" => "jailbreak",
            "Prometheus" => "prometheus",
            "Criminal" => "criminal",
            _ => "general",
        };
    }

    // One complete dispatch per line of a Fluent message. Exhaust each deck before recycling.
    private string? Draw(string topic)
    {
        if (!_decks.TryGetValue(topic, out var deck) || deck.Count == 0)
        {
            if (!_loc.TryGetString($"cmu-hub-{topic}", out var entries))
                return null;

            var lines = entries.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            System.Random.Shared.Shuffle(lines);
            _decks[topic] = deck = new Queue<string>(lines);
        }

        return deck.TryDequeue(out var line) ? line : null;
    }
}
