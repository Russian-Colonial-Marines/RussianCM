using System.Linq;
using CMUSquadPreset = Content.Client.CMU14.Expeditions.CMUSquadPreset;
using Robust.Shared.ContentPack;
using Content.Client.Lobby.UI;
using Content.Client.Players.PlayTimeTracking;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using OperationWindow = Content.Client.CMU14.Lobby.CMUOperationWindow;
using SquadWindow = Content.Client.CMU14.Expeditions.CMUSquadPanelWindow;
using Content.IntegrationTests.Fixtures;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.Lobby;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.TacticalMap.Reconstruction;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server.Spawners.Components;
using Content.Server.Station.Systems;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Lobby;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Console;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using ClientAccess = Content.Client.CMU14.Lobby.CMUEventAccessSystem;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMUEventLobbyTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    private const string GovforJob = "CMUEventTestGovfor";
    private const string OpforJob = "CMUEventTestOpfor";
    private const string OfficerJob = "CMUEventTestOfficer";
    private static readonly ProtoId<GameMapPrototype> StationMap = "CMUEventTestStation";

    [TestPrototypes]
    private const string Prototypes = """
- type: playTimeTracker
  id: CMUEventTestPlaytime

- type: job
  id: CMUEventTestGovfor
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Govfor
  roundRole: CMUEventTestRifleman

- type: job
  id: CMUEventTestOpfor
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Opfor
  roundRole: CMUEventTestRifleman

- type: job
  id: CMUEventTestOfficer
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Opfor
  roundRole: CMUEventTestCommander

- type: job
  id: CMUEventTestTimed
  name: cmu-event-code-title
  playTimeTracker: CMUEventTestPlaytime
  roundSide: Govfor
  roundRole: CMUEventTestRifleman
  requirements:
  - !type:OverallPlaytimeRequirement
    time: 36000
  - !type:AgeRequirement
    requiredAge: 18

- type: entity
  id: CMUEventTestPlanet
  components:
  - type: RMCPlanetMapPrototype
    mapId: CMUEventTestStation

- type: gameMap
  id: CMUEventTestStation
  minPlayers: 0
  mapName: Event test
  mapPath: /Maps/Test/empty.yml
  stations:
    Empty:
      mapNameTemplate: Event test
      stationProto: StandardNanotrasenStation
      components:
      - type: StationJobs
        availableJobs:
          CMUEventTestGovfor: [2, 2]
          CMUEventTestOpfor: [2, 2]
          CMUEventTestOfficer: [1, 1]
""";

    private EntityUid CreateStation()
    {
        var map = SProtoMan.Index(StationMap);
        return SEntMan.System<StationSystem>().InitializeNewStation(map.Stations["Empty"], null, "Event test", map);
    }

    [Test]
    public async Task PveWaiverOnlyRemovesJobTimersWhilePublished()
    {
        const string job = "CMUEventTestTimed";
        var role = new CMUOperationRole(job, 1, "", 0, CMUOperationDefaults.NoPlaytime, "", "", CMUDeployment.Default, 0, 0);
        void Check(SharedRoleSystem roles, bool timed)
        {
            var requirements = roles.GetRoleRequirements(new ProtoId<JobPrototype>(job))!;
            Assert.That(requirements.OfType<OverallPlaytimeRequirement>().Any(), Is.EqualTo(timed));
            Assert.That(requirements.OfType<AgeRequirement>().Any(), Is.True);
        }
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var roles = SEntMan.System<SharedRoleSystem>();
            var plan = new CMUOperationMessage(CMUOperationAction.Publish) { Revision = access.Revision, Roles = [role] };
            Assert.That(access.TryPublish(plan, out _), Is.False);
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Check(roles, true);
            plan.Revision = access.Revision;
            plan.Roles = [role with { PlayMinutes = -2 }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            plan.Roles = [role];
            Assert.That(access.TryPublish(plan, out var message), Is.True, message);
            Assert.That(access.CanAccessJob(ServerSession!.UserId, job), Is.True);
            Check(roles, false);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Check(CEntMan.System<SharedRoleSystem>(), false));
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            Assert.That(access.TryPublish(new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision, Roles = [role with { PlayMinutes = 0 }],
            }, out var message), Is.True, message);
            Check(SEntMan.System<SharedRoleSystem>(), true);
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Check(CEntMan.System<SharedRoleSystem>(), true));
    }

    [Test]
    public async Task PveLobbyStartsWithMarinesAndReplacesOnlyPublishedRoles()
    {
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var access = SEntMan.System<CMUEventAccessSystem>();
            Assert.That(access.OperationRoles, Is.EqualTo(CMUOperationDefaults.MarineSquad()));
            Assert.That(access.Exclusive, Is.True);
            Assert.That(access.TryPublish(new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision, Exclusive = true, Roles = access.OperationRoles.ToList(),
            }, out var message), Is.True, message);
            var euis = Server.ResolveDependency<EuiManager>();
            euis.OpenEui(new CMUOperationEui(), ServerSession!);
            euis.OpenEui(new Content.Server.CMU14.Expeditions.CMUSquadPanelEui(), ServerSession!);
        });
        await Pair.RunTicksSync(10);
        BoxContainer jobs = null!;
        await Client.WaitAssertion(() =>
        {
            var access = CEntMan.System<ClientAccess>();
            Assert.That(access.Board?.Pve, Is.True);
            Assert.That(access.Board!.Roles.Sum(role => role.Slots), Is.EqualTo(8));
            Assert.That(access.Board.Roles.All(role => role.PersonalGear && !role.Locked), Is.True);
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var lobby = (LobbyGui) ui.ActiveScreen!;
            var buttons = lobby.FindControl<BoxContainer>("ActionButtons").Children
                .OfType<Content.Client.CMU14.Lobby.CMUEventLobbyButtons>().Single();
            Assert.That(buttons.OperationButton.Visible, Is.False);
            lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            var setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
            var editor = setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
            var tabs = editor.FindControl<TabContainer>("TabContainer");
            var pve = editor.FindControl<BoxContainer>("PveTab").GetPositionInParent();
            Assert.That(tabs.GetTabVisible(pve), Is.True);
            foreach (var name in new[] { "ColonyFallTabs", "ForceOnForceTabs", "InsurgencyTabs", "DistressSignalTabs" })
                Assert.That(TabContainer.GetTabVisible(editor.FindControl<TabContainer>(name).Parent!), Is.False, name);
            Assert.That(tabs.GetTabVisible(editor.FindControl<BoxContainer>("IdentitySheet").GetPositionInParent()), Is.True);
            tabs.CurrentTab = pve;
            Assert.That(editor.FindControl<Button>("RolesSection").Pressed, Is.True);
            jobs = editor.FindControl<BoxContainer>("PveJobs");
            Assert.That(jobs.ChildCount, Is.EqualTo(4));
            var windows = ui.WindowRoot.Children;
            var op = windows.OfType<OperationWindow>().Single();
            Assert.That(op.Availability.Visible, Is.True);
            Assert.That(op.Exclusive.Visible, Is.False);
            Assert.That(op.Pages.ChildCount, Is.EqualTo(5));
            Assert.That(op.PageNav.ChildCount, Is.EqualTo(5));
            Assert.That(op.RoleNav.ChildCount, Is.EqualTo(4));
            var planner = new Content.Client.CMU14.Lobby.CMUSquadPlanner(new CMUOperationState
            {
                Roles = CMUOperationDefaults.MarineSquad().ToList(),
                Lobby = true,
                Options = new() { ExtraSlots = { ["AU14JobGOVFORSquadRifleman"] = 2 } },
            }, role => role.Job, _ => { });
            planner.OpenCentered();
            static IEnumerable<Control> Controls(Control root) =>
                root.Children.SelectMany(child => Controls(child).Prepend(child));
            var extras = Controls(planner).OfType<SpinBox>().Where(box => box.Name?.StartsWith("ExtraSlots") == true).ToList();
            Assert.That(extras, Has.Count.EqualTo(4));
            var riflemen = extras.Single(box => box.Name == "ExtraSlotsAU14JobGOVFORSquadRifleman");
            Assert.That(riflemen.Value, Is.EqualTo(2));
            riflemen.Value = 0;
            Assert.That(riflemen.Value, Is.Zero);
            riflemen.Value = 3;
            Assert.That(riflemen.Value, Is.EqualTo(3));
            planner.Close();
            var drafts = new Content.Client.CMU14.Lobby.CMUMapDraftWindow();
            drafts.Setup(_ => { });
            drafts.RefreshDrafts(new CMUOperationState
            {
                Drafts = [new CMUMapDraftInfo("hopesretreat", "Hopes Retreat 1", 1, false, false)],
            }, [new Content.Client.CMU14.Lobby.CMUDraftSource("hopesretreat", "Hope's Retreat")]);
            Assert.That(drafts.Source.ItemCount, Is.EqualTo(1));
            Assert.That(drafts.CreateDraft.Disabled, Is.False);
            Assert.That(drafts.DraftName.PlaceHolder, Is.EqualTo("Hopes Retreat 2"));
            Assert.That(drafts.EditDraft.Disabled, Is.False);
            Assert.That(drafts.UseDraft.Disabled, Is.True);
            op.Pages.CurrentTab = 4;
            Assert.That(op.EventsPage.Children.Single(), Is.TypeOf<Content.Client.CMU14.Lobby.CMUEventSetupWindow>());
            Assert.That(op.LiveControls.Visible, Is.False);
            Assert.That(op.SpawnTool.Disabled, Is.True);
            Assert.That(op.Jobs.Count, Is.GreaterThan(4));
            var preferences = jobs.Children.Last().Children.Single().Children.OfType<BoxContainer>().First().Children.OfType<BoxContainer>().Single();
            Assert.That(preferences.Children.OfType<Button>().Count(), Is.EqualTo(4));
            op.Pages.CurrentTab = 2;
            Assert.That(op.Countdown.Disabled, Is.False);
            Assert.That(op.Publish.Disabled, Is.True);
            var squad = windows.OfType<SquadWindow>().Single();
            Assert.That(squad.CommandNav.ChildCount, Is.EqualTo(4));
            Assert.That(squad.InspectNav.ChildCount, Is.EqualTo(2));
            foreach (var tab in new[] { 0, 2, 3, 1 })
            {
                squad.CommandTabs.CurrentTab = tab;
                Assert.That(squad.Deployment.Visible, Is.EqualTo(tab == 1));
                Assert.That(squad.Inspector.Visible, Is.EqualTo(tab != 1));
            }
            Assert.That(squad.NameUnit.ItemCount, Is.GreaterThan(10));
            Assert.That(squad.NameUnit.SelectedId, Is.Zero);
            Assert.That(squad.Role.ItemCount, Is.GreaterThan(10));
            Assert.That(squad.KitTarget.ItemCount, Is.EqualTo(1));
            Assert.That(squad.ResetKit.Disabled, Is.True);
            var files = new VirtualWritableDirProvider();
            var loadout = new CMUSquadPreset("Bravo", 2, "mixed", "scavenger", "balanced", "pack=CMPen",
                ["regular", "medic"], [null, "pocket1=CMPen"]);
            Assert.That(CMUSquadPreset.Write(files, 0, loadout), Is.True);
            var saved = CMUSquadPreset.Read(files, 0)!;
            Assert.That(saved.Kits, Is.EqualTo(loadout.Kits));
            Assert.That(saved.Roles, Is.EqualTo(loadout.Roles));
            Assert.That(saved.SquadKit, Is.EqualTo(loadout.SquadKit));
            Assert.That(saved.NameUnit, Is.EqualTo("auto"));
            Assert.That(CMUSquadPreset.Write(files, 0, loadout with { NameUnit = "upp" }), Is.True);
            Assert.That(CMUSquadPreset.Read(files, 0)!.NameUnit, Is.EqualTo("upp"));
            Assert.That(CMUSquadPreset.Write(files, 0, null), Is.True);
            Assert.That(CMUSquadPreset.Read(files, 0), Is.Null);
            Assert.That(squad.Location.ItemCount, Is.EqualTo(3));
            Assert.That(squad.CommandTabs.CurrentTab, Is.EqualTo(1));
            op.Close();
            squad.Close();
            access.ChooseOperationRole("AU14JobGOVFORSquadSergeant");
            access.ChooseOperationRole("AU14JobGOVFORPlatoonCorpsman", JobPriority.Low);
            access.ChooseOperationRole("AU14JobGOVFORSquadAutomaticRifleman", JobPriority.Medium);
            access.ChooseOperationRole("AU14JobGOVFORSquadAutomaticRifleman", JobPriority.Never);
            access.ChooseOperationRole("AU14JobGOVFORSquadRifleman");
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var id = ServerSession!.UserId;
            Assert.That(access.GetOperationChoice(id), Is.EqualTo("AU14JobGOVFORSquadRifleman"));
            var original = HumanoidCharacterProfile.DefaultWithSpecies();
            var assignments = new Dictionary<NetUserId, HumanoidCharacterProfile> { [id] = original };
            access.ApplyOperationChoices(assignments);
            var applied = assignments[id].JobPriorities;
            Assert.That(applied["AU14JobGOVFORSquadRifleman"], Is.EqualTo(JobPriority.High));
            Assert.That(applied["AU14JobGOVFORSquadSergeant"], Is.EqualTo(JobPriority.Medium));
            Assert.That(applied["AU14JobGOVFORPlatoonCorpsman"], Is.EqualTo(JobPriority.Low));
            Assert.That(applied.ContainsKey("AU14JobGOVFORSquadAutomaticRifleman"), Is.False);
            Assert.That(original.JobPriorities, Is.Not.EqualTo(applied));
            Assert.That(SEntMan.System<Content.Server.CMU14.Round.AuRoundSystem>().ManualOperationSpawns, Is.True);
            var plan = new CMUOperationMessage(CMUOperationAction.Publish) { Revision = access.Revision };
            Assert.That(access.TryPublish(plan, out _), Is.False);
            plan.Roles = [new CMUOperationRole(OfficerJob, -1, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2, "hand=Paper")];
            plan.Exclusive = true;
            Assert.That(access.TryPublish(plan, out _), Is.True);
            Assert.That(access.GetOperationChoice(id), Is.Null);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var board = CEntMan.System<ClientAccess>().Board!;
            Assert.That(board.Selected, Is.Null);
            Assert.That(board.Roles.Single().Job, Is.EqualTo(OfficerJob));
            Assert.That(board.Roles.Single().PersonalGear, Is.False);
            Assert.That(board.Roles.Single().Destination, Is.EqualTo(CMUDeployment.Planet));
            Assert.That(jobs.ChildCount, Is.EqualTo(1));
            Assert.That(board.Roles.Single().Slots, Is.EqualTo(-1));
            Assert.That(board.Roles.Single().GearIcons, Is.EqualTo(new[] { "Paper" }));
            var row = jobs.Children.Single().Children.Single().Children.OfType<BoxContainer>().ToArray();
            Assert.That(row.Last().Children.OfType<TextureRect>().Single().Texture, Is.Not.Null);
            Assert.That(row.First().Children.OfType<Button>().Reverse().Skip(1).First().Disabled, Is.True,
                "The replacement role has a GM kit.");
            var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            lobby.SwitchState(LobbyGui.LobbyGuiState.Default);
        });
        await Server.WaitAssertion(() =>
        {
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(SEntMan.System<CMUEventAccessSystem>().OperationRoles, Is.EqualTo(CMUOperationDefaults.MarineSquad()));
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
    }

    [Test]
    public async Task PveOperationsOnlyOfferAndAcceptExplicitCarriersOrGround()
    {
        CMUOperationEui panel = null!;
        var forces = new CMUOperationMessage(CMUOperationAction.SetForces)
        {
            Planet = "AuPlanetChances", Govfor = "USCM", Opfor = "UPP", GovforShip = "Daybreak", OpforShip = "Riptide",
        };
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            panel = new CMUOperationEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, ServerSession!);
            panel.HandleMessage(forces);
            var state = (CMUOperationState) panel.GetNewState();
            Assert.That(state.Ships.Keys, Is.SupersetOf(new[]
            {
                "USSBushRedux", "USSBush", "Daybreak", "Riptide", "CMUGoldenArrow", "USCSSRedNeck",
            }));
            Assert.That(state.Ships, Does.Not.ContainKey(StationMap.Id));
            Assert.That(state.GovforShip, Is.EqualTo("Daybreak"));
            Assert.That(state.OpforShip, Is.EqualTo("Riptide"));
        });
        await Pair.RunTicksSync(16);
        await Client.WaitAssertion(() =>
        {
            var op = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children.OfType<OperationWindow>().Single();
            Assert.That(op.GovShip.ItemCount, Is.GreaterThanOrEqualTo(5));
            Assert.That(op.GovShip.ItemCount, Is.EqualTo(op.OpShip.ItemCount));
            Assert.That(op.GovShip.SelectedId, Is.Not.Zero);
            Assert.That(op.SetForces.Disabled, Is.True);
        });
        await Server.WaitAssertion(() =>
        {
            // Independent panels avoid the per-editor real-time input throttle.
            CMUOperationState Apply(string carrier)
            {
                panel.Close();
                panel = new CMUOperationEui();
                Server.ResolveDependency<EuiManager>().OpenEui(panel, ServerSession!);
                forces.GovforShip = carrier;
                panel.HandleMessage(forces);
                return (CMUOperationState) panel.GetNewState();
            }

            Assert.That(Apply("").GovforShip, Is.EqualTo("Daybreak"));
            Assert.That(Apply(StationMap.Id).GovforShip, Is.EqualTo("Daybreak"));
            forces.Opfor = forces.OpforShip = "";
            var state = Apply("-");
            Assert.That(state.GovforShip, Is.EqualTo("-"));
            Assert.That(state.OpforShip, Is.Empty);
            Assert.That(state.EffectiveGovShip, Is.Empty);
            Assert.That(state.EffectiveOpShip, Is.Empty);
            panel.Close();
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
    }

    [TestCase(CMUDeployment.Planet)]
    [TestCase(CMUDeployment.GovforShip)]
    public async Task SpawnMapUsesTileCentersAndRejectsStaleOrEmptyTiles(CMUDeployment destination)
    {
        CMUOperationEui panel = null!;
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            panel = new CMUOperationEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, ServerSession!);
            var round = Server.System<AuRoundSystem>();
            Assert.That(round.SetPlanet("CMUEventTestPlanet"), Is.True);
            round.SetGovforShip(StationMap.Id);
            var recon = Server.System<CMUTacticalReconstructionSystem>();
            var scene = recon.RequestSpawnMap(panel, new CMUSpawnMapRequest(1, destination)).Scene;
            Assert.That(scene, Is.Not.Null);
            Assert.That(scene!.Contacts, Is.Empty);
            Assert.That(scene.CanOrder, Is.False);
            Assert.That(Server.System<CMUMapDraftSystem>().HasEditors, Is.False);
        });
        await Pair.RunTicksSync(24);
        await Server.WaitAssertion(() =>
        {
            var recon = Server.System<CMUTacticalReconstructionSystem>();
            CMUDraftPoint? Pick(Vector2i tile) =>
                recon.RequestSpawnMap(panel, new CMUSpawnMapRequest(1, destination, tile)).Point;
            var floor = new Vector2i(-1, -1);
            Assert.That(Pick(Vector2i.Zero), Is.Null);
            Assert.That(Pick(new Vector2i(-10, -10)), Is.Null);
            var point = Pick(floor);
            Assert.That(point, Is.Not.Null);
            Assert.That(point!.Destination, Is.EqualTo(destination));
            Assert.That((point.X, point.Y), Is.EqualTo((-0.5f, -0.5f)));
            var round = Server.System<AuRoundSystem>();
            if (destination == CMUDeployment.Planet)
                Assert.That(round.SetPlanet("AuPlanetChances"), Is.True);
            else
                round.SetGovforShip("USSBushRedux");
            Assert.That(Pick(floor), Is.Null);
            panel.Close();
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
    }

    [Test]
    public async Task SharedMapDraftsIsolateEditorsAndReloadSavedChanges()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, false));
        var others = await Server.AddDummySessions(2);
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var drafts = Server.System<CMUMapDraftSystem>();
            var ticker = Server.System<GameTicker>();
            var admin = (AdminManager) Server.ResolveDependency<IAdminManager>();
            var gm = ServerSession!;
            var source = SProtoMan.Index(StationMap);
            CMUOperationMessage Request(string name, CMUOperationAction action = CMUOperationAction.NewMapDraft) =>
                new(action) { DraftMap = source.ID, DraftName = name };
            TransformComponent Position(Robust.Shared.Player.ICommonSession editor) =>
                SEntMan.GetComponent<TransformComponent>(editor.AttachedEntity!.Value);
            Assert.That(drafts.Request(others[0], Request("Альфа 1"), out _), Is.False);
            Assert.That(drafts.Request(gm, Request("../bad"), out _), Is.False);
            foreach (var other in others)
                Assert.That(admin.SetGameMaster(gm, other, true), Is.True);
            Assert.That(drafts.Request(gm, Request("Альфа 1"), out var message), Is.True, message);
            Assert.That(ticker.Paused, Is.True);
            Assert.That(drafts.Request(others[0], Request("Альфа 1"), out _), Is.False);
            Assert.That(drafts.Request(others[0], Request("Альфа 1", CMUOperationAction.EditMapDraft), out message), Is.True, message);
            Assert.That(drafts.Request(others[1], Request("Bravo"), out message), Is.True, message);
            Assert.That(Position(gm).MapID, Is.EqualTo(Position(others[0]).MapID));
            Assert.That(Position(gm).MapID, Is.Not.EqualTo(Position(others[1]).MapID));
            Assert.That(drafts.ListDrafts().Single(d => d.Name == "Альфа 1").Editors, Is.EqualTo(2));
            // Use the current mapped item. Legacy Pen is automatically migrated to CMPen on map load.
            SEntMan.SpawnAtPosition("CMPen", Position(others[0]).Coordinates);
            Assert.That(drafts.MarkPoint(gm, "../unsafe", false), Is.False);
            Assert.That(drafts.MarkPoint(gm, "Мостик", false), Is.True);
            Assert.That(drafts.MarkPoint(others[0], "To remove", false), Is.True);
            Assert.That(drafts.MarkPoint(gm, "To remove", true), Is.True);
            Assert.That(drafts.Finish(gm, false), Is.True);
            Assert.That(drafts.Finish(others[0], true), Is.True);
            Assert.That(drafts.Finish(others[1], true), Is.True);
            Assert.That(drafts.Finish(gm, true), Is.True);
            Assert.That(drafts.HasEditors, Is.False);
            Assert.That(drafts.Request(gm, Request("Альфа 1", CMUOperationAction.EditMapDraft), out message), Is.True, message);
            var pens = 0;
            var ghosts = 0;
            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent, TransformComponent>();
            while (query.MoveNext(out var meta, out var transform))
            {
                if (transform.MapID != Position(gm).MapID)
                    continue;
                if (meta.EntityPrototype?.ID == "CMPen")
                    pens++;
                if (meta.EntityPrototype?.ID == "CMUMapDraftGhost")
                    ghosts++;
            }
            Assert.That(pens, Is.EqualTo(1));
            Assert.That(ghosts, Is.EqualTo(1));
        });
        await Pair.RunTicksSync(15);
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var gui = ui.GetActiveUIWidgetOrNull<Content.Client.UserInterface.Systems.Ghost.Widgets.GhostGui>();
            Assert.That(gui?.DraftButtons.Visible, Is.True);
        });
        await Server.WaitAssertion(() =>
        {
            var gm = ServerSession!;
            var drafts = Server.System<CMUMapDraftSystem>();
            var source = SProtoMan.Index(StationMap);
            var original = source.MapPath;
            CMUOperationMessage Request(string name, CMUOperationAction action) =>
                new(action) { DraftMap = source.ID, DraftName = name };
            Assert.That(drafts.Finish(gm, true), Is.True);
            Server.System<Content.Server.CMU14.Round.AuRoundSystem>().SetGovforShip(source.ID);
            Assert.That(drafts.Request(gm, Request("Альфа 1", CMUOperationAction.UseMapDraft), out var message), Is.True, message);
            Assert.That(drafts.SelectedPoints().Single().Name, Is.EqualTo("Мостик"));
            Assert.That(drafts.SelectedPoints().Single().Destination, Is.EqualTo(CMUDeployment.GovforShip));
            Assert.That(drafts.ResolveMap(source).MapPath, Is.Not.EqualTo(original));
            Assert.That(source.MapPath, Is.EqualTo(original));
            Assert.That(drafts.Request(gm, Request("Альфа 1", CMUOperationAction.ClearMapDraft), out _), Is.True);
            Assert.That(drafts.ResolveMap(source), Is.SameAs(source));
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, false);
        });
    }

    [Test]
    public async Task OperationUsesUnitProfileAndKitWithoutStartingVotes()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            // The test pair enters the ordinary lobby before this test enables PvE.
            var votes = Server.ResolveDependency<Content.Server.Voting.Managers.IVoteManager>();
            foreach (var vote in votes.ActiveVotes.ToArray())
                vote.Cancel();
            votes.Update();
            Assert.That(votes.ActiveVotes, Is.Empty);

            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var round = SEntMan.System<Content.Server.CMU14.Round.AuRoundSystem>();
            round.StartVoteSequence();
            Assert.That(round.IsVoteSequenceRunning(), Is.False);
            Assert.That(round.SelectedPreset?.ID, Is.EqualTo("CMUPveOperation"));
            Assert.That(round.GetSelectedPlanetId(), Is.EqualTo("AUPlanetShepherdsPride"));
            var original = round.GetSelectedPlanet()!;
            round.SetOperationShips("-", "-");
            Assert.That(round.ResolveGovforShip(round.SelectedPreset), Is.Null);
            Assert.That(round.ResolveOpforShip(round.SelectedPreset), Is.Null);
            Assert.That(round.GetSelectedPlanet(), Is.Not.SameAs(original));
            var platoons = SEntMan.System<Content.Server.CMU14.Round.PlatoonSpawnRuleSystem>();
            var uscm = SProtoMan.Index<Content.Shared.CMU14.util.PlatoonPrototype>("USCM");
            platoons.SelectedGovforPlatoon = uscm;
            var fleetAccess = SEntMan.System<CMUEventAccessSystem>();
            var settings = new CMUOperationFleet { Revision = fleetAccess.GovFleet.Revision, CustomAircraft = true };
            settings.Aircraft.Add("bad.yml");
            Assert.That(fleetAccess.SetFleet(true, uscm.ID, settings), Is.False);
            settings.Aircraft = [uscm.CompatibleDropships.First().ToString()];
            settings.Blocked.Add("VehicleTank");
            Assert.That(fleetAccess.SetFleet(true, uscm.ID, settings), Is.True);
            var depot = SEntMan.System<Content.Server._RMC14.Vehicle.VehicleSupplySystem>();
            var console = new Content.Shared._RMC14.Vehicle.Supply.VehicleSupplyConsoleComponent
            {
                Faction = "govfor",
                Vehicles = [new() { Vehicle = "VehicleTank" }, new() { Vehicle = "VehicleAPC" }],
            };
            var terminal = SEntMan.SpawnEntity(null, map.GridCoords);
            var instance = SEntMan.EnsureComponent<Content.Shared._RMC14.Vehicle.Supply.VehicleSupplyConsoleComponent>(terminal);
            instance.Faction = console.Faction;
            instance.Vehicles = console.Vehicles;
            Assert.That(depot.GetCatalog(terminal, instance).Any(entry => entry.Vehicle.Id == "VehicleTank"), Is.False);
            Assert.That(uscm.VehicleSupplyCatalog.Any(x => x.Id == "VehicleTank"), Is.True);
            votes.CreateStandardVote(null, Content.Shared.Voting.StandardVoteType.Preset);
            votes.CreateStandardVote(null, Content.Shared.Voting.StandardVoteType.Map);
            Assert.That(votes.ActiveVotes, Is.Empty);

            var access = SEntMan.System<CMUEventAccessSystem>();
            const string rifle = "AU14JobGOVFORSquadRifleman";
            var job = SProtoMan.Index<JobPrototype>(rifle);
            var role = access.GetOperationRole(rifle)!;
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision,
                Roles = [role with { Platoon = "BadPlatoon" }],
                Exclusive = true,
            };
            Assert.That(access.TryPublish(plan, out _), Is.False);
            plan.Roles = [role with { Languages = "does-not-exist" }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            var languageIds = SProtoMan.EnumeratePrototypes<Content.Shared._RMC14.Language.Prototypes.LanguagePrototype>()
                .Where(p => !p.IsInvisibleLanguage).Select(p => p.ID).Take(2).ToArray();
            plan.OperationName = "Test landing";
            plan.Roles = [role with { Platoon = "UPP", Items = "pocket1=Pen", OnlyLanguages = true, Languages = string.Join(",", languageIds) }];
            Assert.That(access.TryPublish(plan, out var feedback), Is.True, feedback);
            Assert.That(CMUOperationUnits.Variant(SProtoMan, job, "UPP").ID, Is.EqualTo(rifle + "UPP"));
            Assert.That(CMUOperationUnits.Variant(SProtoMan, job, "WEYU").ID, Is.EqualTo(rifle + "WYPMC"));
            var tech = SProtoMan.Index<JobPrototype>("AU14JobGOVFOREngineeringTech");
            var unit = SProtoMan.Index<Content.Shared.CMU14.util.PlatoonPrototype>("LACN");
            var kit = CMUOperationUnits.Basis(SProtoMan, tech, unit, "");
            Assert.That(kit?.ID, Is.EqualTo("CMUGearLACNGOVFOREngineeringTech"));
            var basic = CMUOperationUnits.Basis(SProtoMan, job, null, "")!;
            var edited = CMUOperationKit.Apply(basic, "ears=-,hand=Pen,hand=-,pack=Pen,pack=-");
            Assert.That(edited.Equipment.ContainsKey("ears"), Is.False);
            Assert.That(edited.Equipment.ContainsKey("id"), Is.True);
            Assert.That(edited.Inhand, Is.Empty);
            Assert.That(edited.Storage.ContainsKey("back"), Is.False);
            Assert.That(basic.Equipment.ContainsKey("ears"), Is.True);

            var station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var spawn = SEntMan.AddComponent<SpawnPointComponent>(SEntMan.SpawnEntity(null, map.GridCoords));
            spawn.Job = rifle;
            spawn.SpawnType = SpawnPointType.Job;
            var mob = SEntMan.System<StationSpawningSystem>().SpawnPlayerCharacterOnStation(station, rifle,
                HumanoidCharacterProfile.DefaultWithSpecies(), player: ServerSession);
            Assert.That(mob, Is.Not.Null);
            Assert.That(SEntMan.GetComponent<CMUOperationUnitComponent>(mob!.Value).Platoon.ID, Is.EqualTo("UPP"));
            Assert.That(access.OperationName, Is.EqualTo("Test landing"));
            SEntMan.System<CMUOperationDeploymentSystem>().ApplyLanguages(mob.Value, rifle);
            var linguist = SEntMan.System<Content.Server._RMC14.Language.Systems.LanguageSystem>();
            Assert.That(linguist.GetSpokenLanguages(mob.Value).Select(id => id.Id), Is.EquivalentTo(languageIds));
            var ghostSystem = SEntMan.System<Content.Server.Ghost.Roles.GhostRoleSystem>();
            var offer = SEntMan.EnsureComponent<Content.Server.Ghost.Roles.Components.GhostRoleComponent>(mob.Value);
            offer.RoleName = "Test offer";
            ghostSystem.RegisterGhostRole((mob.Value, offer));
            var reserved = new NetUserId(Guid.NewGuid());
            Assert.That(ghostSystem.ReserveOperationRole(offer.Identifier, reserved), Is.True);
            Assert.That(ghostSystem.OperationOffers().Single(o => o.Id == offer.Identifier).Reserved, Is.EqualTo(reserved));
            Assert.That(ghostSystem.Takeover(ServerSession!, offer.Identifier), Is.False);
            Assert.That(ghostSystem.ReserveOperationRole(offer.Identifier, null), Is.True);
            var inventory = SEntMan.System<Content.Shared.Inventory.InventorySystem>();
            Assert.That(inventory.TryGetSlotEntity(mob.Value, "pocket1", out var pen), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(pen!.Value).EntityPrototype?.ID, Is.EqualTo("Pen"));
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var role = CEntMan.System<ClientAccess>().Board!.Roles.Single();
            Assert.That(role.Platoon, Is.EqualTo("UPP"));
            Assert.That(role.GearIcons.First(), Is.EqualTo("Pen"));
            var window = new Content.Client.CMU14.Lobby.CMUOperationKitWindow();
            window.Setup(role.Job, null, "pocket1=Pen", ["Pen", "Paper"],
                CEntMan.System<Robust.Client.GameObjects.SpriteSystem>(), CProtoMan,
                CEntMan.ComponentFactory, _ => { });
            Assert.That(window.Worn.Count, Is.GreaterThan(10));
            Assert.That(window.Tiles.ChildCount, Is.EqualTo(2));
            window.Query.SetText("Paper", invokeEvent: true);
            Assert.That(window.Tiles.ChildCount, Is.EqualTo(1));
            Assert.That(window.Tiles.Children.Single().Children.OfType<BoxContainer>().Single()
                .Children.OfType<TextureRect>().Single().Texture, Is.Not.Null);
            window.Dispose();
        });
    }

    [Test]
    public async Task GameMasterAppointmentsExpireWithoutHostOrPermissionManagement()
    {
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, false));
        var players = await Server.AddDummySessions(2);
        await Pair.RunTicksSync(30);
        await Server.WaitAssertion(() =>
        {
            var manager = (AdminManager) Server.ResolveDependency<IAdminManager>();
            var gm = players[0];
            Assert.That(manager.GetAdminData(gm), Is.Null);
            Assert.That(manager.SetGameMaster(gm, players[1], true), Is.False);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, true), Is.True);
            var data = manager.GetAdminData(gm)!;
            Assert.That(data.HasFlag(AdminFlags.Spawn | AdminFlags.Round | AdminFlags.Admin), Is.True);
            Assert.That(data.Flags & (AdminFlags.Host | AdminFlags.Permissions | AdminFlags.Ban), Is.EqualTo(AdminFlags.None));
            Assert.That(manager.SetGameMaster(gm, players[1], true), Is.False);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, false), Is.True);
            Assert.That(manager.GetAdminData(gm, true), Is.Null);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, true), Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(manager.GetAdminData(gm, true), Is.Null);
            Assert.That(manager.CanAppoint(ServerSession!), Is.True);
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            Assert.That(manager.SetGameMaster(ServerSession!, gm, true, standing: true), Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(manager.IsGameMaster(gm), Is.True);
            Assert.That(manager.IsStandingGm(gm.UserId), Is.True);
            Assert.That(manager.CanAppoint(gm), Is.False);
            Assert.That(manager.RevokeStandingGm(ServerSession!, gm.UserId), Is.True);
            Assert.That(manager.GetAdminData(gm, true), Is.Null);
            Assert.That(manager.IsStandingGm(gm.UserId), Is.False);
        });
    }

    [Test]
    public async Task OperationRosterIsAtomicAndEnforcedAcrossTheLobby()
    {
        var map = await Pair.CreateTestMap();
        var outsider = new NetUserId(Guid.NewGuid());
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var session = ServerSession!;
            var panel = new CMUOperationEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, session);
            var role = new CMUOperationRole(OfficerJob, 3, session.Name, 0, 0, "RMCRankPrivate",
                "", CMUDeployment.Default, 0, 0, "pocket1=Pen,hand=Paper,pack=Paper");
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision,
                Roles = [role],
                Exclusive = true,
                Briefing = "Recover the recorder",
            };
            panel.HandleMessage(plan);
            Assert.That(access.Briefing, Is.EqualTo(plan.Briefing));
            var basis = new StartingGearPrototype
            {
                Equipment = { ["pocket1"] = "Paper" },
                Storage = { ["back"] = ["Pen"] },
            };
            var gear = CMUOperationKit.Apply(basis, access.GetOperationRole(OfficerJob)!.Items);
            Assert.That(gear.Equipment["pocket1"].Id, Is.EqualTo("Pen"));
            Assert.That(gear.Inhand.Single().Id, Is.EqualTo("Paper"));
            Assert.That(gear.Storage["back"].Select(p => p.Id), Is.EqualTo(new[] { "Pen", "Paper" }));
            Assert.That(basis.Equipment["pocket1"].Id, Is.EqualTo("Paper"));
            Assert.That(basis.Inhand, Is.Empty);
            Assert.That(basis.Storage["back"], Has.Count.EqualTo(1));
            Assert.That(access.CanAccessJob(session.UserId, OfficerJob), Is.True);
            Assert.That(access.CanAccessJob(outsider, OfficerJob), Is.False);
            Assert.That(access.CanAccessJob(session.UserId, GovforJob), Is.False);
            Assert.That(access.GetLockedJobs(outsider), Does.Contain(new ProtoId<JobPrototype>(OfficerJob)));
            Assert.That(access.TryPublish(plan, out _), Is.False, "Stale revisions must be rejected.");
            plan.Revision = access.Revision;
            plan.Roles = [role with { Job = GovforJob }, role with { Gear = "CMUInvalidPreset" }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            Assert.That(access.OperationRoles.Single().Job, Is.EqualTo(OfficerJob));
            foreach (var edits in new[] { "id=Pen", "hat=Pen", "pack=MissingItem", "pocket1=Pen,pocket1=Paper" })
            {
                plan.Roles = [role with { Items = edits }];
                Assert.That(access.TryPublish(plan, out _), Is.False, edits);
            }
            plan.Roles = [role with { Roster = "no-such-account" }];
            Assert.That(access.TryPublish(plan, out _), Is.False);
            Assert.That(access.Revision, Is.EqualTo(plan.Revision));

            var station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            var jobs = SEntMan.System<StationJobsSystem>();
            Assert.That(jobs.GetJobs(station)[OfficerJob], Is.EqualTo(3));
            Assert.That(jobs.GetRoundStartJobs(station)[OfficerJob], Is.EqualTo(3));
            var profile = HumanoidCharacterProfile.DefaultWithSpecies();
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(session, profile, station, GovforJob, true,
                out _, out _, out _), Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var access = CEntMan.System<ClientAccess>();
            Assert.That(access.HasOperation, Is.True);
            Assert.That(access.IsLocked(GovforJob), Is.True);
            Assert.That(access.IsLocked(OfficerJob), Is.False);
            access.OpenBriefing();
            access.ChooseOperationRole(OfficerJob);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile>
            {
                [ServerSession!.UserId] = HumanoidCharacterProfile.DefaultWithSpecies(),
            };
            access.ApplyOperationChoices(profiles);
            Assert.That(profiles.Single().Value.JobPriorities[OfficerJob], Is.EqualTo(JobPriority.High));
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(access.CanAccessJob(outsider, OfficerJob), Is.True);
            Assert.That(access.HasOperation, Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientAccess>().HasOperation, Is.False));
    }

    [Test]
    public async Task PveRollsHighAndLimitsLateJoinToOpenRosterPositions()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default;
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var access = SEntMan.System<CMUEventAccessSystem>();
            station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision, Exclusive = false,
                Roles = [
                    new CMUOperationRole(OfficerJob, 1, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2),
                    new CMUOperationRole(GovforJob, 2, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2),
                ],
            };
            Assert.That(access.TryPublish(plan, out var error), Is.True, error);
            Assert.That(access.Exclusive, Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            var jobs = SEntMan.System<StationJobsSystem>();
            Assert.That(jobs.GetJobs(station).Keys.Select(k => k.Id), Is.EquivalentTo(new[] { OfficerJob, GovforJob }));
            Assert.That(jobs.GetRoundStartJobs(station).ContainsKey(OpforJob), Is.False);
            Assert.That(jobs.GetOverflowJobs(station).Contains(OpforJob), Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var client = CEntMan.System<ClientAccess>();
            client.ChooseOperationRole(OfficerJob, JobPriority.High);
            client.ChooseOperationRole(GovforJob, JobPriority.Low);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            var jobs = SEntMan.System<StationJobsSystem>();
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var id = ServerSession!.UserId;
            var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile> { [id] = HumanoidCharacterProfile.DefaultWithSpecies() };
            access.ApplyOperationChoices(profiles);
            Assert.That(jobs.AssignJobs(profiles, [station])[id].Item1?.Id, Is.EqualTo(OfficerJob));
            Assert.That(slots.CanLateJoin(id, station, OpforJob), Is.False);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.True);
            Assert.That(slots.CanLateJoin(id, EntityUid.Invalid, GovforJob), Is.False);
            Assert.That(access.SetAvailability(new() { GovSquads = [] }, access.Revision), Is.False);
            Assert.That(access.SetAvailability(new() { GovSquads = [new(), new(Intake: CMUSquadIntake.Off), new()], Closed = [GovforJob] }, access.Revision), Is.True);
            Assert.That(access.SetAvailability(new(), access.Revision), Is.False);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.False);
            Assert.That(access.SetAvailability(new() { Revision = access.Options.Revision, LateJoin = false }, access.Revision), Is.True);
            Assert.That(access.LateJoinAllowed(OfficerJob), Is.False);
            Assert.That(access.SetAvailability(new() { Revision = access.Options.Revision }, access.Revision), Is.True);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.True);
            bool SetRules(params CMUPveSquad[] rules) => access.SetAvailability(new()
            {
                Revision = access.Options.Revision, GovSquads = rules,
            }, access.Revision);
            var off = new CMUPveSquad(Intake: CMUSquadIntake.Off);
            Assert.That(SetRules(new("Echo"), new("echo"), off), Is.False);
            Assert.That(SetRules(new("[bad]"), off, off), Is.False);
            Assert.That(SetRules(new(Limit: -1), off, off), Is.False);
            Assert.That(SetRules(new("Ravens", 1, CMUSquadIntake.RoundStart), off, off), Is.True);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.False);
            var squads = SEntMan.System<Content.Shared._RMC14.Marines.Squads.SquadSystem>();
            Assert.That(squads.TryEnsureSquad("SquadGovfor", out var alpha), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(alpha.Owner).EntityName, Is.EqualTo("Ravens"));
            var table = new Dictionary<ProtoId<JobPrototype>, int?> { [GovforJob] = 3, ["CMUEventTestTimed"] = null, [OfficerJob] = 1 };
            var consume = access.LimitSquadRoll(new() { [station] = table });
            Assert.That(consume, Is.Not.Null);
            consume!(GovforJob);
            Assert.That(table[GovforJob], Is.Zero);
            Assert.That(table["CMUEventTestTimed"], Is.Zero);
            Assert.That(table[OfficerJob], Is.EqualTo(1));
            Assert.That(SetRules(new("Fox", 2, CMUSquadIntake.LateJoin), off, off), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(alpha.Owner).EntityName, Is.EqualTo("Fox"));
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.True);
            Assert.That(jobs.AssignJobs(profiles, [station])[id].Item1?.Id, Is.EqualTo(OfficerJob));
            Assert.That(SetRules(new(), new(), new()), Is.True);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(alpha.Owner).EntityName,
                Is.EqualTo(SProtoMan.Index<EntityPrototype>("SquadGovfor").Name));
            jobs.TrySetJobSlot(station, GovforJob, 0);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.False);
        });
    }

    [Test]
    public async Task ExtraPlacesOnlyOpenAfterRollAndCannotRecreateClaimedSlots()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            Server.CfgMan.SetCVar(CCVars.CMUPveLobby, true);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            var access = SEntMan.System<CMUEventAccessSystem>();
            var jobs = SEntMan.System<StationJobsSystem>();
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var station = CreateStation();
            var id = ServerSession!.UserId;
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var plan = new CMUOperationMessage(CMUOperationAction.Publish)
            {
                Revision = access.Revision,
                Roles = [
                    new CMUOperationRole(GovforJob, 1, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2),
                    new CMUOperationRole(OfficerJob, 1, "", 0, 0, "", "", CMUDeployment.Planet, 1, 2),
                ],
            };
            Assert.That(access.TryPublish(plan, out var error), Is.True, error);
            bool Set(string job, int extra, bool open = true) => access.SetAvailability(new()
            {
                Revision = access.Options.Revision, LateJoin = open, ExtraSlots = { [job] = extra },
            }, access.Revision);
            Assert.That(Set(OpforJob, 2), Is.False);
            Assert.That(Set(GovforJob, -1), Is.False);
            Assert.That(Set(GovforJob, CMUPveOptions.MaxExtraSlots + 1), Is.False);
            Assert.That(Set(OfficerJob, 2), Is.True);
            plan.Revision = access.Revision;
            plan.Roles[1] = plan.Roles[1] with { Slots = -1 };
            Assert.That(access.TryPublish(plan, out error), Is.True, error);
            Assert.That(access.Options.ExtraSlots, Is.Empty);
            Assert.That(Set(OfficerJob, 2), Is.False);
            Assert.That(Set(GovforJob, 2), Is.True);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            Assert.That(jobs.GetJobs(station)[GovforJob], Is.EqualTo(1));
            Assert.That(jobs.TryAssignJob(station, GovforJob, id), Is.True);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.False);
            slots.ActivateLateSlots();
            slots.ActivateLateSlots();
            Assert.That(slots.OpenPveSlots()[GovforJob], Is.EqualTo(2));
            Assert.That(jobs.GetRoundStartJobs(station)[GovforJob], Is.EqualTo(1));
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.True);
            Assert.That(Set(GovforJob, 3, false), Is.True);
            Assert.That(slots.CanLateJoin(id, station, GovforJob), Is.False);
            Assert.That(slots.OpenPveSlots()[GovforJob], Is.EqualTo(3));
            Assert.That(Set(GovforJob, 3), Is.True);
            Assert.That(jobs.TryAssignJob(station, GovforJob, id), Is.True);
            Assert.That(Set(GovforJob, 1), Is.True);
            Assert.That(slots.OpenPveSlots()[GovforJob], Is.Zero);
            Assert.That(access.SetAvailability(new() { Revision = access.Options.Revision }, access.Revision), Is.False);
            Assert.That(Set(GovforJob, 2), Is.True);
            Assert.That(slots.OpenPveSlots()[GovforJob], Is.EqualTo(1));
            Assert.That(slots.CanLateJoin(id, station, OpforJob), Is.False);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(access.Options.ExtraSlots, Is.Empty);
            Assert.That(slots.OpenPveSlots(), Is.Empty);
        });
    }

    [Test]
    public async Task CodesGateAssignmentDirectSpawnsAndClientRequirements()
    {
        var map = await Pair.CreateTestMap();
        EntityUid station = default;
        HumanoidCharacterProfile profile = default!;

        void AssertAssigned(string expected)
        {
            var profiles = new Dictionary<NetUserId, HumanoidCharacterProfile> { [ServerSession!.UserId] = profile };
            var assignments = SEntMan.System<StationJobsSystem>().AssignJobs(profiles, new[] { station });
            Assert.That(assignments[ServerSession.UserId].Item1?.Id, Is.EqualTo(expected));
        }

        await Server.WaitAssertion(() =>
        {
            profile = HumanoidCharacterProfile.DefaultWithSpecies()
                .WithJobPriorities(new Dictionary<ProtoId<JobPrototype>, JobPriority>
                {
                    [GovforJob] = JobPriority.Low,
                    [OpforJob] = JobPriority.Medium,
                    [OfficerJob] = JobPriority.High,
                });
            station = CreateStation();
            SEntMan.System<StationSystem>().AddGridToStation(station, map.Grid);
            var spawnPoint = SEntMan.SpawnEntity(null, map.GridCoords);
            var spawn = SEntMan.AddComponent<SpawnPointComponent>(spawnPoint);
            spawn.Job = OfficerJob;
            spawn.SpawnType = SpawnPointType.Job;
            SEntMan.System<GameTicker>().SetGamePreset("Insurgency");
            var console = Server.ResolveDependency<IConsoleHost>();
            console.ExecuteCommand("eventaccess enable");
            console.ExecuteCommand("eventaccess set opfor side-code opfor CMUEventTestRifleman CMUEventTestCommander");
            console.ExecuteCommand("eventaccess set command command-code opfor CMUEventTestCommander");
            AssertAssigned(GovforJob);
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(ServerSession!, profile, station, OfficerJob, true,
                out _, out _, out _), Is.False, "A direct join must not bypass an invitation or leave the lobby.");
            Assert.That(SEntMan.System<GameTicker>().PlayerGameStatuses[ServerSession!.UserId],
                Is.Not.EqualTo(PlayerGameStatus.JoinedGame));
        });

        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            var requirements = Client.ResolveDependency<JobRequirementsManager>();
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OpforJob), profile, out _), Is.False);
            CEntMan.System<ClientAccess>().OpenCodeWindow();
            CEntMan.System<ClientAccess>().RequestCode("side-code");
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => AssertAssigned(OpforJob));
        await Client.WaitAssertion(() =>
        {
            var requirements = Client.ResolveDependency<JobRequirementsManager>();
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OpforJob), profile, out _), Is.True);
            Assert.That(requirements.IsAllowed(CProtoMan.Index<JobPrototype>(OfficerJob), profile, out _), Is.False,
                "The side code does not unlock a separately protected command role.");
        });

        await Task.Delay(2100); // The invitation cooldown uses real time, including while the lobby is paused.
        await Client.WaitPost(() => Client.ResolveDependency<IConsoleHost>().ExecuteCommand("eventcode command-code"));
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() => AssertAssigned(OfficerJob));
        await Client.WaitAssertion(() => Assert.That(
            Client.ResolveDependency<JobRequirementsManager>()
                .IsAllowed(CProtoMan.Index<JobPrototype>(OfficerJob), profile, out _), Is.True));

        await Server.WaitAssertion(() =>
        {
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetGroup("command", "replacement-code", new() { OfficerJob });
            AssertAssigned(OpforJob);
            access.RemoveGroup("command");
            AssertAssigned(OfficerJob);
            access.SetGroup("command", "replacement-code", new() { OfficerJob });
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() => Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.True,
            "Code rotation must revoke the client's earlier unlock as well as server assignment eligibility."));
        await Server.WaitAssertion(() =>
        {
            SEntMan.System<CMUEventAccessSystem>().RemoveGroup("command");
            Assert.That(SEntMan.System<GameTicker>().DoSpawn(ServerSession!, profile, station, OfficerJob, true,
                out _, out _, out _), Is.True,
                "The same station and spawn point must allow the job once its invitation gate is open.");
        });
    }

    [Test]
    public async Task LobbyAndLiveSlotChangesRespectRoundLifecycle()
    {
        await Server.WaitAssertion(() =>
        {
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetEnabled(true);
            access.SetGroup("opfor", "old-code", new() { OpforJob });
            Assert.That(access.TryRedeem(ServerSession!, "old-code", out var message), Is.True, message);
            slots.TryChange("opfor", OpforJob, 9, false, out _);
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new RoundRestartCleanupEvent());
            Assert.That(access.TryRedeem(ServerSession!, "old-code", out _), Is.False,
                "The next round cannot accept old codes.");

            Server.ResolveDependency<IConsoleHost>().ExecuteCommand("eventaccess enable");
            Server.ResolveDependency<IConsoleHost>().ExecuteCommand("eventslots add opfor CMUEventTestRifleman 3");
            Assert.That(slots.TryChange("opfor", OfficerJob, 0, true, out message), Is.True, message);
            Assert.That(slots.TryChange("govfor", GovforJob, -1, true, out message), Is.True, message);
            Server.CfgMan.SetCVar(CCVars.GameMap, StationMap.Id);
            SEntMan.System<GameTicker>().SetGamePreset((GamePresetPrototype) null!);
        });

        // Exercise the actual lobby -> map setup -> event slots -> job assignment ordering.
        await Server.WaitPost(() => SEntMan.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.System<GameTicker>().RunLevel, Is.EqualTo(GameRunLevel.InRound));
            var jobs = SEntMan.System<StationJobsSystem>();
            var slots = SEntMan.System<CMUEventSlotsSystem>();
            var station = SEntMan.System<StationSystem>().GetStations()
                .Single(uid => jobs.TryGetJobSlot(uid, OpforJob, out _));

            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(5),
                "Only this round's queued addition applies, after the map's two normal slots exist.");
            Assert.That(jobs.GetRoundStartJobs(station)[OpforJob], Is.EqualTo(5), "Ready players must see the additional slots.");
            Assert.That(jobs.GetJobs(station)[OfficerJob], Is.Zero);
            Assert.That(jobs.GetJobs(station)[GovforJob], Is.Null);
            Assert.That(jobs.GetOverflowJobs(station), Does.Contain(new ProtoId<JobPrototype>(GovforJob)));

            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(5), "A queued change may only apply once.");

            Assert.That(slots.TryChange("opfor", OpforJob, -1, false, out var message), Is.True, message);
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(4), "Live commands must take effect immediately.");
            Assert.That(slots.TryChange("opfor", OpforJob, -100, false, out _), Is.False);
            Assert.That(jobs.GetJobs(station)[OpforJob], Is.EqualTo(4), "A rejected removal must leave capacity intact.");
            Assert.That(slots.TryChange("govfor", GovforJob, 1, true, out message), Is.True, message);
            Assert.That(jobs.GetOverflowJobs(station), Does.Not.Contain(new ProtoId<JobPrototype>(GovforJob)),
                "Making a role finite must remove the old overflow path.");
        });
    }

    [Test]
    public async Task AdminPanelToggleSuspendsGatesAndRejectsChangesAfterDeadminning()
    {
        CMUEventSetupEui panel = default!;
        EntityUid station = default;
        await Server.WaitAssertion(() =>
        {
            station = CreateStation();
            var access = SEntMan.System<CMUEventAccessSystem>();
            access.SetGroup("opfor", "test-code", new() { OpforJob });
            Assert.That(access.CanAccessJob(ServerSession!.UserId, OpforJob), Is.True,
                "Configured codes must not restrict ordinary rounds until event mode is enabled.");
            Assert.That(SEntMan.System<CMUEventSlotsSystem>().TryChange("opfor", OpforJob, 3, false, out _), Is.False);
            panel = new CMUEventSetupEui();
            Server.ResolveDependency<EuiManager>().OpenEui(panel, ServerSession!);
        });
        await Pair.RunTicksSync(10);
        await Server.WaitAssertion(() =>
        {
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Enable));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.SaveGroup,
                group: "command", code: "officer-code", side: "opfor", roles: [OfficerJob]));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.AddSlots,
                side: "opfor", roles: [OpforJob], amount: 3));
            Assert.That(SEntMan.System<CMUEventAccessSystem>().CanAccessJob(ServerSession!.UserId, OfficerJob), Is.False);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<ClientAccess>().Enabled, Is.True);
            Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.True);
        });

        await Server.WaitAssertion(() =>
        {
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Disable));
            SEntMan.EventBus.RaiseEvent(EventSource.Local, new CMURoundJobsReadyEvent());
            Assert.That(SEntMan.System<StationJobsSystem>().GetJobs(station)[OpforJob], Is.EqualTo(2),
                "Disabling event mode before setup finishes must stop its queued slot changes.");
            Assert.That(SEntMan.System<CMUEventAccessSystem>().CanAccessJob(ServerSession!.UserId, OfficerJob), Is.True);

            Server.ResolveDependency<IAdminManager>().DeAdmin(ServerSession!);
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.Enable));
            panel.HandleMessage(new CMUEventSetupMessage(CMUEventSetupAction.RemoveGroup, group: "command"));
            Assert.That(SEntMan.System<CMUEventAccessSystem>().Enabled, Is.False);
            Assert.That(SEntMan.System<CMUEventAccessSystem>().GroupNames, Does.Contain("command"),
                "A stale admin window must not mutate settings after permission loss.");
            Assert.That(((CMUEventSetupState) panel.GetNewState()).Groups, Is.Empty);
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(CEntMan.System<ClientAccess>().Enabled, Is.False);
            Assert.That(CEntMan.System<ClientAccess>().IsLocked(OfficerJob), Is.False);
        });
    }
}
