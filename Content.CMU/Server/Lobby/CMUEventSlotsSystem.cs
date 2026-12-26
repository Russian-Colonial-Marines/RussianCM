using System.Linq;
using Content.Server.Chat.Managers;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.GameTicking;
using Content.Shared.Roles;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Lobby;

/// <summary>Changes live available slots, or queues changes until the lobby's maps and job rules have loaded.</summary>
public sealed partial class CMUEventSlotsSystem : EntitySystem
{
    [Dependency] private CMUEventAccessSystem _access = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private StationJobsSystem _jobs = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private StationSystem _stations = default!;
    [Dependency] private CMUEventJobTargetsSystem _targets = default!;
    [Dependency] private GameTicker _ticker = default!;

    private sealed record PendingChange(string Side, string Role, int Amount, bool Set);
    private readonly List<PendingChange> _pending = new();
    private readonly Dictionary<string, EntityUid> _pveStations = new();

    private bool _lateSlotsActive;

    public Dictionary<string, int> OpenPveSlots()
    {
        var result = new Dictionary<string, int>();
        foreach (var (job, station) in _pveStations)
        {
            if (HasComp<StationJobsComponent>(station) && _jobs.TryGetJobSlot(station, job, out var free))
                result[job] = free ?? -1;
        }
        return result;
    }

    // SpawnPlayers consumes the published slots before the ticker enters InRound.
    internal void ActivateLateSlots()
    {
        if (!_access.PveLobby || _lateSlotsActive)
            return;
        _lateSlotsActive = true;
        foreach (var (job, extra) in _access.Options.ExtraSlots)
        {
            if (_pveStations.TryGetValue(job, out var station) && HasComp<StationJobsComponent>(station))
                _jobs.TryAdjustJobSlot(station, job, extra);
        }
        Changed?.Invoke();
    }

    internal bool TryUpdateLateSlots(Dictionary<string, int> requested)
    {
        if (!_lateSlotsActive)
            return true;

        // Validate the entire edit before changing any station. Players may have joined while
        // the editor was open. Never remove a claimed place or recreate one on a later save.
        var previous = _access.Options.ExtraSlots;
        var changes = new List<(EntityUid Station, string Job, int Delta)>();
        var totals = new Dictionary<EntityUid, long>();
        foreach (var job in previous.Keys.Union(requested.Keys))
        {
            var delta = requested.GetValueOrDefault(job) - previous.GetValueOrDefault(job);
            if (delta == 0)
                continue;
            if (!_pveStations.TryGetValue(job, out var station) || !HasComp<StationJobsComponent>(station) ||
                !_jobs.TryGetJobSlot(station, job, out var available) || available is not { } free ||
                (long) free + delta is < 0 or > int.MaxValue)
                return false;

            // Event tools can separately set very large limits on this station.
            if (!totals.TryGetValue(station, out var total))
                total = _jobs.GetJobs(station).Values.Sum(n => (long) (n ?? 0));
            if (total + delta > int.MaxValue)
                return false;
            totals[station] = total + delta;
            changes.Add((station, job, delta));
        }

        foreach (var (station, job, delta) in changes)
            _jobs.TryAdjustJobSlot(station, job, delta);
        return true;
    }

