using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private CMUSquadPlanner? _availability;

    private void OpenAvailability()
    {
        if (_availability != null)
        {
            _availability.MoveToFront();
            return;
        }

        var window = new CMUSquadPlanner(_state, role => TitleFor(role.Job, role.Platoon), SendMessage);
        _availability = window;
        window.OnClose += () => _availability = null;
        window.OpenCentered();
    }
}

public sealed class CMUSquadPlanner : DefaultWindow
{
    private sealed record Row(string Original, LineEdit NameField, CheckBox Capped, SpinBox Limit,
        OptionButton Intake, Label Members)
    {
        public CMUPveSquad Read() => new(NameField.Text.Trim(), Capped.Pressed ? Limit.Value : 0,
            (CMUSquadIntake) Intake.SelectedId);
    }

    private sealed record JobRow(BoxContainer Line, CheckBox Allow, int Base, SpinBox Extra, Label Result);

    private readonly List<Row> _rows = new();
    private readonly Dictionary<string, JobRow> _roles = new();
    private readonly Label _capacity = Caption("", 112);
    private readonly CheckBox _late = new() { Text = Loc.GetString("cmu-pve-allow") };
    private readonly CheckBox _timed = new() { Text = Loc.GetString("cmu-squads-timed") };
    private readonly SpinBox _minutes = Number(30, 1440);
    private readonly Label _hint = new() { ClipText = true, HorizontalExpand = true };
    private readonly CMUActionButton _apply = Button("cmu-squads-save");
    private readonly int _revision;
    private readonly int _version;
    private CMUOperationState _state;

    private static SpinBox Number(int initial, int max, int min = 1)
    {
        var box = new SpinBox { MinWidth = 108, MaxWidth = 108, Value = initial, IsValid = n => n >= min && n <= max };
        box.InitDefaultButtons();
        return box;
    }

