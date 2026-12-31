using System.Linq;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared._RMC14.Marines.Roles.Ranks;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.util;
using Content.Server.CMU14.Round;
using Robust.Shared.Configuration;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Lobby;

public sealed partial class CMUEventAccessSystem
{
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IComponentFactory _kitFactory = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private PlayTimeTrackingManager _playtime = default!;

    private sealed record Rule(CMUOperationRole Role, HashSet<NetUserId> Accounts, TimeSpan? ReleaseAt);

    private readonly Dictionary<string, Rule> _roles = new();
    private readonly HashSet<ProtoId<JobPrototype>> _unlisted = new();
    private readonly Dictionary<NetUserId, Dictionary<string, JobPriority>> _choices = new();
    private readonly Dictionary<NetUserId, (TimeSpan Reset, int Count)> _choiceRates = new();
    private TimeSpan? _nextRelease;
    public string OperationName { get; private set; } = "";
    public string Briefing { get; private set; } = "";
    public bool Exclusive { get; private set; }
    public int Revision { get; private set; }
    public bool HasOperation => _roles.Count != 0 || Briefing.Length != 0;
    public IEnumerable<CMUOperationRole> OperationRoles => _roles.Values.Select(rule => rule.Role);

    public CMUOperationRole? GetOperationRole(string? job) =>
        job == null ? null : _roles.GetValueOrDefault(job)?.Role;

    public CMUOperationFleet GovFleet { get; private set; } = new();
    public CMUOperationFleet OpFleet { get; private set; } = new();

    public void ResetFleets(bool gov, bool op)
    {
        if (gov)
            GovFleet = new() { Revision = GovFleet.Revision + 1 };
        if (op)
            OpFleet = new() { Revision = OpFleet.Revision + 1 };
    }

    public bool SetFleet(bool gov, string unit, CMUOperationFleet? fleet)
    {
        if (!PveLobby || _ticker.RunLevel != GameRunLevel.PreRoundLobby || _ticker.CurrentPreset != null ||
            fleet == null || fleet.Revision != (gov ? GovFleet : OpFleet).Revision ||
            fleet.Aircraft is not { Count: <= 16 } || fleet.Blocked is not { Count: <= 512 } ||
            fleet.Blocked.Any(id => id is not { Length: > 0 and <= 128 } || !_prototypes.HasIndex<EntityPrototype>(id)) ||
            !_prototypes.TryIndex<PlatoonPrototype>(unit, out var prototype))
            return false;
        var planet = EntityManager.System<AuRoundSystem>().GetSelectedPlanet();
        var forces = EntityManager.System<PlatoonSpawnRuleSystem>();
        var selected = gov ? forces.SelectedGovforPlatoon?.ID ?? planet?.DefaultGovforPlatoon :
            forces.SelectedOpforPlatoon?.ID ?? planet?.DefaultOpforPlatoon;
        var paths = prototype.CompatibleDropships.Concat(prototype.CompatibleFighters)
            .Where(path => CMUOperationAircraft.Allowed(planet?.MapId, path)).Select(p => p.ToString()).ToHashSet();
        if (unit != selected || (gov ? forces.GovforOff : forces.OpforOff) ||
            fleet.CustomAircraft && fleet.Aircraft.Any(id => !paths.Contains(id)))
            return false;
        if (!fleet.CustomAircraft)
            fleet.Aircraft.Clear();
        fleet.Revision++;
        if (gov)
            GovFleet = fleet;
        else
            OpFleet = fleet;
        RefreshDeployment();
        return true;
    }

    public bool PveLobby { get; private set; }
    public CMUPveOptions Options { get; private set; } = new();

    public bool SetAvailability(CMUPveOptions? options, int rosterRevision)
    {
        if (!PveLobby || rosterRevision != Revision || options == null || options.Revision != Options.Revision ||
            !ValidSquads(options.GovSquads, true) || !ValidSquads(options.OpSquads, false) ||
            options.CloseAfterMinutes is < 0 or > 1440 ||
            options.Closed is not { Count: <= 96 } ||
            options.Closed.Any(id => id == null || !_roles.ContainsKey(id)) ||
            options.ExtraSlots is not { Count: <= 96 } ||
            options.ExtraSlots.Any(pair => pair.Value is < 1 or > CMUPveOptions.MaxExtraSlots ||
                GetOperationRole(pair.Key) is not { Slots: > 0 }) ||
            !EntityManager.System<CMUEventSlotsSystem>().TryUpdateLateSlots(options.ExtraSlots))
            return false;
        Options = new CMUPveOptions
        {
            LateJoin = options.LateJoin, Closed = options.Closed.Distinct().ToList(),
            CloseAfterMinutes = options.CloseAfterMinutes,
            ExtraSlots = new(options.ExtraSlots),
            GovSquads = options.GovSquads.ToArray(), OpSquads = options.OpSquads.ToArray(), Revision = Options.Revision + 1,
        };
        ApplySquadNames();
        RefreshDeployment();
        return true;
    }

