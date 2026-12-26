using Content.Client.Lobby.UI;
using Content.Client.Lobby;
using Content.Shared.Preferences;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUEventAccessSystem
{
    [Dependency] private IClientPreferencesManager _preferences = default!;
    private CMUOperationBoard? _board;
    private DefaultWindow? _boardWindow;
    public CMUOperationBoard? Board => _board;
    public bool HasOperation => _board != null;

    internal List<LobbyHighJobPreviewEntry>? PvePreview()
    {
        if (_board is not { Pve: true })
            return null;
        if (_board.Selected is { } selected && _prototypes.TryIndex<JobPrototype>(selected, out var job))
        {
            // A collection expression here emits CollectionsMarshal.SetCount, unavailable in the client sandbox.
            return new List<LobbyHighJobPreviewEntry> { new(job, new[] { Loc.GetString("cmu-pve-tab") }) };
        }
        return [];
    }

    private void OnBoard(CMUOperationBoard board)
    {
        _board = !board.Pve && board.Roles.Count == 0 && board.Briefing.Length == 0 ? null : board;
        if (_board == null)
            _boardWindow?.Close();
        else if (_boardWindow != null)
            RenderBriefing();
        _requirements.RefreshEventAccess();
        Updated?.Invoke();
    }

    public void ChooseOperationRole(string? job, JobPriority priority = JobPriority.High) =>
        RaiseNetworkEvent(new CMUChooseOperationRole(job, priority));

    internal BoxContainer PriorityButtons(CMUOperationListing role, bool allowed)
    {
        var row = new BoxContainer { SeparationOverride = 3 };
        foreach (var priority in new[] { JobPriority.High, JobPriority.Medium, JobPriority.Low, JobPriority.Never })
        {
            var button = new CMUActionButton
            {
                Text = Loc.GetString($"humanoid-profile-editor-job-priority-{priority.ToString().ToLowerInvariant()}-button"),
                ToggleMode = true,
                Pressed = allowed && role.Priority == priority,
                Disabled = !allowed && (role.Priority == JobPriority.Never || priority != JobPriority.Never),
                MinWidth = 55,
            };
            button.OnPressed += _ =>
            {
                button.Pressed = role.Priority == priority;
                ChooseOperationRole(role.Job, priority);
            };
            row.AddChild(button);
        }
        return row;
    }

    public void OpenBriefing()
    {
        if (_board == null)
            return;
        if (_boardWindow != null)
        {
            _boardWindow.MoveToFront();
            return;
        }
        _boardWindow = new DefaultWindow { Title = Loc.GetString("cmu-operation-board"), MinSize = new(590, 430) };
        _boardWindow.OnClose += () => _boardWindow = null;
        RenderBriefing();
        _boardWindow.OpenCentered();
    }

    private void RenderBriefing()
    {
        if (_boardWindow == null || _board == null)
            return;
        _boardWindow.Contents.RemoveAllChildren();
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 9, Margin = new Thickness(10) };
        _boardWindow.Contents.AddChild(column);
        var briefing = new RichTextLabel { MaxWidth = 550 };
        briefing.SetMessage(FormattedMessage.FromUnformatted(_board.Briefing));
        briefing.Visible = _board.Briefing.Length > 0;
        column.AddChild(briefing);
        var help = new RichTextLabel { MaxWidth = 550 };
        help.SetMessage(Loc.GetString(_board.Pve ? "cmu-pve-help" : _board.Exclusive ? "cmu-operation-limited" : "cmu-operation-open"));
        column.AddChild(help);
        var scroll = new ScrollContainer { VerticalExpand = true, HScrollEnabled = false };
        var roles = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, HorizontalExpand = true };
        scroll.AddChild(roles);
        column.AddChild(scroll);
        foreach (var role in _board.Roles)
        {
            if (!_prototypes.TryIndex<JobPrototype>(role.Job, out var job))
                continue;
            if (_board.Pve)
            {
                var allowed = !role.Locked && _requirements.IsAllowed(job,
                    _preferences.Preferences?.SelectedCharacter as HumanoidCharacterProfile, out _);
                var row = new BoxContainer { SeparationOverride = 6 };
                var unit = CMUOperationUnits.Variant(_prototypes, job, role.Platoon);
                var title = Loc.TryGetString(unit.Name, out var text) ? text : unit.Name;
                if (role.Platoon.Length > 0)
                    title = $"{role.Platoon}  /  {title}";
                var name = allowed ? title : Loc.GetString("cmu-pve-locked-role", ("role", title));
                row.AddChild(new Label { Text = name, ClipText = true, HorizontalExpand = true, ToolTip = name });
                row.AddChild(PriorityButtons(role, allowed));
                var panel = new CMUSection { Margin = new Thickness(0, 0, 0, 5) };
                panel.AddChild(row);
                roles.AddChild(panel);
                continue;
            }
            var selected = _board.Selected == role.Job;
            var button = new Button
            {
                Text = Loc.GetString("cmu-operation-entry", ("count", role.Slots < 0 ? "∞" : role.Slots.ToString()), ("name", job.LocalizedName),
                    ("side", job.RoundSide.ToString()), ("minutes", role.PlayMinutes),
                    ("status", Loc.GetString(role.Locked ? "cmu-operation-locked" : selected ?
                        "cmu-operation-selected" : role.Reserved ? "cmu-operation-invited" : "cmu-operation-available"))),
                ToolTip = job.ID,
                Disabled = role.Locked || selected,
            };
            button.OnPressed += _ => ChooseOperationRole(role.Job);
            roles.AddChild(button);
        }
        var clear = new CMUActionButton { Text = Loc.GetString(_board.Pve ? "cmu-pve-clear" : "cmu-operation-preferences"), Disabled = _board.Selected == null };
        clear.OnPressed += _ => ChooseOperationRole(null);
        column.AddChild(clear);
    }
}
