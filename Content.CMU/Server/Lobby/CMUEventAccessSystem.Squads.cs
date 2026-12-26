using System.Linq;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.Squads.Preference;
using Content.Server.GameTicking;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Lobby;

public sealed partial class CMUEventAccessSystem
{
    [Dependency] private SquadSystem _squads = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    private bool _squadDirty;
    private bool _expired;

    public bool InProgress => _ticker.RunLevel == GameRunLevel.InRound;
    public bool LateJoinExpired => InProgress && Options.CloseAfterMinutes > 0 &&
        _ticker.RoundDuration() >= TimeSpan.FromMinutes(Options.CloseAfterMinutes);

    private void InitializeSquadRules()
    {
        SubscribeLocalEvent<SquadTeamComponent, ComponentStartup>((uid, _, _) =>
        {
            if (PveLobby && Prototype(uid) is { } proto && CMUPlatoonSquads.GetSlot(proto.ID) is >= 0 and var index)
            {
                var gov = CMUPlatoonSquads.Govfor[index] == proto.ID;
                var name = Options.Squads(gov)[index].Name;
                if (name.Length > 0)
                    _metadata.SetEntityName(uid, name);
            }
        });
        SubscribeLocalEvent<SquadMemberAddedEvent>((ref SquadMemberAddedEvent ev) => _squadDirty = PveLobby);
        SubscribeLocalEvent<SquadMemberRemovedEvent>((ref SquadMemberRemovedEvent ev) => _squadDirty = PveLobby);
    }

    private void RefreshSquadChanges()
    {
        if (!PveLobby || !_squadDirty && _expired == LateJoinExpired)
            return;
        _squadDirty = false;
        _expired = LateJoinExpired;
        RefreshDeployment();
    }

    private static string[] Ids(bool gov) => gov ? CMUPlatoonSquads.Govfor : CMUPlatoonSquads.Opfor;

    private bool ValidSquads(CMUPveSquad[]? rules, bool gov)
    {
        if (rules is not { Length: 3 })
            return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < rules.Length; i++)
        {
            if (rules[i] is not { } rule || !rule.Valid() ||
                !names.Add(rule.Name.Length == 0 ? _prototypes.Index<EntityPrototype>(Ids(gov)[i]).Name : rule.Name))
                return false;
        }
        return true;
    }

    private void ApplySquadNames()
    {
        foreach (var gov in new[] { true, false })
        {
            var ids = Ids(gov);
            for (var i = 0; i < ids.Length; i++)
            {
                if (!_squads.TryGetSquad(ids[i], out var squad))
                    continue;

                var custom = Options.Squads(gov)[i].Name;
                var name = custom.Length > 0 ? custom : _prototypes.Index<EntityPrototype>(ids[i]).Name;
                if (Name(squad) == name)
                    continue;

                _metadata.SetEntityName(squad, name);
                foreach (var member in squad.Comp.Members)
                {
                    if (Exists(member))
                        _squads.UpdateSquadTitle(member);
                }
            }
        }
    }

    private int Members(string id) =>
        _squads.TryGetSquad(id, out var squad) ? squad.Comp.Members.Count : 0;

    public int[] SquadMemberCounts() => PveLobby
        ? CMUPlatoonSquads.Govfor.Concat(CMUPlatoonSquads.Opfor).Select(Members).ToArray()
        : new int[6];

    private int SquadSpace(bool gov, bool late)
    {
        var free = 0;
        var rules = Options.Squads(gov);
        for (var i = 0; i < rules.Length; i++)
        {
            var rule = rules[i];
            var members = rule.Limit == 0 ? 0 : Members(Ids(gov)[i]);
            if (!rule.Accepts(late, members))
                continue;
            if (rule.Limit == 0)
                return int.MaxValue;
            free += rule.Limit - members;
        }
        return free;
    }

    private bool HasSquadSpace(JobPrototype job, bool late) =>
        StationSpawningSystem.CMURegularSquadSide(job) is not { } gov || SquadSpace(gov, late) > 0;

    // The roll happens before any members exist. Count seats across all jobs on the same side
    // using the roll's private job tables, leaving real station slots available for late joins.
    public Action<ProtoId<JobPrototype>>? LimitSquadRoll(
        Dictionary<EntityUid, Dictionary<ProtoId<JobPrototype>, int?>> tables)
    {
        if (!PveLobby)
            return null;

        var seats = new Dictionary<bool, int>();
        var sides = new Dictionary<ProtoId<JobPrototype>, bool>();
        foreach (var gov in new[] { true, false })
        {
            var space = SquadSpace(gov, false);
            if (space != int.MaxValue)
                seats[gov] = space;
        }
        if (seats.Count == 0)
            return null;
        foreach (var job in tables.Values.SelectMany(table => table.Keys).Distinct())
        {
            if (_prototypes.TryIndex(job, out var proto) &&
                StationSpawningSystem.CMURegularSquadSide(proto) is { } gov && seats.ContainsKey(gov))
                sides[job] = gov;
        }

        void CloseSide(bool gov)
        {
            foreach (var (job, side) in sides)
            {
                if (side != gov)
                    continue;
                foreach (var table in tables.Values)
                {
                    if (table.ContainsKey(job))
                        table[job] = 0;
                }
            }
        }

        foreach (var (gov, count) in seats)
        {
            if (count == 0)
                CloseSide(gov);
        }
        return job =>
        {
            if (sides.TryGetValue(job, out var gov) && --seats[gov] == 0)
                CloseSide(gov);
        };
    }
}