    public bool CanLateJoin(NetUserId player, EntityUid station, string? job) => !_access.PveLobby ||
        job != null && _access.LateJoinAllowed(job) && _access.CanAccessJob(player, job) &&
        _pveStations.TryGetValue(job, out var destination) && destination == station && HasComp<StationJobsComponent>(station) &&
        _jobs.TryGetJobSlot(station, job, out var available) && available is null or > 0;
    public event Action? Changed;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMURoundJobsReadyEvent>(OnJobsReady);
        SubscribeLocalEvent<GameRunLevelChangedEvent>(ev =>
        {
            if (ev.New == GameRunLevel.InRound)
                ActivateLateSlots();
        });
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(_ =>
        {
            if (_lateSlotsActive)
                Changed?.Invoke();
        });
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _lateSlotsActive = false;
            _pveStations.Clear();
            ClearPending();
        });
    }

    public void ClearPending()
    {
        _pending.Clear();
        Changed?.Invoke();
    }

    public bool TryChange(string selector, string role, int amount, bool set, out string message)
    {
        if (!_access.Enabled)
        {
            message = Loc.GetString("cmu-event-disabled");
            return false;
        }
        if (!TryResolveJob(selector, role, out var job, out message))
            return false;

        if (_access.PveLobby && _access.GetOperationRole(job.ID) == null)
        {
            message = Loc.GetString("cmu-pve-unpublished");
            return false;
        }
        if ((set && amount < -1) || (!set && amount == 0))
        {
            message = Loc.GetString("cmu-event-slots-invalid-amount");
            return false;
        }

        if (_ticker.RunLevel == GameRunLevel.PreRoundLobby)
        {
            if (_access.PveLobby)
            {
                message = Loc.GetString("cmu-pve-limit-in-draft");
                return false;
            }
            _pending.Add(new PendingChange(selector, job.ID, amount, set));
            Changed?.Invoke();
            message = Loc.GetString("cmu-event-slots-queued", ("side", selector), ("job", job.LocalizedName));
            return true;
        }

        return TryApply(selector, job, amount, set, out message);
    }

    private bool TryResolveJob(string selector, string role, out JobPrototype job, out string message)
    {
        job = default!;
        if (!_targets.TryResolveSide(selector, out var side))
        {
            message = Loc.GetString("cmu-event-invalid-side", ("side", selector));
            return false;
        }

        var matches = _targets.GetJobs(side, role);
        if (matches.Count != 1)
        {
            message = Loc.GetString("cmu-event-slots-one-job", ("role", role), ("side", selector));
            return false;
        }

        job = matches[0];
        message = string.Empty;
        return true;
    }

    private bool TryFindStation(JobPrototype job, out EntityUid station)
    {
        // Use the same ship/planet routing as AddJobsRuleSystem. Other maps may retain closed
        // copies of the same job, so job-ID presence alone does not identify the active station.
        if (_access.PveLobby && _pveStations.TryGetValue(job.ID, out station))
            return Exists(station);
        var configured = new HashSet<EntityUid>();
        var planet = _round.GetSelectedPlanet();
        if (planet != null && job.RoundSide is RoundJobSide.Govfor or RoundJobSide.Opfor)
        {
            var inShip = job.RoundSide == RoundJobSide.Govfor ? planet.GovforInShip : planet.OpforInShip;
            if (!inShip)
            {
                if (_stations.GetStationInMap(_ticker.DefaultMap) is { } main && HasComp<StationJobsComponent>(main))
                    configured.Add(main);
            }
            else
            {
                // Faction tags also belong to deployed dropships. Only the selected carrier's
                // loaded grids identify the station that owns this side's job slots.
                var preset = _ticker.CurrentPreset ?? _ticker.Preset;
                var ship = job.RoundSide == RoundJobSide.Govfor
                    ? _round.ResolveGovforShip(preset)
                    : _round.ResolveOpforShip(preset);
                if (!string.IsNullOrEmpty(ship) && _round.TryGetLoadedShipGrids(ship, job.RoundSide == RoundJobSide.Govfor ? "govfor" : "opfor", out var grids))
                {
                    foreach (var grid in grids)
                    {
                        if (_stations.GetOwningStation(grid) is { } owner && HasComp<StationJobsComponent>(owner))
                            configured.Add(owner);
                    }
                }
            }
        }

        if (configured.Count > 0)
        {
            station = configured.Count == 1 ? configured.First() : EntityUid.Invalid;
            return configured.Count == 1;
        }

        var exact = new List<EntityUid>();
        var sameSide = new List<EntityUid>();
        var query = EntityQueryEnumerator<StationJobsComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            var available = _jobs.GetJobs(uid, comp);
            if (available.ContainsKey(job.ID))
                exact.Add(uid);
            if (available.Keys.Any(id => _prototypes.TryIndex(id, out var other) && other.RoundSide == job.RoundSide))
                sameSide.Add(uid);
        }

        // A role may not be enabled on this map yet. Use the side's station only when unambiguous.
        var candidates = exact.Count == 0 ? sameSide : exact;
        station = candidates.Count == 1 ? candidates[0] : EntityUid.Invalid;
        return candidates.Count == 1;
    }

    private bool TryApply(string selector, JobPrototype job, int amount, bool set, out string message)
    {
        if (!TryFindStation(job, out var station))
        {
            message = Loc.GetString("cmu-event-slots-no-station", ("job", job.LocalizedName));
            return false;
        }

        var exists = _jobs.TryGetJobSlot(station, job, out var available);
        if (!set && exists && available == null)
        {
            message = Loc.GetString("cmu-event-slots-already-unlimited");
            return false;
        }

        var result = set ? amount : (long) (available ?? 0) + amount;
        var total = _jobs.GetJobs(station).Where(pair => pair.Key.Id != job.ID).Sum(pair => (long) (pair.Value ?? 0));
        if (result < -1 || (!set && result < 0) || result > int.MaxValue || total + Math.Max(result, 0) > int.MaxValue)
        {
            message = Loc.GetString("cmu-event-slots-invalid-amount");
            return false;
        }

        if (result == -1)
            _jobs.MakeJobUnlimited(station, job);
        else
            _jobs.TrySetJobSlot(station, job, (int) result, createSlot: true);

        // Keep round-start minimums and overflow bookkeeping consistent with the available slots.
        _jobs.SetEventRoundStartSlots(station, job.ID, (int) result, set, amount);
        var display = result == -1 ? Loc.GetString("cmu-event-slots-unlimited") : result.ToString();
        message = Loc.GetString("cmu-event-slots-changed", ("side", selector), ("job", job.LocalizedName), ("count", display));
        Changed?.Invoke();
        return true;
    }

    public List<string> Describe(string selector)
    {
        var lines = new List<string>();
        if (!_targets.TryResolveSide(selector, out var side))
        {
            lines.Add(Loc.GetString("cmu-event-invalid-side", ("side", selector)));
            return lines;
        }
        foreach (var pending in _pending)
        {
            if (!_targets.TryResolveSide(pending.Side, out var pendingSide) || pendingSide != side)
                continue;
            var name = _prototypes.TryIndex<JobPrototype>(pending.Role, out var pendingJob)
                ? pendingJob.LocalizedName : pending.Role;
            lines.Add(Loc.GetString("cmu-event-slots-pending", ("side", pending.Side), ("job", name),
                ("operation", pending.Set ? "set" : "add"), ("amount", pending.Amount)));
        }

        var query = EntityQueryEnumerator<StationJobsComponent>();
        while (query.MoveNext(out var station, out var comp))
        {
            foreach (var (id, amount) in _jobs.GetJobs(station, comp).OrderBy(pair => pair.Key.Id))
            {
                if (!_prototypes.TryIndex(id, out var job) || job.RoundSide != side)
                    continue;
                lines.Add($"{job.LocalizedName}: {amount?.ToString() ?? Loc.GetString("cmu-event-slots-unlimited")}");
            }
        }
        return lines;
    }

    private void ApplyPveRoster()
    {
        _lateSlotsActive = false;
        var roster = new Dictionary<EntityUid, List<CMUOperationRole>>();
        var stations = EntityQueryEnumerator<StationJobsComponent>();
        while (stations.MoveNext(out var station, out _))
            roster.Add(station, new());
        _pveStations.Clear();
        foreach (var role in _access.OperationRoles)
        {
            var job = _prototypes.Index<JobPrototype>(role.Job);
            if (!TryFindStation(job, out var destination) || !HasComp<StationSpawningComponent>(destination))
            {
                var planet = _stations.GetStationInMap(_ticker.DefaultMap);
                if (planet is { } main && roster.ContainsKey(main) && HasComp<StationSpawningComponent>(main))
                    destination = main;
                else if (roster.Count == 1)
                    destination = roster.Keys.First();
                else
                {
                    _chat.SendAdminAlert(Loc.GetString("cmu-event-slots-no-station", ("job", job.LocalizedName)));
                    continue;
                }
            }
            _pveStations[role.Job] = destination;
            roster[destination].Add(role);
        }
        foreach (var (station, roles) in roster)
            _jobs.ReplacePveRoster(station, roles);
    }

    private void OnJobsReady(CMURoundJobsReadyEvent ev)
    {
        if (!_access.Enabled && !_access.HasOperation)
        {
            ClearPending();
            return;
        }
        if (_access.PveLobby)
        {
            ApplyPveRoster();
            ClearPending();
            return;
        }
        foreach (var pending in _pending.Where(_ => _access.Enabled))
        {
            if (TryResolveJob(pending.Side, pending.Role, out var job, out var error) &&
                TryApply(pending.Side, job, pending.Amount, pending.Set, out error))
                Log.Info(error);
            else
            {
                Log.Error(error);
                _chat.SendAdminAlert(error);
            }
        }
        foreach (var role in _access.OperationRoles)
        {
            var job = _prototypes.Index<JobPrototype>(role.Job);
            if (!TryApply(job.RoundSide.ToString(), job, role.Slots, true, out var error))
                _chat.SendAdminAlert(error);
        }
        ClearPending();
    }
}
