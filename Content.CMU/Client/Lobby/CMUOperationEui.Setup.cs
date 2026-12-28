using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private void SetupDraft()
    {
        _ui.Starter.OnPressed += _ =>
        {
            foreach (var role in CMUOperationDefaults.MarineSquad())
            {
                if (_catalog.ContainsKey(role.Job) && _draft.All(entry => entry.Job != role.Job))
                    _draft.Add(role);
            }
            ResetEditor();
            _ui.Pages.CurrentTab = 1;
        };
        _ui.EmptyDraft.OnPressed += _ =>
        {
            _draft.Clear();
            ResetEditor();
            _ui.Pages.CurrentTab = 1;
        };
        _ui.ToRoles.OnPressed += _ => _ui.Pages.CurrentTab = 1;
        _ui.ToReview.OnPressed += _ => _ui.Pages.CurrentTab = 2;
        _ui.BackToRoles.OnPressed += _ => _ui.Pages.CurrentTab = 1;
        _ui.Pages.OnTabChanged += page =>
        {
            if (page == 2)
            {
                KeepChanges();
                UpdateReview();
            }
        };
        _ui.Draft.OnItemSelected += e =>
        {
            if (_draft[e.ItemIndex].Job != _job && KeepChanges())
                Edit(_draft[e.ItemIndex]);
        };
        _ui.Review.OnItemSelected += e =>
        {
            var index = e.ItemIndex;
            if (KeepChanges())
                Edit(_draft[index]);
            _ui.Pages.CurrentTab = 1;
        };
        _ui.NewRole.OnPressed += _ =>
        {
            if (KeepChanges())
                NewRole();
        };
        _ui.Slots.IsValid = value => value is >= 1 and <= 500;
        _ui.Slots.InitDefaultButtons();
        _ui.NoPlaytime.OnToggled += args => _ui.Playtime.Editable = !args.Pressed;
        _ui.Limited.OnToggled += _ => UpdateCapacity();
        string? pending = null;
        _ui.Jobs.OnItemSelected += e =>
        {
            pending = _ui.Jobs[e.ItemIndex].Metadata as string;
            _ui.PickJob.Disabled = pending == null;
            _ui.JobId.Text = pending ?? "";
            _ui.JobId.ToolTip = pending;
            _ui.PickJob.Text = Loc.GetString(_draft.Any(role => role.Job == pending) ? "cmu-op-edit-job" : "cmu-op-use-job");
        };
        _ui.PickJob.OnPressed += _ =>
        {
            if (pending == null)
                return;
            var role = _draft.FirstOrDefault(entry => entry.Job == pending) ??
                new CMUOperationRole(pending, -1, "", 0, 0, "", "", CMUDeployment.Default, 0, 0);
            var unit = Selected(_ui.UnitFilter, _units);
            Edit(role);
            if (unit.Length > 0)
            {
                _ui.Unit.SelectId(_ui.UnitFilter.SelectedId);
                UpdateJob();
                PreviewGear();
            }
        };
        _ui.SaveRole.OnPressed += _ => Save();
        _ui.RemoveRole.OnPressed += _ =>
        {
            _draft.RemoveAll(role => role.Job == _job);
            ResetEditor();
        };
        _ui.Roster.OnTextChanged += _ => UpdateAccess();
        _ui.OpenRole.OnPressed += _ =>
        {
            _ui.Roster.Text = "";
            UpdateAccess();
        };
        _ui.Destination.OnItemSelected += _ => UpdateDestination();
    }

    // Keep completed kit edits in the local draft when switching jobs. Publishing is always explicit.
    private bool KeepChanges()
    {
        if (_job.Length == 0 || _baseline.SequenceEqual(Fields()))
            return true;
        Save();
        return _baseline.SequenceEqual(Fields());
    }

    private void ResetEditor()
    {
        if (_draft.Count > 0)
            Edit(_draft[0]);
        else
            NewRole();
        Render();
    }

    private void NewRole()
    {
        _spawnMap?.Close();
        _kit?.Close();
        _ui.RoleOptions.CurrentTab = 0;
        _job = "";
        _ui.RoleEditor.Visible = false;
        _ui.RolePicker.Visible = true;
        _ui.Search.Text = "";
        _ui.UnitFilter.SelectId(0);
        _ui.SideFilter.SelectId(0);
        ShowJobs();
        UpdateJob();
        _baseline = Fields();
        if (_ui.Pages.CurrentTab == 1)
            _ui.Search.GrabKeyboardFocus();
    }

    private void UpdateCapacity()
    {
        _ui.Slots.Visible = _ui.Limited.Pressed;
        _ui.Unlimited.Visible = !_ui.Limited.Pressed;
    }

    private void UpdateJob()
    {
        _ui.Editing.Text = _job.Length > 0 ? TitleFor(_job, Selected(_ui.Unit, _units)) : "";
        _ui.Editing.ToolTip = _job;
        _ui.SaveRole.Disabled = _job.Length == 0;
        _ui.RemoveRole.Disabled = _draft.All(role => role.Job != _job);
    }

    private void UpdateDestination()
    {
        var place = _ui.Destination.SelectedId;
        _spawnMap?.Close();
        _ui.Coords.Visible = place != 0;
        UpdateSpawnButton();
        _ui.SpawnHelp.SetMessage(Loc.GetString(place switch
        {
            0 => "cmu-op-normal",
            1 => "cmu-op-planet",
            _ => "cmu-op-ship",
        }));
    }

    private string AccessLabel(string roster)
    {
        if (string.IsNullOrWhiteSpace(roster))
            return Loc.GetString("cmu-operation-available");
        var names = roster.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(id => _state.Players.FirstOrDefault(player => player.Id.ToString() == id)?.Name ?? id);
        return Loc.GetString("cmu-op-reserved", ("names", string.Join(", ", names)));
    }

    private void UpdateAccess()
    {
        _ui.Minutes.Editable = !string.IsNullOrWhiteSpace(_ui.Roster.Text);
        if (!_ui.Minutes.Editable)
            _ui.Minutes.Text = "0";
        _ui.Allowed.SetMessage(FormattedMessage.FromUnformatted(AccessLabel(_ui.Roster.Text)));
    }

    private void UpdateReview()
    {
        _ui.ReviewTitle.Text = Loc.GetString(_ui.Exclusive.Pressed ? "cmu-op-only" : "cmu-op-other",
            ("count", _draft.Count));
        _ui.ReviewBriefing.SetMessage(FormattedMessage.FromUnformatted(_ui.Briefing.Text));
        _ui.Review.Clear();
        foreach (var role in _draft)
        {
            var gear = role.Items.Length > 0 ? Loc.GetString("cmu-op-custom") :
                role.Gear.Length > 0 ? role.Gear : Loc.GetString("cmu-op-personal");
            var spawn = Loc.GetString($"cmu-operation-place-{(int) role.Destination}");
            if (role.Destination != CMUDeployment.Default)
                spawn += $" ({role.X}, {role.Y})";
            var limit = role.Slots == -1 ? Loc.GetString("cmu-op-unlimited") : $"× {role.Slots}";
            var access = AccessLabel(role.Roster);
            if (role.PlayMinutes == CMUOperationDefaults.NoPlaytime)
                access += "  ·  " + Loc.GetString("cmu-pve-no-playtime");
            var details = $"{TitleFor(role.Job, role.Platoon)} {limit}  ·  {access}  ·  {gear}  ·  {spawn}  {role.Rank}";
            _ui.Review.AddItem(Short(details, 91)).TooltipText = details;
        }
        var stale = _revision != _state.Revision;
        var unsaved = _job.Length != 0 && (!_baseline.SequenceEqual(Fields()) || _draft.All(role => role.Job != _job));
        var changed = !_draft.SequenceEqual(_state.Roles) || _ui.Exclusive.Pressed != _state.Exclusive ||
            _ui.OperationName.Text.Trim() != _state.OperationName || _ui.Briefing.Text.Trim() != _state.Briefing;
        var invalid = _draft.Count == 0 && (_ui.Exclusive.Pressed || _state.Pve);
        _ui.NextStep.SetMessage(Loc.GetString(!_state.Lobby ? "cmu-op-running" : stale ? "cmu-operation-stale" :
            unsaved ? "cmu-op-unsaved" : invalid ? "cmu-op-need-role" :
            changed ? "cmu-op-not-published" : "cmu-op-ready"));
        _ui.Publish.Disabled = !_state.Lobby || stale || unsaved || invalid || !changed || _publishing;
        _ui.Countdown.Disabled = !_state.Lobby || stale || unsaved || invalid || changed || _publishing;
        if (_state.Pve && !_ui.SetForces.Disabled)
        {
            _ui.Countdown.Disabled = true;
            _ui.NextStep.SetMessage(Loc.GetString("cmu-op-forces-pending"));
        }
    }
}
