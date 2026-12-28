using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Server.CMU14.TacticalMap.Reconstruction;
using Content.Server.CMU14.Round;
using Content.Shared.Administration;
using Content.Shared.CMU14.util;
using Robust.Shared.Prototypes;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Database;
using Content.Shared.Eui;
using Content.Shared.Maps;
using Robust.Server.Player;
using Robust.Shared.Console;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Lobby;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class CMUOperationCommand : LocalizedEntityCommands
{
    [Dependency] private EuiManager _euis = default!;
    public override string Command => "cmu-operation";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is { } player)
            _euis.OpenEui(new CMUOperationEui(), player);
    }
}

public sealed partial class CMUOperationEui : BaseEui
{
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IAdminLogManager _logs = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IEntitySystemManager _systems = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly CMUEventAccessSystem _access;
    private readonly GameTicker _ticker;
    private readonly AuRoundSystem _round;
    private readonly PlatoonSpawnRuleSystem _platoons;
    private readonly CMUEventSlotsSystem _slots;
    private readonly CMUEventSetupEui _events;
    private readonly CMUMapDraftSystem _drafts;
    public bool OpenEvents { get; init; }
    private string _feedback = "";
    private TimeSpan _next;
    private TimeSpan _nextSpawnMap;
    private AdminManager Admins => (AdminManager) _admins;
    private bool Allowed => _admins.HasAdminFlag(Player, AdminFlags.Admin | AdminFlags.Round);

    public CMUOperationEui()
    {
        IoCManager.InjectDependencies(this);
        _access = _systems.GetEntitySystem<CMUEventAccessSystem>();
        _ticker = _systems.GetEntitySystem<GameTicker>();
        _round = _systems.GetEntitySystem<AuRoundSystem>();
        _platoons = _systems.GetEntitySystem<PlatoonSpawnRuleSystem>();
        _slots = _systems.GetEntitySystem<CMUEventSlotsSystem>();
        _drafts = _systems.GetEntitySystem<CMUMapDraftSystem>();
        _events = new CMUEventSetupEui();
    }

    public override void Opened()
    {
        _admins.OnPermsChanged += OnPermissions;
        _access.Changed += OnChanged;
        _slots.Changed += OnChanged;
        _drafts.Changed += OnChanged;
        OnChanged();
    }

    public override void Closed()
    {
        _systems.GetEntitySystem<CMUTacticalReconstructionSystem>().CloseSpawnMap(this);
        _admins.OnPermsChanged -= OnPermissions;
        _access.Changed -= OnChanged;
        _slots.Changed -= OnChanged;
        _drafts.Changed -= OnChanged;
    }

    private void OnPermissions(AdminPermsChangedEventArgs args) => OnChanged();

    private void OnChanged()
    {
        if (Allowed)
            StateDirty();
        else
            Close();
    }

