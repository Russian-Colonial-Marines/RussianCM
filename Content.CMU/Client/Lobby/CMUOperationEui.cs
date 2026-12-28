using System.Globalization;
using System.Linq;
using Content.Client.Eui;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;
using Robust.Shared.Console;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Eui;
using Content.Shared.Roles;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui : BaseEui
{
    [Dependency] private ILocalizationManager _localization = default!;
    [Dependency] private IComponentFactory _factory = default!;
    [Dependency] private IClipboardManager _clipboard = default!;
    [Dependency] private IClientConsoleHost _console = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private static readonly string[] Tools =
        ["setplanet", "setgovfor", "setgovforship", "setopfor", "setopforship", "spawnthreat", "spawnthirdparty"];
    private string[] _options = [], _liveOptions = [], _baseline = [];
    private readonly CMUOperationWindow _ui = new();
    private readonly List<CMUOperationRole> _draft = new();
    private CMUOperationState _state = new();
    private int _revision = -1;
    private bool _publishing;
    private bool _closed;
    private CMUEventSetupControls _events = default!;
    private string _job = "";
    private string _liveId = "";
    private string[] _sides = [];
    private string[] _gear = [], _ranks = [];
    private Dictionary<string, string> _catalog = new();
    private string[] _kits = [], _grades = [];
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public override void Opened()
    {
        _events = new CMUEventSetupControls(SendMessage);
        _ui.EventsPage.AddChild(_events.Panel);
        SetupForces();
        SetupDeploymentTools();
        _ui.Fleet.OnPressed += _ => OpenFleet();
        _ui.OnClose += () => _fleetWindow?.Close();
        _ui.DraftMap.OnPressed += _ => OpenMapDrafts();
        _ui.QuickDraft.OnPressed += _ =>
        {
            if (PlanetSource() is not { } planet)
                return;
            _ui.QuickDraft.Disabled = true;
            _ui.Feedback.SetMessage(Loc.GetString("cmu-map-loading"));
            SendMessage(new CMUOperationMessage(CMUOperationAction.NewMapDraft)
            {
                DraftMap = planet.Id, DraftName = CMUMapDraftWindow.NextName(planet, _state.Drafts),
            });
        };
        _ui.Availability.OnPressed += _ => OpenAvailability();
        _ui.SideFilter.OnItemSelected += e =>
        {
            _ui.SideFilter.SelectId(e.Id);
            ShowJobs();
        };
        _kits = _prototypes.EnumeratePrototypes<StartingGearPrototype>().Select(p => p.ID).Order().ToArray();
        _grades = _prototypes.EnumeratePrototypes<RankPrototype>().Select(p => p.ID).Order().ToArray();
        foreach (var picker in new[] { _ui.Rank, _ui.Gear, _ui.Player, _ui.Invite, _ui.Destination })
            picker.OnItemSelected += args => picker.SelectId(args.Id);
        foreach (var destination in Enum.GetValues<CMUDeployment>())
            _ui.Destination.AddItem(Loc.GetString($"cmu-operation-place-{(int) destination}"), (int) destination);
        _ui.Destination.SelectId(0);
        _ui.Search.OnTextChanged += _ => ShowJobs();
        _ui.RankSearch.OnTextChanged += _ => _ranks = Fill(_ui.Rank, _grades, _ui.RankSearch.Text, Selected(_ui.Rank, _ranks));
        _ui.GearSearch.OnTextChanged += _ =>
        {
            _gear = Fill(_ui.Gear, _kits, _ui.GearSearch.Text, Selected(_ui.Gear, _gear));
            PreviewGear();
        };
        _ui.Gear.OnItemSelected += _ =>
        {
            _kit?.Close();
            PreviewGear();
        };
        SetItems("");
        _ui.Customize.OnPressed += _ => OpenKit();
        _ui.FieldGear.OnPressed += _ =>
        {
            if (_prototypes.Index<JobPrototype>(_job).DummyStartingGear is not { } field)
                return;
            _kit?.Close();
            _ui.GearSearch.Text = "";
            _gear = Fill(_ui.Gear, _kits, "", field.Id);
            PreviewGear();
        };
        _ui.ResetGear.OnPressed += _ =>
        {
            _kit?.Close();
            _ui.GearSearch.Text = "";
            _gear = Fill(_ui.Gear, _kits, "");
            SetItems("");
        };
        _ranks = Fill(_ui.Rank, _grades, "");
        _gear = Fill(_ui.Gear, _kits, "");
        SetupDraft();
        _ui.PasteNames.OnPressed += async _ =>
        {
            var text = await _clipboard.GetText();
            if (!_closed && text.Length <= 2048)
                _ui.Roster.SetText(string.Join(",", text.Split([',', ' ', '\r', '\n', '\t'],
                    StringSplitOptions.RemoveEmptyEntries)), invokeEvent: true);
        };
        _ui.CopyPlan.OnPressed += _ => _clipboard.SetText(string.Join("\n", _draft.Select(Format)));
        _ui.PastePlan.OnPressed += async _ =>
        {
            var text = await _clipboard.GetText();
            if (!_closed)
                Import(text);
        };
        _ui.AddPlayer.OnPressed += _ =>
        {
            if (CurrentPlayer(_ui.Invite) is { } player)
                _ui.Roster.SetText(string.Join(",", _ui.Roster.Text.Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Append(player.Name).Distinct(StringComparer.OrdinalIgnoreCase)), invokeEvent: true);
        };
        _ui.Appoint.OnPressed += _ => Staff(CMUOperationAction.Appoint);
        _ui.Revoke.OnPressed += _ => Staff(CMUOperationAction.Revoke);
        _ui.Pause.OnPressed += _ => SendMessage(new CMUOperationMessage(CMUOperationAction.Pause));
        _ui.Countdown.OnPressed += _ =>
        {
            if (int.TryParse(_ui.Seconds.Text, out var seconds) && seconds is >= 5 and <= 86400)
                SendMessage(new CMUOperationMessage(CMUOperationAction.Countdown) { Seconds = seconds });
            else
                Error();
        };
        _ui.Refresh.OnPressed += _ => SendMessage(new CMUOperationMessage(CMUOperationAction.Refresh));
        _ui.Reload.OnPressed += _ => LoadDraft();
        _ui.Publish.OnPressed += _ =>
        {
            _publishing = true;
            _ui.Publish.Disabled = true;
            SendMessage(new CMUOperationMessage(CMUOperationAction.Publish)
            {
                OperationName = _ui.OperationName.Text, Revision = _revision, Roles = _draft.ToList(), Briefing = _ui.Briefing.Text, Exclusive = _ui.Exclusive.Pressed,
            });
        };
        for (var i = 0; i < Tools.Length; i++)
            (i < 5 ? _ui.Tool : _ui.LiveTool).AddItem(Loc.GetString($"cmu-operation-{Tools[i]}"), i);
        _ui.Tool.OnItemSelected += args => PickTool(args.Id);
        _ui.Prototype.OnItemSelected += args =>
        {
            _ui.Prototype.SelectId(args.Id);
            _ui.ApplyTool.Disabled = !_state.Lobby || args.Id >= _options.Length;
            _ui.Prototype.ToolTip = Selected(_ui.Prototype, _options);
        };
        _ui.LiveTool.OnItemSelected += args => PickTool(args.Id);
        _ui.UseSpawns.OnToggled += args =>
        {
            _ui.LiveControls.Visible = args.Pressed && !_state.Lobby;
            ShowLiveOptions();
        };
        _ui.LiveSearch.OnTextChanged += _ => ShowLiveOptions();
        _ui.LiveList.OnItemSelected += e =>
        {
            _liveId = _ui.LiveList[e.ItemIndex].Metadata as string ?? "";
            _ui.SpawnTool.Disabled = _state.Lobby || !_ui.UseSpawns.Pressed || _liveId.Length == 0;
        };
        _ui.ApplyTool.OnPressed += _ => ApplyTool(_ui.Tool.SelectedId, Selected(_ui.Prototype, _options));
        _ui.SpawnTool.OnPressed += _ =>
        {
            if (_ui.UseSpawns.Pressed && !_state.Lobby && _liveId.Length > 0)
                ApplyTool(_ui.LiveTool.SelectedId, _liveId);
            ShowLiveOptions();
        };
        _ui.HoldEnd.OnPressed += _ => _console.ExecuteCommand("endroundhold true");
        _ui.ReleaseEnd.OnPressed += _ => _console.ExecuteCommand("endroundhold false");
        _ui.Squads.OnPressed += _ => _console.ExecuteCommand("cmu-squads");
        _ui.OnClose += () => _ghostWindow?.Close();
        _ui.OnClose += OnClose;
        _ui.OpenCentered();
    }

    private void ApplyTool(int index, string id)
    {
        if (id.Length == 0)
            return;
        var tool = Tools[index];
        var options = tool switch
        {
            "spawnthreat" => " true",
            "spawnthirdparty" => " false none true",
            _ => "",
        };
        _console.ExecuteCommand($"{tool} \"{CommandParsing.Escape(id)}\"{options}");
    }

    private void PickTool(int index)
    {
        var live = index >= 5;
        (live ? _ui.LiveTool : _ui.Tool).SelectId(index);
        var picker = _ui.Prototype;
        IEnumerable<string> values = Tools[index] switch
        {
            "setplanet" => _prototypes.EnumeratePrototypes<EntityPrototype>()
                .Where(p => p.TryComp(out RMCPlanetMapPrototypeComponent? _, _factory)).Select(p => p.ID),
            "setgovforship" or "setopforship" => _prototypes.EnumeratePrototypes<PlatoonPrototype>()
                .SelectMany(p => p.PossibleShips).Distinct(),
            "spawnthreat" => _prototypes.EnumeratePrototypes<ThreatPrototype>().Select(p => p.ID),
            "spawnthirdparty" => _prototypes.EnumeratePrototypes<ThirdPartyPrototype>().Where(p => !p.Abstract).Select(p => p.ID),
            _ => _prototypes.EnumeratePrototypes<PlatoonPrototype>().Select(p => p.ID),
        };
        if (live)
        {
            _liveOptions = values.Order().ToArray();
            _ui.LiveSearch.Text = "";
            ShowLiveOptions();
            return;
        }

        picker.Clear();
        _options = values.Order().ToArray();
        picker.AddItem(Loc.GetString("cmu-op-keep"), _options.Length);
        for (var i = 0; i < _options.Length; i++)
            picker.AddItem(Short(Readable(_options[i]), 42), i);
        picker.SelectId(_options.Length);
        _ui.ApplyTool.Disabled = true;
    }

    private void ShowLiveOptions()
    {
        _ui.LiveList.Clear();
        _liveId = "";
        _ui.SpawnTool.Disabled = true;
        if (!_ui.LiveControls.Visible)
            return;
        var query = _ui.LiveSearch.Text.Trim();
        foreach (var id in _liveOptions)
        {
            var name = Readable(id);
            if (_ui.LiveTool.SelectedId == 6 && _prototypes.TryIndex<ThirdPartyPrototype>(id, out var party))
                name = party.DisplayName ?? name;
            else if (_ui.LiveTool.SelectedId == 5 && _prototypes.TryIndex<ThreatPrototype>(id, out var threat) &&
                     threat.Name is { } key && _localization.TryGetString(key, out var localized))
                name = localized;
            if (id.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                name.Contains(query, StringComparison.OrdinalIgnoreCase))
                _ui.LiveList.AddItem(name, metadata: id).TooltipText = id;
        }
    }

    private static string Short(string text, int max) => text.Length > max ? text[..(max - 1)] + "…" : text;

    private static string Readable(string id)
    {
        var name = id.Replace("AU14Job", "").Replace("GOVFOR", "").Replace("OPFOR", "")
            .Replace("ThirdParty", "").Replace("RMCRank", "").Replace("AU14Gear", "").Replace('_', ' ');
        var label = new System.Text.StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i]) &&
                (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) ||
                 char.IsUpper(name[i - 1]) && i + 1 < name.Length && char.IsLower(name[i + 1])))
                label.Append(' ');
            label.Append(name[i]);
        }
        return label.Length == 0 ? id : label.ToString().Trim();
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _closed = true;
        _spawnMap?.Close();
        _availability?.Close();
        _mapsWindow?.Close();
        _kit?.Close();
        _ui.OnClose -= OnClose;
        _ui.Close();
        base.Closed();
    }

    private CMUOperator? CurrentPlayer(OptionButton picker) =>
        picker.SelectedId >= 0 && picker.SelectedId < _state.Players.Count ? _state.Players[picker.SelectedId] :
        picker == _ui.Player ? _state.OfflineGms.ElementAtOrDefault(picker.SelectedId - _state.Players.Count) : null;

    private void Staff(CMUOperationAction action)
    {
        if (CurrentPlayer(_ui.Player) is { } player)
            SendMessage(new CMUOperationMessage(action) { Player = player.Id, Standing = _ui.Standing.Pressed });
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CMUOperationState snapshot)
            return;

        var previous = CurrentPlayer(_ui.Player);
        var invite = CurrentPlayer(_ui.Invite);
        var refreshTools = _revision < 0 || _state.Lobby != snapshot.Lobby;
        var updateUnits = refreshTools || snapshot.Govfor != _state.Govfor || snapshot.Opfor != _state.Opfor ||
            snapshot.Planet != _state.Planet || snapshot.GovforShip != _state.GovforShip || snapshot.OpforShip != _state.OpforShip;
        if (updateUnits || !_state.Drafts.SequenceEqual(snapshot.Drafts))
            _spawnMap?.Close();
        _state = snapshot;
        _availability?.Refresh(snapshot);
        _ui.Availability.Visible = snapshot.Pve;
        _ui.NoPlaytime.Visible = snapshot.Pve;
        _ui.GhostOffers.Visible = snapshot.Pve && !snapshot.Lobby;
        _ui.Pause.Visible = snapshot.Lobby && !snapshot.Paused;
        UpdateSpawnPoints();
        _ui.Exclusive.Visible = _ui.ExclusiveHelp.Visible = !snapshot.Pve;
        if (snapshot.Pve)
            _ui.Exclusive.Pressed = true;
        _ui.DraftMap.Visible = snapshot.CanDraft;
        _ui.QuickDraft.Visible = _ui.DraftHint.Visible = snapshot.CanDraft;
        UpdateDraftActions();
        if (!snapshot.CanDraft)
            _mapsWindow?.Close();
        if (_revision < 0)
        {
            var roster = CMUEventJobCatalog.GetJobs(_prototypes, snapshot.Pve);
            var variants = roster.GroupBy(job => (UnitJobName(job), job.RoundSide))
                .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet();
            _catalog = roster.ToDictionary(job => job.ID, job =>
                variants.Contains((UnitJobName(job), job.RoundSide))
                    ? $"{UnitJobName(job)} · {job.RoundSide} · {Readable(job.ID)}"
                    : $"{UnitJobName(job)} · {job.RoundSide}");
            _sides = roster.Select(job => job.RoundSide.ToString()).Distinct().Order().ToArray();
            _ui.SideFilter.AddItem(Loc.GetString("cmu-op-all-sides"), 0);
            for (var i = 0; i < _sides.Length; i++)
                _ui.SideFilter.AddItem(_sides[i], i + 1);
            _ui.SideFilter.SelectId(0);
        }
        if (updateUnits)
        {
            ShowForces();
            ShowJobs();
            if (_job.Length > 0)
            {
                ShowUnit(Selected(_ui.Unit, _units));
                _kit?.Close();
                PreviewGear();
                Render();
            }
        }
        if (snapshot.Events != null)
            _events.Update(snapshot.Events);
        if (_revision < 0 && snapshot.OpenEvents)
            _ui.Pages.CurrentTab = 4;
        if (refreshTools)
        {
            _ui.UseSpawns.Pressed = false;
            _ui.UseSpawns.Visible = !snapshot.Lobby;
            _ui.LiveControls.Visible = false;
            _ui.LiveHelp.SetMessage(Loc.GetString(snapshot.Lobby ? "cmu-op-live-lobby" : "cmu-op-live-help"));
            PickTool(0);
            PickTool(5);
        }
        _ui.Player.Clear();
        _ui.Invite.Clear();
        for (var i = 0; i < snapshot.Players.Count; i++)
        {
            var player = snapshot.Players[i];
            _ui.Player.AddItem(player.Standing ? $"★★ {player.Name}" : player.GameMaster ? $"★ {player.Name}" : player.Name, i);
            _ui.Invite.AddItem(player.Name, i);
        }
        _ui.Standing.Visible = snapshot.Pve;
        foreach (var offline in snapshot.OfflineGms)
            _ui.Player.AddItem($"★★ {offline.Name} · {Loc.GetString("cmu-pve-offline")}", _ui.Player.ItemCount);
        if (snapshot.Players.Count > 0)
        {
            _ui.Player.SelectId(Math.Max(0, snapshot.Players.Concat(snapshot.OfflineGms).ToList().FindIndex(p => p.Id == previous?.Id)));
            _ui.Invite.SelectId(Math.Max(0, snapshot.Players.FindIndex(p => p.Id == invite?.Id)));
        }
        _ui.AddPlayer.Disabled = _ui.Appoint.Disabled = _ui.Revoke.Disabled = snapshot.Players.Count == 0;
        _ui.StaffPanel.Visible = snapshot.CanAppoint;
        _ui.EndControls.Visible = !snapshot.Lobby;
        _ui.Phase.Text = Loc.GetString(!snapshot.Lobby ? "cmu-op-running" :
            snapshot.Paused ? "cmu-op-paused" : "cmu-op-counting");
        _ui.Pause.Disabled = !snapshot.Lobby || snapshot.Paused;
        _ui.Countdown.Disabled = _ui.Publish.Disabled = !snapshot.Lobby;
        if (_revision < 0 || _publishing && snapshot.Revision == _revision + 1 &&
            snapshot.Feedback == Loc.GetString("cmu-operation-saved"))
            LoadDraft();
        _publishing = false;
        UpdateAccess();
        UpdateReview();
        _ui.Feedback.SetMessage(FormattedMessage.FromUnformatted(_revision != snapshot.Revision
            ? Loc.GetString("cmu-operation-stale") : snapshot.Feedback));
    }

    private void LoadDraft()
    {
        _revision = _state.Revision;
        _ui.OperationName.Text = _state.OperationName;
        _ui.Briefing.Text = _state.Briefing;
        _ui.Exclusive.Pressed = _state.Exclusive;
        _draft.Clear();
        _draft.AddRange(_state.Roles);
        ResetEditor();
    }

    private void ShowJobs()
    {
        _ui.Jobs.Clear();
        _ui.JobId.Text = "";
        _ui.PickJob.Disabled = true;
        var side = _ui.SideFilter.SelectedId;
        var query = _ui.Search.Text.Trim();
        var unit = Selected(_ui.UnitFilter, _units);
        var canAdd = false;
        foreach (var (id, original) in _catalog.OrderBy(pair => pair.Value))
        {
            var job = _prototypes.Index<JobPrototype>(id);
            if (side > 0 && job.RoundSide.ToString() != _sides[side - 1] ||
                unit.Length > 0 && !CMUOperationUnits.Military(job))
                continue;
            var title = TitleFor(id, unit);
            var variant = CMUOperationUnits.Variant(_prototypes, job, unit.Length > 0 ? unit : DefaultUnit(job));
            if (!original.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !variant.ID.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                !title.Contains(query, StringComparison.OrdinalIgnoreCase))
                continue;
            var existing = _draft.Any(role => role.Job == id);
            var text = existing ? Loc.GetString("cmu-op-on-roster", ("job", title)) : title;
            canAdd |= !existing;
            _ui.Jobs.AddItem(Short(text, 57), metadata: id).TooltipText = $"{title} · {variant.ID}";
        }
        _ui.AddUnit.Disabled = unit.Length == 0 || side == 0 || !canAdd || _draft.Count >= 96;
        if (unit.Length > 0 && side == 0)
            _ui.JobId.Text = Loc.GetString("cmu-op-pick-side");
        _ui.AddUnit.ToolTip = Loc.GetString("cmu-op-add-unit-help");
        if (_ui.Jobs.Count == 0)
            _ui.JobId.Text = Loc.GetString("cmu-op-no-match");
    }

    private static string[] Fill(OptionButton picker, string[] values, string query, string selected = "")
    {
        picker.Clear();
        picker.AddItem(Loc.GetString("cmu-operation-default"), 0);
        var items = values.Where(value => value.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                Readable(value).Contains(query, StringComparison.OrdinalIgnoreCase))
            .Take(80).Append(selected).Prepend("").Distinct().ToArray();
        for (var i = 1; i < items.Length; i++)
            picker.AddItem(Short(Readable(items[i]), 29), i);
        picker.SelectId(Array.IndexOf(items, selected));
        return items;
    }

    private static string Selected(OptionButton picker, string[] source) =>
        picker.SelectedId >= 0 && picker.SelectedId < source.Length ? source[picker.SelectedId] : "";

    private void Edit(CMUOperationRole role)
    {
        _spawnMap?.Close();
        _job = role.Job;
        ShowUnit(role.Platoon);
        _ui.RolePicker.Visible = false;
        _ui.RoleEditor.Visible = true;
        _ui.RankSearch.Text = _ui.GearSearch.Text = "";
        _ranks = Fill(_ui.Rank, _grades, "", role.Rank);
        _gear = Fill(_ui.Gear, _kits, "", role.Gear);
        _kit?.Close();
        SetItems(role.Items);
        _ui.Limited.Pressed = role.Slots != -1;
        _ui.Slots.Value = Math.Max(role.Slots, 1);
        UpdateCapacity();
        UpdateJob();
        SetLanguages(role);
        _ui.Roster.Text = role.Roster;
        _ui.Minutes.Text = role.LockMinutes.ToString();
        _ui.NoPlaytime.Pressed = role.PlayMinutes == CMUOperationDefaults.NoPlaytime;
        _ui.Playtime.Editable = !_ui.NoPlaytime.Pressed;
        _ui.Playtime.Text = Math.Max(0, role.PlayMinutes).ToString(Invariant);
        _ui.Destination.SelectId((int) role.Destination);
        _ui.PosX.Text = role.X.ToString(Invariant);
        _ui.PosY.Text = role.Y.ToString(Invariant);
        UpdateAccess();
        UpdateDestination();
        _baseline = Fields();
    }

    private string[] Fields() =>
        [_job, _ui.Limited.Pressed ? _ui.Slots.Value.ToString(Invariant) : "-1", _ui.Roster.Text, _ui.Minutes.Text,
            _ui.NoPlaytime.Pressed ? CMUOperationDefaults.NoPlaytime.ToString(Invariant) : _ui.Playtime.Text,
            Selected(_ui.Rank, _ranks), Selected(_ui.Gear, _gear), _ui.Destination.SelectedId.ToString(),
            _ui.PosX.Text, _ui.PosY.Text, _itemEdits, Selected(_ui.Unit, _units), Languages(), _ui.OnlyLanguages.Pressed ? "1" : "0"];

    private void Save()
    {
        if (!Parse(Fields(), out var role) || _draft.Count >= 96 && _draft.All(entry => entry.Job != _job))
        {
            _ui.Feedback.SetMessage(Loc.GetString("cmu-op-invalid-role"));
            return;
        }
        _baseline = Fields();
        _ui.Feedback.SetMessage(Loc.GetString("cmu-op-in-draft"));
        var index = _draft.FindIndex(entry => entry.Job == role.Job);
        if (index < 0)
            _draft.Add(role);
        else
            _draft[index] = role;
        Render();
    }

    // Use the array overload. The params-span overload emits an inline array the launcher cannot verify.
    private static string Format(CMUOperationRole role) => string.Join("\t", new[]
    {
        role.Job, role.Slots.ToString(Invariant), role.Roster, role.LockMinutes.ToString(Invariant),
        role.PlayMinutes.ToString(Invariant), role.Rank, role.Gear, role.Destination.ToString(),
        role.X.ToString(Invariant), role.Y.ToString(Invariant), role.Items, role.Platoon, role.Languages, role.OnlyLanguages ? "1" : "0",
    });

    private void Import(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length > 65536)
        {
            Error();
            return;
        }
        var rows = new List<CMUOperationRole>();
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Parse(line.Split('\t', StringSplitOptions.TrimEntries), out var role) ||
                rows.Any(r => r.Job == role.Job) || rows.Count >= 96)
            {
                Error();
                return;
            }
            rows.Add(role);
        }
        _draft.Clear();
        _draft.AddRange(rows);
        ResetEditor();
        _ui.Pages.CurrentTab = 1;
    }

    private bool Parse(string[] cells, out CMUOperationRole role)
    {
        role = default!;
        if (cells.Length is < 2 or > 14 || !_catalog.ContainsKey(cells[0]))
            return false;
        string Field(int index, string fallback = "") => index < cells.Length && cells[index].Length > 0 ? cells[index] : fallback;
        if (!int.TryParse(cells[1], out var slots) || slots is not -1 and (< 1 or > 500) ||
            !int.TryParse(Field(3, "0"), out var duration) || duration is < 0 or > 1440 ||
            !int.TryParse(Field(4, "0"), out var playtime) || playtime is < CMUOperationDefaults.NoPlaytime or > 1000000 ||
            playtime == CMUOperationDefaults.NoPlaytime && !_state.Pve ||
            Field(13, "0") is not ("0" or "1") ||
            !CMUOperationLanguages.Valid(Field(12), Field(13) == "1", _prototypes) ||
            !CMUOperationKit.Valid(Field(10), _prototypes, _factory) ||
            Field(11) != "" && (!_state.Pve || !_units.Contains(Field(11)) ||
                !CMUOperationUnits.Military(_prototypes.Index<JobPrototype>(cells[0]))) ||
            Field(5) != "" && !_grades.Contains(Field(5)) || Field(6) != "" && !_kits.Contains(Field(6)) ||
            !Enum.TryParse<CMUDeployment>(Field(7, "Default"), true, out var place) || !Enum.IsDefined(place) ||
            !float.TryParse(Field(8, "0"), NumberStyles.Float, Invariant, out var x) || !float.IsFinite(x) ||
            !float.TryParse(Field(9, "0"), NumberStyles.Float, Invariant, out var y) || !float.IsFinite(y))
            return false;
        role = new CMUOperationRole(cells[0], slots, Field(2), duration, playtime, Field(5), Field(6), place, x, y, Field(10), Field(11), Field(12), Field(13) == "1");
        return true;
    }

    private void Render()
    {
        _ui.Draft.Clear();
        foreach (var role in _draft)
        {
            var title = TitleFor(role.Job, role.Platoon);
            var item = _ui.Draft.AddItem(Short(title.Split('·')[0].Trim(), 26));
            item.TooltipText = $"{title} ({role.Job})";
        }
        _ui.RosterTitle.Text = Loc.GetString("cmu-op-count", ("roles", _draft.Count));
        UpdateJob();
        UpdateReview();
    }

    private void Error() => _ui.Feedback.SetMessage(Loc.GetString("cmu-operation-invalid"));
}
