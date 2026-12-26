using System.Linq;
using Content.Client.GameTicking.Managers;
using Content.Client.Lobby;
using Content.Client.Players.PlayTimeTracking;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.Console;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUPveJoinWindow : DefaultWindow
{
    [Dependency] private ILocalizationManager _loc = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IClientConsoleHost _console = default!;
    [Dependency] private IClientPreferencesManager _preferences = default!;
    [Dependency] private JobRequirementsManager _requirements = default!;

    private readonly BoxContainer _entries = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 6 };
    private readonly ClientGameTicker _ticker;
    private readonly CMUEventAccessSystem _access;

    public CMUPveJoinWindow()
    {
        IoCManager.InjectDependencies(this);
        _ticker = _entities.System<ClientGameTicker>();
        _access = _entities.System<CMUEventAccessSystem>();
        Title = Loc.GetString("cmu-pve-join");
        MinSize = new(490, 345);
        Contents.AddChild(new ScrollContainer { HScrollEnabled = false, Margin = new Thickness(10), Children = { _entries } });
        _ticker.LobbyJobsAvailableUpdated += RefreshJobs;
        _ticker.LobbyLateJoinStatusUpdated += Refresh;
        _access.Updated += Refresh;
        _requirements.Updated += Refresh;
        OnClose += () =>
        {
            _ticker.LobbyJobsAvailableUpdated -= RefreshJobs;
            _ticker.LobbyLateJoinStatusUpdated -= Refresh;
            _access.Updated -= Refresh;
            _requirements.Updated -= Refresh;
        };
        Refresh();
    }

    private void RefreshJobs(IReadOnlyDictionary<NetEntity, Dictionary<ProtoId<JobPrototype>, int?>> jobs) => Refresh();

    private void Refresh()
    {
        _entries.RemoveAllChildren();
        if (_access.Board is not { Pve: true, Options.LateJoin: true } board || _ticker.DisallowedLateJoin)
        {
            _entries.AddChild(new Label { Text = Loc.GetString("cmu-pve-closed") });
            return;
        }

        var profile = _preferences.Preferences?.SelectedCharacter as HumanoidCharacterProfile;
        foreach (var role in board.Roles)
        {
            if (role.Locked || !role.LateAvailable || board.Options.Closed.Contains(role.Job) ||
                !_prototypes.TryIndex<JobPrototype>(role.Job, out var job) || !_requirements.IsAllowed(job, profile, out _))
                continue;
            foreach (var (station, jobs) in _ticker.JobsAvailable)
            {
                if (!jobs.TryGetValue(role.Job, out var slots) || slots is <= 0)
                    continue;
                var variant = CMUOperationUnits.Variant(_prototypes, job, role.Platoon);
                var title = _loc.TryGetString(variant.Name, out var name) ? name : variant.Name;
                var unit = role.Platoon.Length == 0 ? job.RoundSide.ToString() : role.Platoon;
                var panel = new CMUSection();
                var row = new BoxContainer { HorizontalExpand = true, SeparationOverride = 6 };
                row.AddChild(new Label { Text = $"{unit}  /  {title}", HorizontalExpand = true, ClipText = true, ToolTip = title });
                var join = new CMUActionButton { Text = Loc.GetString("cmu-pve-take"), Primary = true };
                join.OnPressed += _ =>
                {
                    _console.ExecuteCommand($"joingame {CommandParsing.Escape(role.Job)} {station}");
                    Close();
                };
                row.AddChild(join);
                panel.AddChild(row);
                _entries.AddChild(panel);
                break;
            }
        }
        if (_entries.ChildCount == 0)
            _entries.AddChild(new Label { Text = Loc.GetString("cmu-pve-none-open") });
    }
}