    public override EuiStateBase GetNewState() => !Allowed ? new CMUOperationState() : new CMUOperationState
    {
        CanAppoint = Admins.CanAppoint(Player),
        CanDraft = _drafts.CanEdit(Player),
        Drafts = _drafts.CanEdit(Player) ? _drafts.ListDrafts() : new(),
        Events = _events.Snapshot(),
        OpenEvents = OpenEvents,
        Players = _players.Sessions.OrderBy(p => p.Name)
            .Select(p => new CMUOperator(p.UserId, p.Name, Admins.IsGameMaster(p), Admins.IsStandingGm(p.UserId))).ToList(),
        OfflineGms = Admins.CanAppoint(Player) ? Admins.StandingGms
            .Where(p => !_players.TryGetSessionById(p.Id, out _))
            .Select(p => new CMUOperator(p.Id, p.Name, true, true)).ToList() : new(),
        Roles = _access.OperationRoles.ToList(),
        Exclusive = _access.Exclusive,
        Pve = _access.PveLobby,
        Options = _access.Options,
        SquadMembers = _access.SquadMemberCounts(),
        OpenSlots = _slots.OpenPveSlots(),
        LateJoinExpired = _access.LateJoinExpired,
        GovFleet = _access.GovFleet, OpFleet = _access.OpFleet,
        VehicleParts = _access.PveLobby && _ticker.RunLevel == GameRunLevel.PreRoundLobby ?
            _systems.GetEntitySystem<Content.Server._RMC14.Vehicle.VehicleSupplySystem>().OperationEquipment() : new(),
        Planet = _round.GetSelectedPlanetId() ?? "",
        Govfor = _platoons.GovforOff ? "" : _platoons.SelectedGovforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultGovforPlatoon ?? "",
        Opfor = _platoons.OpforOff ? "" : _platoons.SelectedOpforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultOpforPlatoon ?? "",
        Ships = _access.PveLobby ? _prototypes.EnumeratePrototypes<GameMapPrototype>()
            .Where(map => map.PveShip).ToDictionary(map => map.ID, map => map.MapName) : new(),
        EffectiveGovShip = _round.ResolveGovforShip(_ticker.Preset) ?? "",
        EffectiveOpShip = _round.ResolveOpforShip(_ticker.Preset) ?? "",
        Points = _drafts.CanEdit(Player) ? _drafts.SelectedPoints() : new(),
        OperationName = _access.OperationName,
        GhostOffers = _access.PveLobby && _ticker.RunLevel == GameRunLevel.InRound
            ? _systems.GetEntitySystem<Content.Server.Ghost.Roles.GhostRoleSystem>().OperationOffers() : new(),
        Briefing = _access.Briefing,
        Revision = _access.Revision,
        Feedback = _feedback,
        Paused = _ticker.Paused,
        Lobby = _ticker.RunLevel == GameRunLevel.PreRoundLobby,
    };

