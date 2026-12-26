using Content.Server.CMU14.Squads;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Roles;
using Content.Shared.CMU14.Squads.Preference;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server.Station.Systems;

// CMU14: round start squad distribution for GOVFOR/OPFOR.
public sealed partial class StationSpawningSystem
{
    /// <summary>
    /// Picks the regular squad a new GOVFOR/OPFOR member joins, honoring the character's squad
    /// preference where it keeps the platoon organized. See <see cref="CMUSquadPicker"/> for the rules.
    /// The Foxtrot squad opt-in is checked before this.
    /// </summary>
    private string? CMUPickSquad(
        string[] candidates,
        ProtoId<JobPrototype>? job,
        JobPrototype? originalPrototype,
        string? originalJobId,
        bool isSquadLeader,
        HumanoidCharacterProfile? profile)
    {
        var isRifleman = IsRoundRole(originalPrototype, "SquadRifleman") ||
                         originalJobId?.EndsWith("SquadRifleman", StringComparison.OrdinalIgnoreCase) == true;

        var role = isSquadLeader
            ? CMUSquadPickRole.SquadLeader
            : isRifleman
                ? CMUSquadPickRole.Rifleman
                : CMUSquadPickRole.Specialist;

        var operation = EntityManager.System<Content.Server.CMU14.Lobby.CMUEventAccessSystem>();
        var rules = operation.Options.Squads(candidates == _govforSquads);
        var squads = new List<CMUSquadPickCandidate>(candidates.Length);
        foreach (var candidate in candidates)
        {
            var rule = rules[CMUPlatoonSquads.GetSlot(candidate)];
            if (operation.PveLobby && !rule.Accepts(operation.InProgress, 0))
                continue;
            if (!_squadSystem.TryEnsureSquad(candidate, out var squad) ||
                operation.PveLobby && !rule.Accepts(operation.InProgress, squad.Comp.Members.Count))
                continue;

            var roleCount = job == null ? 0 : squad.Comp.Roles.GetValueOrDefault(job.Value);
            var led = isSquadLeader && CMUIsLedBySquadLeaderRole(squad);
            squads.Add(new CMUSquadPickCandidate(candidate, squad.Comp.Members.Count, roleCount, led));
        }

        var preferred = CMUPlatoonSquads.GetPreferred(profile?.SquadPreference?.Id, candidates);
        return CMUSquadPicker.Pick(squads, role, preferred) ?? (operation.PveLobby ? null : candidates[0]);
    }

    internal static bool? CMURegularSquadSide(JobPrototype job)
    {
        if (!ShouldAssignToSquad(job, job.ID) || IsAuxiliarySquadRole(job, job.ID))
            return null;

        return job.RoundSide switch
        {
            RoundJobSide.Govfor => true,
            RoundJobSide.Opfor => false,
            _ => null,
        };
    }

    /// <summary>
    /// Whether the squad's current leader holds a squad leader job, as opposed to having no leader or
    /// someone promoted to lead it in the field.
    /// </summary>
    private bool CMUIsLedBySquadLeaderRole(Entity<SquadTeamComponent> squad)
    {
        if (!_squadSystem.TryGetSquadLeader(squad, out var leader) ||
            CompOrNull<OriginalRoleComponent>(leader)?.Job is not { } leaderJob)
        {
            return false;
        }

        _prototypeManager.TryIndex(leaderJob, out var leaderPrototype);
        return IsSquadLeaderRole(leaderPrototype, leaderJob.Id);
    }
}