    public bool LateJoinAllowed(string job) => !PveLobby ||
        Options.LateJoin && !LateJoinExpired && _roles.ContainsKey(job) && !Options.Closed.Contains(job) &&
        HasSquadSpace(_prototypes.Index<JobPrototype>(job), true);


    public PlatoonPrototype? OperationPlatoon(JobPrototype job, CMUOperationRole role)
    {
        if (role.Platoon.Length > 0)
            return _prototypes.Index<PlatoonPrototype>(role.Platoon);
        var side = EntityManager.System<PlatoonSpawnRuleSystem>();
        var planet = EntityManager.System<AuRoundSystem>().GetSelectedPlanet();
        var id = CMUOperationUnits.SidePlatoon(job,
            side.GovforOff ? "" : side.SelectedGovforPlatoon?.ID ?? planet?.DefaultGovforPlatoon ?? "",
            side.OpforOff ? "" : side.SelectedOpforPlatoon?.ID ?? planet?.DefaultOpforPlatoon ?? "");
        return id.Length > 0 && _prototypes.TryIndex<PlatoonPrototype>(id, out var platoon) ? platoon : null;
    }

    public void RefreshDeployment()
    {
        SendStates();
        Changed?.Invoke();
    }

    private void SetLobbyDefaults()
    {
        ResetFleets(true, true);
        Options = new CMUPveOptions();
        PveLobby = _configuration.GetCVar(CCVars.CMUPveLobby);
        if (!PveLobby)
            return;

        Exclusive = true;
        foreach (var role in CMUOperationDefaults.MarineSquad())
            _roles.Add(role.Job, new Rule(role, new HashSet<NetUserId>(), null));
        UpdateUnlisted();
    }

    private void ClearOperation()
    {
        _roles.Clear();
        _choices.Clear();
        _choiceRates.Clear();
        _unlisted.Clear();
        _nextRelease = null;
        Exclusive = false;
        OperationName = Briefing = "";
        SetLobbyDefaults();
        Revision++;
        if (_admins is AdminManager admins)
            admins.ClearGameMasters();
    }