    private bool TryForce(string? unit, string? ship, out PlatoonPrototype? platoon)
    {
        platoon = null;
        if (unit == "")
            return ship == "";
        return unit is { Length: <= 128 } && ship is { Length: > 0 and <= 128 } &&
            _prototypes.TryIndex(unit, out platoon) && (ship == "-" ||
                _prototypes.TryIndex<GameMapPrototype>(ship, out var map) && map.PveShip);
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (IsShutDown)
            return;
        base.HandleMessage(msg);
        if (!Allowed)
        {
            Close();
            return;
        }
        if (msg is CMUSpawnMapRequest spawn)
        {
            var recon = _systems.GetEntitySystem<CMUTacticalReconstructionSystem>();
            if (spawn.Destination == CMUDeployment.Default)
            {
                recon.CloseSpawnMap(this);
                return;
            }
            if (spawn.Tile == null && _timing.RealTime < _nextSpawnMap)
            {
                SendMessage(new CMUSpawnMapReply(spawn.Id));
                return;
            }
            if (spawn.Tile == null)
                _nextSpawnMap = _timing.RealTime + TimeSpan.FromSeconds(1);
            SendMessage(recon.RequestSpawnMap(this, spawn));
            return;
        }
        if (msg is CMUEventSetupMessage events)
        {
            _events.Apply(events);
            StateDirty();
            return;
        }
        if (msg is not CMUOperationMessage request || _timing.RealTime < _next)
            return;
        _next = _timing.RealTime + TimeSpan.FromMilliseconds(100);
        _feedback = "";
        var changed = false;
        switch (request.Action)
        {
            case CMUOperationAction.Refresh:
                StateDirty();
                return;
            case CMUOperationAction.Appoint:
            case CMUOperationAction.Revoke:
                if (request.Player is { } id)
                    changed = request.Action == CMUOperationAction.Revoke && Admins.IsStandingGm(id)
                        ? Admins.RevokeStandingGm(Player, id)
                        : _players.TryGetSessionById(id, out var target) &&
                          Admins.SetGameMaster(Player, target, request.Action == CMUOperationAction.Appoint, request.Standing);

                break;
            case CMUOperationAction.Publish:
                if (_admins.HasAdminFlag(Player, AdminFlags.Spawn) ||
                    request.Roles?.All(role => role?.Items == "" && role.Gear == "" && role.Platoon == "") == true)
                    changed = _access.TryPublish(request, out _feedback);
                break;
            case CMUOperationAction.NewMapDraft:
            case CMUOperationAction.EditMapDraft:
            case CMUOperationAction.UseMapDraft:
            case CMUOperationAction.ClearMapDraft:
                changed = _drafts.Request(Player, request, out _feedback);
                if (changed && request.Action is CMUOperationAction.NewMapDraft or CMUOperationAction.EditMapDraft)
                {
                    Close();
                    return;
                }
                break;
            case CMUOperationAction.ReserveGhost:
                changed = _access.PveLobby && _ticker.RunLevel == GameRunLevel.InRound &&
                    _admins.HasAdminFlag(Player, AdminFlags.Spawn) &&
                    (request.Player == null || _players.TryGetSessionById(request.Player.Value, out _)) &&
                    _systems.GetEntitySystem<Content.Server.Ghost.Roles.GhostRoleSystem>().ReserveOperationRole(request.GhostRole, request.Player);
                break;
            case CMUOperationAction.SetAvailability:
                changed = _access.SetAvailability(request.Options, request.Revision);
                if (!changed)
                    _feedback = Loc.GetString("cmu-squads-reopen");
                break;
            case CMUOperationAction.SetFleet:
                changed = _admins.HasAdminFlag(Player, AdminFlags.Spawn) &&
                    (request.GovSide ? request.Govfor : request.Opfor) is { Length: > 0 and <= 128 } force &&
                    _access.SetFleet(request.GovSide, force, request.Fleet);
                break;
            case CMUOperationAction.SetForces:
                var oldGov = _platoons.SelectedGovforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultGovforPlatoon;
                var oldOp = _platoons.SelectedOpforPlatoon?.ID ?? _round.GetSelectedPlanet()?.DefaultOpforPlatoon;
                if (_access.PveLobby && _ticker.RunLevel == GameRunLevel.PreRoundLobby && _ticker.CurrentPreset == null &&
                    request.Planet is { Length: > 0 and <= 128 } &&
                    TryForce(request.Govfor, request.GovforShip, out var gov) &&
                    TryForce(request.Opfor, request.OpforShip, out var op) &&
                    _round.SetPlanet(request.Planet))
                {
                    _access.ResetFleets(oldGov != gov?.ID || _platoons.GovforOff, oldOp != op?.ID || _platoons.OpforOff);
                    _platoons.GovforOff = gov == null;
                    _platoons.OpforOff = op == null;
                    _platoons.SelectedGovforPlatoon = gov;
                    _platoons.SelectedOpforPlatoon = op;
                    _round.SetOperationShips(request.GovforShip, request.OpforShip);
                    _access.RefreshDeployment();
                    changed = true;
                    _feedback = Loc.GetString("cmu-op-forces-saved");
                }
                break;
            case CMUOperationAction.Pause:
                changed = _ticker.RunLevel == GameRunLevel.PreRoundLobby && _ticker.PauseStart();
                break;
            case CMUOperationAction.Countdown:
                if (_drafts.HasEditors)
                {
                    _feedback = Loc.GetString("cmu-map-busy");
                    break;
                }
                changed = request.Seconds is >= 5 and <= 86400 &&
                    _ticker.RestartLobbyCountdown(TimeSpan.FromSeconds(request.Seconds));
                break;
        }

        if (changed)
        {
            var detail = request.Action switch
            {
                CMUOperationAction.SetForces => $", planet {request.Planet}, govfor {request.Govfor}/{request.GovforShip}, opfor {request.Opfor}/{request.OpforShip}",
                CMUOperationAction.SetFleet when request.Fleet is { } fleet =>
                    $", side {(request.GovSide ? "govfor" : "opfor")}, custom {fleet.CustomAircraft}, aircraft [{string.Join(", ", fleet.Aircraft)}]",
                _ => "",
            };
            _logs.Add(LogType.AdminCommands, LogImpact.High,
                $"{Player.Name} used GM action {request.Action}, account {request.Player}, standing {request.Standing}, ghost role {request.GhostRole}, revision {_access.Revision}, seconds {request.Seconds}{detail}");
        }
        if (_feedback.Length == 0)
            _feedback = Loc.GetString(changed ? "cmu-operation-saved" : "cmu-operation-invalid");
        StateDirty();
    }
}
