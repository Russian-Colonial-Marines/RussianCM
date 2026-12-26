using Content.Server.Station.Components;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server.Station.Systems;

public sealed partial class StationJobsSystem
{
    // Resolve the destination first, then replace every source of map and overflow slots together.
    public void ReplacePveRoster(EntityUid station, IReadOnlyList<Content.Shared.CMU14.Lobby.CMUOperationRole> roles)
    {
        var comp = Comp<StationJobsComponent>(station);
        comp.SetupAvailableJobs = new();
        comp.JobList = new();
        comp.JobSlotScaling = null;
        comp.TotalJobs = 0;
        var overflow = new HashSet<ProtoId<JobPrototype>>();
        foreach (var role in roles)
        {
            comp.SetupAvailableJobs[role.Job] = new[] { role.Slots, role.Slots };
            comp.JobList[role.Job] = role.Slots == -1 ? null : role.Slots;
            if (role.Slots == -1)
                overflow.Add(role.Job);
            else
                comp.TotalJobs += role.Slots;
        }
        comp.MidRoundTotalJobs = comp.TotalJobs;
        comp.OverflowJobs = overflow;
        UpdateJobsAvailable();
    }

    /// <summary>Synchronizes event changes with round-start minimums and the job picker's overflow list.</summary>
    public void SetEventRoundStartSlots(EntityUid station, ProtoId<JobPrototype> job, int available, bool set, int delta)
    {
        if (!TryComp<StationJobsComponent>(station, out var comp))
            return;

        var minimum = GetRoundStartJobs(station, comp).GetValueOrDefault(job) ?? 0;
        var updated = set ? available : (int) Math.Clamp((long) minimum + delta, 0, Math.Max(available, 0));
        SetRoundStartJobSlot(station, job, updated, comp);
        var overflow = new HashSet<ProtoId<JobPrototype>>(comp.OverflowJobs);
        if (available == -1)
            overflow.Add(job);
        else
            overflow.Remove(job);
        comp.OverflowJobs = overflow;
    }
}
