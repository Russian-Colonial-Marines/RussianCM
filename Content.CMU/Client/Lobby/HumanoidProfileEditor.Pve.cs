using Content.Client.CMU14.Lobby;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Content.Shared.Clothing;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class HumanoidProfileEditor
{
    private int PveTabIndex => PveTab.GetPositionInParent();

    private void ConfigureJobLoadout(JobPrototype job, Button loadoutButton)
    {
        var (loadoutKey, loadoutProto) = LoadoutSystem.GetJobLoadoutInfo(job.ID, _prototypeManager);
        if (loadoutProto == null)
        {
            loadoutButton.Disabled = true;
        }
        else
        {
            loadoutButton.OnPressed += _ =>
            {
                RoleLoadout? loadout = null;
                if (Profile?.Loadouts.TryGetValue(loadoutKey, out var existing) == true)
                    loadout = existing.Clone();

                if (loadout == null)
                {
                    loadout = new RoleLoadout(loadoutProto.ID);
                    loadout.SetDefault(Profile, _playerManager.LocalSession, _prototypeManager);
                }

                OpenLoadout(job, loadout, loadoutProto);
            };
        }
    }

    private void ConfigureJobRank(JobPrototype job, Button rankButton)
    {
        var rankEntry = BuildRankPreferenceJobEntry(job);
        rankButton.Disabled = rankEntry == null;
        rankButton.OnPressed += _ => OpenRankPreferenceWindowForJob(job, rankEntry);
    }

    private void RefreshPveRoles()
    {
        var board = EventAccess.Board;
        var pve = board is { Pve: true };
        if (TabContainer.GetTabVisible(PveTabIndex) != pve)
            _openFolder = null;
        TabContainer.SetTabVisible(PveTabIndex, pve);
        for (var i = InsurgencyTabIndex; i <= ForceOnForceTabIndex; i++)
            TabContainer.SetTabVisible(i, !pve);
        if (pve && TabContainer.CurrentTab is >= InsurgencyTabIndex and <= ForceOnForceTabIndex)
            TabContainer.CurrentTab = PveTabIndex;
        else if (!pve && TabContainer.CurrentTab == PveTabIndex)
            TabContainer.CurrentTab = IdentitySheet.GetPositionInParent();

        PveJobs.RemoveAllChildren();
        if (board is not { Pve: true })
            return;

        var ticker = _entManager.System<Content.Client.GameTicking.Managers.ClientGameTicker>();
        PveTitle.Text = Loc.GetString(ticker.IsGameStarted ? "cmu-pve-title" :
            !ticker.AreWeReady ? "cmu-pve-not-ready" : board.Selected == null ? "cmu-pve-no-choice" : "cmu-pve-ready");
        PveBriefing.Visible = board.Briefing.Length != 0;
        PveBriefing.SetMessage(FormattedMessage.FromUnformatted(board.Briefing));
        ClearPveChoice.Disabled = board.Selected == null;
        foreach (var role in board.Roles)
        {
            if (_prototypeManager.TryIndex<JobPrototype>(role.Job, out var job))
                AddPveRole(job, role);
        }
    }

    private void AddPveRole(JobPrototype job, CMUOperationListing role)
    {
        var allowed = _requirements.IsAllowed(job, Profile, out var reason) && !role.Locked && role.StartAvailable;
        var card = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
            Margin = new Thickness(8, 6),
        };
        var row = new BoxContainer { SeparationOverride = 5 };
        var variant = CMUOperationUnits.Variant(_prototypeManager, job, role.Platoon);
        var name = variant == job ? LobbyHighJobPreview.GetDisplayJobName(job) :
            Loc.TryGetString(variant.Name, out var localized) ? localized : variant.Name;
        if (role.Platoon.Length > 0)
            row.AddChild(new Label { Text = role.Platoon, FontColorOverride = Color.FromHex("#7DE1AD"),
                MinWidth = 68, MaxWidth = 96, ClipText = true, ToolTip = role.Platoon });
        if (role.Reserved && !role.Locked)
            name = Loc.GetString("cmu-pve-invited", ("role", name));
        if (role.Destination != CMUDeployment.Default)
            name += " · " + Loc.GetString($"cmu-operation-place-{(int) role.Destination}");
        row.AddChild(new Label { Text = name, ToolTip = $"{name} · {job.ID}", ClipText = true, HorizontalExpand = true });
        var why = new RichTextLabel { Visible = false };
        if (!allowed)
        {
            var show = new Button { Text = Loc.GetString("cmu-pve-why"), ToggleMode = true };
            show.OnToggled += args => why.Visible = args.Pressed;
            row.AddChild(show);
            why.SetMessage(!role.StartAvailable && !role.Locked
                ? FormattedMessage.FromUnformatted(Loc.GetString("cmu-squads-no-start")) : role.Locked ? FormattedMessage.FromUnformatted(Loc.GetString(
                role.Reserved ? "cmu-pve-reserved" : role.PlayMinutes > 0 ? "cmu-pve-requirements" : "cmu-event-job-locked",
                ("minutes", role.PlayMinutes))) : reason!);
        }
        row.AddChild(EventAccess.PriorityButtons(role, allowed));
        var gear = new Button { Text = Loc.GetString("loadout-window") };
        if (role.PersonalGear)
        {
            ConfigureJobLoadout(job, gear);
            if (gear.Disabled)
                gear.Text = Loc.GetString("cmu-pve-standard");
        }
        else
        {
            gear.Text = Loc.GetString("cmu-pve-gm-kit");
            gear.Disabled = true;
        }
        row.AddChild(gear);
        var rank = new Button { Text = Loc.GetString("cmu14-rank-preference-button") };
        if (role.Rank.Length == 0)
            ConfigureJobRank(job, rank);
        else
        {
            rank.Text = Loc.GetString("cmu-pve-gm-rank");
            rank.ToolTip = role.Rank;
            rank.Disabled = true;
        }
        row.AddChild(rank);
        card.AddChild(row);
        if (role.GearIcons.Count > 0)
        {
            var kit = new BoxContainer { SeparationOverride = 5 };
            CMUKitIcons.Fill(kit, role.GearIcons, _sprite, _prototypeManager);
            card.AddChild(kit);
        }
        if (!allowed)
            card.AddChild(why);
        CrtLobbyTheme.Apply(card);
        var panel = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat
            {
                BackgroundColor = Color.FromHex(allowed ? "#0C2119" : "#0C1713"),
                BorderColor = Color.FromHex(!allowed ? "#3A514B" : role.Priority == JobPriority.High ? "#71F9AF" : "#278659"),
                BorderThickness = new Thickness(3, 0, 0, 0),
            },
            Margin = new Thickness(0, 0, 0, 4),
        };
        panel.AddChild(card);
        PveJobs.AddChild(panel);
    }
}
