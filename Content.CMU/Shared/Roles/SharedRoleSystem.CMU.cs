using Content.Shared._RMC14.Roles;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Traits;
using Robust.Shared.Prototypes;

// ReSharper disable CheckNamespace
namespace Content.Shared.Roles;

public abstract partial class SharedRoleSystem
{
    private readonly Dictionary<string, (HashSet<JobRequirement>? Source, HashSet<JobRequirement>? Result)> _cmuTraitJobLimits = new();
    private int _cmuTraitCount = -1;

    /// <summary>
    ///     Adds a "can't have these traits" requirement for every trait whose <see cref="TraitPrototype.CMUAllowedJobs"/>
    ///     leaves this job out.
    /// </summary>
    private HashSet<JobRequirement>? CMUWithTraitJobLimits(JobPrototype job, HashSet<JobRequirement>? requirements)
    {
        var result = CMUCachedTraitLimits(job, requirements);
        if (result == null || result.Count == 0)
            return result;

        var query = new CMUJobPlaytimeQuery(job.ID);
        RaiseLocalEvent(ref query);
        if (!query.Waived)
            return result;

        // The cached requirements belong to the job and must survive roster changes.
        var filtered = new HashSet<JobRequirement>(result);
        filtered.RemoveWhere(requirement => requirement is DepartmentTimeRequirement or RoleTimeRequirement
            or OverallPlaytimeRequirement or TotalJobsTimeRequirement or TotalDepartmentsTimeRequirement);
        return filtered;
    }

    private HashSet<JobRequirement>? CMUCachedTraitLimits(JobPrototype job, HashSet<JobRequirement>? requirements)
    {
        var traitCount = ProtoMan.Count<TraitPrototype>();
        if (traitCount != _cmuTraitCount)
        {
            _cmuTraitJobLimits.Clear();
            _cmuTraitCount = traitCount;
        }

        if (_cmuTraitJobLimits.TryGetValue(job.ID, out var cached) && ReferenceEquals(cached.Source, requirements))
            return cached.Result;

        var banned = new HashSet<ProtoId<TraitPrototype>>();
        foreach (var trait in ProtoMan.EnumeratePrototypes<TraitPrototype>())
        {
            if (trait.CMUAllowedJobs is { } allowed && !allowed.Contains(job.ID))
                banned.Add(trait.ID);
        }

        var result = requirements;
        if (banned.Count > 0)
        {
            result = requirements == null ? new HashSet<JobRequirement>() : new HashSet<JobRequirement>(requirements);
            result.Add(new TraitsRequirement { Inverted = true, Traits = banned });
        }

        _cmuTraitJobLimits[job.ID] = (requirements, result);
        return result;
    }
}