    private static CMUActionButton Button(string key) => new() { Text = Loc.GetString(key) };
    private static BoxContainer Stack() => new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 7 };
    private static BoxContainer Line() => new() { SeparationOverride = 8 };
    private static Label Caption(string text, int width) => new()
    {
        Text = text, MinWidth = width, MaxWidth = width, ClipText = true, FontColorOverride = Color.FromHex("#A9C6D0"),
    };

    public CMUSquadPlanner(CMUOperationState state, Func<CMUOperationRole, string> title, Action<CMUOperationMessage> send)
    {
        Title = Loc.GetString("cmu-pve-controls");
        MinSize = new(740, 500);
        _state = state;
        _revision = state.Revision;
        _version = state.Options.Revision;
        var root = Stack();
        root.Margin = new Thickness(10);
        Contents.AddChild(root);
        var nav = Line();
        var teams = Button("cmu-pve-squad-pick");
        var late = Button("cmu-squads-late-tab");
        teams.HorizontalExpand = late.HorizontalExpand = true;
        nav.AddChild(teams);
        nav.AddChild(late);
        root.AddChild(nav);
        var setup = Stack();
        var joining = Stack();
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, Children = { setup, joining } };
        root.AddChild(scroll);
        void Switch(bool first)
        {
            teams.Primary = setup.Visible = first;
            late.Primary = joining.Visible = !first;
        }
        teams.OnPressed += _ => Switch(true);
        late.OnPressed += _ => Switch(false);
        Switch(true);
        BuildSide(setup, true);
        BuildSide(setup, false);
        setup.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-squads-note"), MaxWidth = 690 });
        BuildLateJoin(joining, title);
        var footer = Line();
        _apply.Primary = true;
        _apply.MinWidth = 142;
        _apply.OnPressed += _ =>
        {
            var options = new CMUPveOptions
            {
                Revision = _version,
                GovSquads = _rows.Take(3).Select(r => r.Read()).ToArray(),
                OpSquads = _rows.Skip(3).Select(r => r.Read()).ToArray(),
                LateJoin = _late.Pressed, CloseAfterMinutes = _timed.Pressed ? _minutes.Value : 0,
                Closed = _roles.Where(p => !p.Value.Allow.Pressed).Select(p => p.Key).ToList(),
                ExtraSlots = _roles.Where(p => p.Value.Extra.Value > 0)
                    .ToDictionary(p => p.Key, p => p.Value.Extra.Value),
            };
            send(new CMUOperationMessage(CMUOperationAction.SetAvailability) { Revision = _revision, Options = options });
            Close();
        };
        var cancel = Button("cmu-squads-cancel");
        cancel.OnPressed += _ => Close();
        footer.AddChild(_hint);
        footer.AddChild(cancel);
        footer.AddChild(_apply);
        root.AddChild(footer);
        Refresh(state);
    }

    private void BuildSide(BoxContainer parent, bool gov)
    {
        var id = gov ? "gov" : "op";
        var stack = Stack();
        parent.AddChild(new CMUSection { Children = { stack } });
        var head = Line();
        head.AddChild(new Label { Text = Loc.GetString("cmu-op-" + id), MinWidth = 85,
            FontColorOverride = Color.FromHex(gov ? "#8ED4FF" : "#FFB189") });
        head.AddChild(new Label { Text = Loc.GetString("cmu-squads-display"), HorizontalExpand = true, ClipText = true });
        head.AddChild(Caption(Loc.GetString("cmu-squads-size"), 146));
        head.AddChild(Caption(Loc.GetString("cmu-squads-intake"), 169));
        head.AddChild(Caption(Loc.GetString("cmu-squads-members"), 85));
        stack.AddChild(head);
        for (var i = 0; i < 3; i++)
        {
            var rule = _state.Options.Squads(gov)[i];
            var original = Loc.GetString($"cmu-pve-{id}-{i}");
            var row = Line();
            row.AddChild(Caption(original, 85));
            var name = new LineEdit { Text = rule.Name, PlaceHolder = original, HorizontalExpand = true,
                IsValid = text => text.Length <= CMUPveSquad.MaxLength };
            row.AddChild(name);
            var capped = new CheckBox { Pressed = rule.Limit > 0, ToolTip = Loc.GetString("cmu-squads-size") };
            var size = Number(rule.Limit == 0 ? 8 : rule.Limit, CMUPveSquad.MaxSize);
            var unlimited = Button("cmu-op-unlimited");
            unlimited.MinWidth = unlimited.MaxWidth = 108;
            unlimited.OnPressed += _ => { capped.Pressed = true; Sync(); };
            var group = Line();
            group.MinWidth = group.MaxWidth = 146;
            group.AddChild(capped);
            group.AddChild(size);
            group.AddChild(unlimited);
            row.AddChild(group);
            var intake = new OptionButton { MinWidth = 169, MaxWidth = 169 };
            for (var m = 0; m < 4; m++)
                intake.AddItem(Loc.GetString($"cmu-squads-intake-{m}"), m);
            intake.SelectId((int) rule.Intake);
            row.AddChild(intake);
            var count = Caption("", 85);
            row.AddChild(count);
            _rows.Add(new Row(original, name, capped, size, intake, count));
            void Sync()
            {
                unlimited.Visible = !capped.Pressed;
                size.Visible = capped.Pressed;
                ValidatePlan();
            }
            size.ValueChanged += _ => ValidatePlan();
            capped.OnToggled += _ => Sync();
            name.OnTextChanged += _ => ValidatePlan();
            intake.OnItemSelected += args => { intake.SelectId(args.Id); ValidatePlan(); };
            Sync();
            stack.AddChild(row);
        }
    }

    private void BuildLateJoin(BoxContainer parent, Func<CMUOperationRole, string> title)
    {
        var settings = Line();
        _late.Pressed = _state.Options.LateJoin;
        _late.HorizontalExpand = true;
        _timed.Pressed = _state.Options.CloseAfterMinutes > 0;
        if (_timed.Pressed)
            _minutes.Value = _state.Options.CloseAfterMinutes;
        settings.AddChild(_late);
        settings.AddChild(_timed);
        settings.AddChild(_minutes);
        settings.AddChild(new Label { Text = Loc.GetString("cmu-squads-minutes") });
        parent.AddChild(new CMUSection { Children = { settings } });
        parent.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-squads-late-note"), MaxWidth = 685 });
        var tools = Line();
        var search = new LineEdit { PlaceHolder = Loc.GetString("cmu-operation-search"), HorizontalExpand = true };
        tools.AddChild(search);
        foreach (var allow in new[] { true, false })
        {
            var all = Button(allow ? "cmu-squads-allow-shown" : "cmu-squads-block-shown");
            all.OnPressed += _ =>
            {
                foreach (var role in _roles.Values)
                    if (role.Line.Visible)
                        role.Allow.Pressed = allow;
                ValidatePlan();
            };
            tools.AddChild(all);
        }
        parent.AddChild(tools);
        var list = Stack();
        var head = Line();
        head.AddChild(new Label { Text = Loc.GetString("cmu-squads-job"), HorizontalExpand = true, ClipText = true });
        head.AddChild(Caption(Loc.GetString("cmu-squads-base"), 84));
        head.AddChild(Caption(Loc.GetString("cmu-squads-extra"), 108));
        head.AddChild(_capacity);
        list.AddChild(head);
        foreach (var role in _state.Roles)
        {
            var label = title(role);
            var line = Line();
            var check = new CheckBox { Text = label, HorizontalExpand = true,
                ToolTip = label, Pressed = !_state.Options.Closed.Contains(role.Job) };
            check.Label.HorizontalExpand = check.Label.ClipText = true;
            line.AddChild(check);
            line.AddChild(Caption(role.Slots < 0 ? "∞" : role.Slots.ToString(), 84));
            var extra = Number(_state.Options.ExtraSlots.GetValueOrDefault(role.Job), CMUPveOptions.MaxExtraSlots, 0);
            extra.Name = "ExtraSlots" + role.Job;
            if (role.Slots < 0)
                line.AddChild(Caption(Loc.GetString("cmu-op-unlimited"), 108));
            else
                line.AddChild(extra);
            var result = Caption("", 112);
            line.AddChild(result);
            _roles.Add(role.Job, new JobRow(line, check, role.Slots, extra, result));
            check.OnToggled += _ => ValidatePlan();
            extra.ValueChanged += _ => ValidatePlan();
            list.AddChild(line);
        }
        parent.AddChild(new CMUSection { Children = { list } });
        search.OnTextChanged += _ =>
        {
            foreach (var (job, row) in _roles)
                row.Line.Visible = (job + " " + row.Allow.Text).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
        };
        _minutes.ValueChanged += _ => ValidatePlan();
        _timed.OnToggled += _ => ValidatePlan();
        _late.OnToggled += _ => ValidatePlan();
    }

    public void Refresh(CMUOperationState state)
    {
        _state = state;
        ValidatePlan();
    }

    private void ValidatePlan()
    {
        if (_rows.Count < 6)
            return;
        _minutes.LineEditControl.Editable = _timed.Pressed;
        _minutes.SetButtonDisabled(!_timed.Pressed);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var valid = true;
        for (var i = 0; i < _rows.Count; i++)
        {
            if (i == 3)
                names.Clear();
            var row = _rows[i];
            var rule = row.Read();
            var members = _state.SquadMembers[i];
            var name = rule.Name.Length > 0 ? rule.Name : row.Original;
            valid &= rule.Valid() && names.Add(name);
            row.Members.Text = rule.Limit > 0 ? $"{members} / {rule.Limit}" : $"{members} / ∞";
            row.Members.FontColorOverride = Color.FromHex(rule.Intake == CMUSquadIntake.Off ? "#8997A0" :
                rule.Limit > 0 && members >= rule.Limit ? "#FFB189" : "#8FD9CD");
        }
        _capacity.Text = Loc.GetString(_state.Lobby ? "cmu-squads-total" : "cmu-squads-free");
        var slotsValid = true;
        foreach (var (job, row) in _roles)
        {
            var delta = row.Extra.Value - _state.Options.ExtraSlots.GetValueOrDefault(job);
            var free = _state.OpenSlots.GetValueOrDefault(job, -1);
            var missing = !_state.Lobby && !_state.OpenSlots.ContainsKey(job);
            var unlimited = row.Base < 0 || !_state.Lobby && free < 0;
            var next = _state.Lobby ? row.Base + row.Extra.Value : (long) free + delta;
            var invalid = delta != 0 && (unlimited || next is < 0 or > int.MaxValue);
            slotsValid &= !invalid;
            row.Extra.LineEditControl.Editable = !unlimited;
            row.Extra.SetButtonDisabled(unlimited);
            row.Result.Text = missing ? "—" : unlimited ? "∞" : invalid ? Loc.GetString("cmu-squads-taken") :
                _state.Lobby || delta == 0 ? next.ToString() : $"{free} → {next}";
            row.Result.FontColorOverride = Color.FromHex(invalid ? "#FFB189" :
                row.Allow.Pressed && _late.Pressed ? "#8FD9CD" : "#8997A0");
        }

        var stale = _state.Revision != _revision || _state.Options.Revision != _version;
        _apply.Disabled = !valid || !slotsValid || stale;
        var expired = _state.LateJoinExpired && _timed.Pressed && _minutes.Value == _state.Options.CloseAfterMinutes;
        _hint.Text = Loc.GetString(stale ? "cmu-squads-stale" : !valid ? "cmu-pve-invalid-squad-name" :
            !slotsValid ? "cmu-squads-extra-invalid" : !_late.Pressed ? "cmu-pve-closed" : expired ? "cmu-squads-expired" : "cmu-squads-allowed",
            ("count", _roles.Values.Count(r => r.Allow.Pressed)), ("total", _roles.Count));
        _hint.ToolTip = _hint.Text;
        _hint.FontColorOverride = Color.FromHex(_apply.Disabled ? "#FFB189" : "#BDD6DE");
    }
}