    public bool TryPublish(CMUOperationMessage request, out string feedback)
    {
        feedback = Loc.GetString("cmu-operation-invalid");
        if (_ticker.RunLevel != GameRunLevel.PreRoundLobby || request.Roles is not { Count: <= 96 } ||
            request.OperationName is not { Length: <= 48 } || request.OperationName.Any(char.IsControl) ||
            request.Briefing is not { Length: <= 500 } || (request.Exclusive || PveLobby) && request.Roles.Count == 0)
            return false;
        if (request.Revision != Revision)
        {
            feedback = Loc.GetString("cmu-operation-stale");
            return false;
        }

        var catalog = CMUEventJobCatalog.GetJobs(_prototypes, PveLobby).ToDictionary(job => job.ID);
        var edits = new Dictionary<string, Rule>();
        foreach (var role in request.Roles)
        {
            if (role?.Job is not { Length: > 0 and <= 128 } || !catalog.TryGetValue(role.Job, out var job) ||
                edits.ContainsKey(role.Job) || role.Slots is not -1 and (< 1 or > 500) ||
                role.LockMinutes is < 0 or > 1440 || role.PlayMinutes is < CMUOperationDefaults.NoPlaytime or > 1000000 ||
                role.PlayMinutes == CMUOperationDefaults.NoPlaytime && !PveLobby ||
                role.Roster is not { Length: <= 2048 } || role.Rank is not { Length: <= 128 } ||
                !CMUOperationLanguages.Valid(role.Languages, role.OnlyLanguages, _prototypes) ||
                role.Platoon is not { Length: <= 128 } ||
                role.Platoon.Length > 0 && (!PveLobby || !CMUOperationUnits.Military(job) ||
                    !_prototypes.HasIndex<PlatoonPrototype>(role.Platoon)) ||
                role.Gear is not { Length: <= 128 } || !Enum.IsDefined(role.Destination) ||
                !float.IsFinite(role.X) || !float.IsFinite(role.Y) || Math.Abs(role.X) > 10000 || Math.Abs(role.Y) > 10000 ||
                role.Rank.Length > 0 && !_prototypes.HasIndex<RankPrototype>(role.Rank) ||
                !CMUOperationKit.Valid(role.Items, _prototypes, _kitFactory) ||
                (role.Gear.Length > 0 || role.Items.Length > 0) && job.JobEntity != null ||
                role.Gear.Length > 0 && !_prototypes.HasIndex<StartingGearPrototype>(role.Gear))
                return false;

            var accounts = new HashSet<NetUserId>();
            foreach (var name in role.Roster.Split([',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (Guid.TryParse(name, out var guid) && guid != Guid.Empty)
                    accounts.Add(new NetUserId(guid));
                else if (_players.Sessions.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } player)
                    accounts.Add(player.UserId);
                else
                {
                    feedback = Loc.GetString("cmu-operation-unknown", ("name", name));
                    return false;
                }
            }
            if (accounts.Count == 0 && (role.LockMinutes > 0 || role.Roster.Length != 0))
                return false;

            // Preserve identities across renames, reconnects and subsequent edits from another GM.
            var roster = string.Join(",", accounts.OrderBy(id => id.ToString()));
            if (roster.Length > 2048)
                return false;
            var canonical = role with { Roster = roster };
            TimeSpan? expiry = role.LockMinutes == 0 ? null : _timing.RealTime + TimeSpan.FromMinutes(role.LockMinutes);
            if (_roles.TryGetValue(role.Job, out var old) && old.Role.Roster == roster && old.Role.LockMinutes == role.LockMinutes)
                expiry = old.ReleaseAt;
            edits.Add(role.Job, new Rule(canonical, accounts, expiry));
        }

        _roles.Clear();
        foreach (var (id, rule) in edits)
            _roles.Add(id, rule);
        Exclusive = PveLobby || request.Exclusive;
        Options.Closed.RemoveAll(id => !_roles.ContainsKey(id));
        foreach (var id in Options.ExtraSlots.Keys.ToArray())
        {
            if (GetOperationRole(id) is not { Slots: > 0 })
                Options.ExtraSlots.Remove(id);
        }
        OperationName = request.OperationName.Trim();
        Briefing = request.Briefing.Trim();
        UpdateUnlisted();
        foreach (var (player, choices) in _choices.ToArray())
        {
            foreach (var job in choices.Keys.ToArray())
            {
                if (!_roles.ContainsKey(job) || !CanAccessJob(player, job))
                    choices.Remove(job);
            }
            if (choices.Count == 0)
                _choices.Remove(player);
        }
        Revision++;
        UpdateRelease();
        SendStates();
        Changed?.Invoke();
        feedback = Loc.GetString("cmu-operation-saved");
        return true;
    }

    private void UpdateUnlisted()
    {
        _unlisted.Clear();
        if (Exclusive)
        {
            foreach (var job in _prototypes.EnumeratePrototypes<JobPrototype>())
            {
                if (!_roles.ContainsKey(job.ID))
                    _unlisted.Add(job.ID);
            }
        }
    }

    private void UpdateRelease() => _nextRelease = _roles.Values.Select(rule => rule.ReleaseAt)
        .Where(time => time > _timing.RealTime).Min();

    public override void Update(float frameTime)
    {
        RefreshSquadChanges();
        if (_nextRelease == null || _timing.RealTime < _nextRelease)
            return;

        UpdateRelease();
        SendStates();
        Changed?.Invoke();
    }

    private bool Reserved(Rule rule) =>
        rule.Accounts.Count > 0 && (rule.ReleaseAt == null || _timing.RealTime < rule.ReleaseAt);

    private bool CanAccessOperation(NetUserId player, string job)
    {
        if (!_roles.TryGetValue(job, out var rule))
            return !Exclusive;
        if (Reserved(rule) && !rule.Accounts.Contains(player))
            return false;
        return rule.Role.PlayMinutes <= 0 || _players.TryGetSessionById(player, out var session) &&
            _playtime.TryGetTrackerTimes(session, out _) &&
            _playtime.GetOverallPlaytime(session).TotalMinutes >= rule.Role.PlayMinutes;
    }

    // List a small sample of the issued kit without sending any private roster details.
    private List<string> GearIcons(CMUOperationRole role, JobPrototype job, PlatoonPrototype? platoon)
    {
        if (role.Items.Length == 0 && role.Gear.Length == 0)
            return new();
        var basis = CMUOperationUnits.Issued(_prototypes, _kitFactory, job, platoon, role.Gear);
        var kit = CMUOperationKit.Apply(basis, role.Items);
        return CMUOperationKit.Icons(kit, role.Items).Take(5).ToList();
    }

    private void SendBoard(ICommonSession player, HashSet<ProtoId<JobPrototype>> locked)
    {
        var roles = new List<CMUOperationListing>();
        foreach (var rule in _roles.Values)
        {
            var role = rule.Role;
            var job = _prototypes.Index<JobPrototype>(role.Job);
            var platoon = PveLobby ? OperationPlatoon(job, role) : null;
            roles.Add(new CMUOperationListing(role.Job, role.Slots, locked.Contains(role.Job), Reserved(rule),
                role.PlayMinutes, role.Gear.Length == 0 && role.Items.Length == 0, role.Rank, role.Destination,
                GetOperationPriority(player.UserId, role.Job), GearIcons(role, job, platoon), platoon?.ID ?? "",
                !PveLobby || HasSquadSpace(job, false), LateJoinAllowed(role.Job)));
        }
        RaiseNetworkEvent(new CMUOperationBoard(Briefing, roles, Exclusive, GetOperationChoice(player.UserId), PveLobby) { Options = Options },
            player.Channel);
    }

    private void OnChooseRole(CMUChooseOperationRole request, EntitySessionEventArgs args)
    {
        var session = args.SenderSession;
        var id = session.UserId;
        if (!HasOperation || _ticker.RunLevel != GameRunLevel.PreRoundLobby || !Enum.IsDefined(request.Priority))
            return;

        // Allow quick successive clicks on different roles while limiting expensive board refreshes.
        var rate = _choiceRates.GetValueOrDefault(id);
        if (_timing.RealTime >= rate.Reset)
            rate = (_timing.RealTime + TimeSpan.FromSeconds(1), 0);
        if (rate.Count >= 20)
            return;
        _choiceRates[id] = (rate.Reset, rate.Count + 1);

        if (request.Job == null)
            _choices.Remove(id);
        else if (request.Job is { Length: <= 128 } job && _roles.ContainsKey(job) &&
                 (request.Priority == JobPriority.Never || CanAccessJob(id, job)))
        {
            if (!_choices.TryGetValue(id, out var choices))
                _choices[id] = choices = new();
            if (!PveLobby)
                choices.Clear();
            if (request.Priority == JobPriority.Never)
                choices.Remove(job);
            else
            {
                var priority = PveLobby ? request.Priority : JobPriority.High;
                if (priority == JobPriority.High)
                {
                    foreach (var previous in choices.Keys.ToArray())
                    {
                        if (choices[previous] == JobPriority.High)
                            choices[previous] = JobPriority.Medium;
                    }
                }
                choices[job] = priority;
            }
            if (choices.Count == 0)
                _choices.Remove(id);
        }
        SendBoard(session, GetLockedJobs(id));
    }

    public JobPriority GetOperationPriority(NetUserId player, string job) =>
        _choices.TryGetValue(player, out var choices) && choices.TryGetValue(job, out var priority) &&
        _roles.ContainsKey(job) && CanAccessJob(player, job) ? priority : JobPriority.Never;

    public string? GetOperationChoice(NetUserId id) => _choices.TryGetValue(id, out var choices)
        ? choices.OrderByDescending(pair => pair.Value).FirstOrDefault(pair => CanAccessJob(id, pair.Key)).Key
        : null;

    // Apply the round's choices only to the copies used for assignment. Never means no application.
    public void ApplyOperationChoices(Dictionary<NetUserId, HumanoidCharacterProfile> profiles)
    {
        foreach (var (id, profile) in profiles.ToArray())
        {
            var priorities = new Dictionary<ProtoId<JobPrototype>, JobPriority>();
            if (_choices.TryGetValue(id, out var choices))
            {
                foreach (var (job, priority) in choices)
                {
                    if (_roles.ContainsKey(job) && CanAccessJob(id, job))
                        priorities[job] = priority;
                }
            }
            if (PveLobby || priorities.Count > 0)
                profiles[id] = profile.WithJobPriorities(priorities);
        }
    }
}
