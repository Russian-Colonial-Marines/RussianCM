using System.Linq;
using Content.Shared.Item;
using Content.Shared.Storage;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.CMU14.util;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Lobby;

public static class CMUOperationUnits
{
    public static bool Military(JobPrototype job) => job.RoundSide is RoundJobSide.Govfor or RoundJobSide.Opfor;

    public static string SidePlatoon(JobPrototype job, string govfor, string opfor) => job.RoundSide switch
    {
        RoundJobSide.Govfor => govfor,
        RoundJobSide.Opfor => opfor,
        _ => "",
    };

    // The original station job remains the identity used by access checks, reservations and preferences.
    public static JobPrototype Variant(IPrototypeManager prototypes, JobPrototype job, string platoon)
    {
        if (platoon.Length == 0 || !Military(job))
            return job;
        var force = platoon == "WEYU" ? "WYPMC" : platoon;
        return prototypes.TryIndex<JobPrototype>(job.ID + force, out var variant) &&
            variant.RoundForce == force && variant.RoundSide == job.RoundSide &&
            variant.RoundRole == job.RoundRole && variant.JobEntity == job.JobEntity ? variant : job;
    }

    /// <summary>
    ///     A container is only swapped for one that holds at least as much, so whatever the starting gear or loadout
    ///     puts in it still fits and nothing is lost.
    /// </summary>
    public static bool Fits(IPrototypeManager prototypes, IComponentFactory factory, EntProtoId original, EntProtoId replacement)
    {
        if (!prototypes.TryIndex(original, out var originalProto) ||
            !originalProto.TryGetComponent(out StorageComponent? originalStorage, factory))
        {
            return true;
        }

        if (!prototypes.TryIndex(replacement, out var replacementProto) ||
            !replacementProto.TryGetComponent(out StorageComponent? replacementStorage, factory))
        {
            return false;
        }

        if (CMUGridArea(replacementStorage) < CMUGridArea(originalStorage) ||
            CMUMaxSizeWeight(prototypes, replacementStorage) < CMUMaxSizeWeight(prototypes, originalStorage) ||
            replacementStorage.Whitelist != null && originalStorage.Whitelist == null)
        {
            return false;
        }

        return true;
    }

    private static int CMUGridArea(StorageComponent storage)
    {
        var area = 0;
        foreach (var box in storage.Grid)
        {
            area += (box.Width + 1) * (box.Height + 1);
        }

        return area;
    }

    private static int CMUMaxSizeWeight(IPrototypeManager prototypes, StorageComponent storage)
    {
        return storage.MaxItemSize is { } size && prototypes.TryIndex(size, out ItemSizePrototype? sizeProto)
            ? sizeProto.Weight
            : int.MaxValue;
    }

    // Resolve unit swaps before applying GM edits. The preview and the server use the same copy.
    public static StartingGearPrototype? Issued(IPrototypeManager prototypes, IComponentFactory factory,
        JobPrototype job, PlatoonPrototype? platoon, string preset)
    {
        var basis = Basis(prototypes, job, platoon, preset);
        if (basis == null || preset.Length > 0 || platoon is not { StartingGearOverrides.Count: > 0 })
            return basis;

        EntProtoId Resolve(EntProtoId id) =>
            platoon.StartingGearOverrides.TryGetValue(id, out var replacement) &&
                Fits(prototypes, factory, id, replacement) ? replacement : id;
        var gear = CMUOperationKit.Apply(basis, "");
        foreach (var (slot, id) in basis.Equipment)
            gear.Equipment[slot] = Resolve(id);
        gear.Inhand = basis.Inhand.Select(Resolve).ToList();
        foreach (var (slot, items) in basis.Storage)
            gear.Storage[slot] = items.Select(Resolve).ToList();
        return gear;
    }

    public static StartingGearPrototype? Basis(IPrototypeManager prototypes, JobPrototype job,
        PlatoonPrototype? platoon, string preset)
    {
        if (preset.Length > 0)
        {
            var kit = CMUOperationKit.Apply(prototypes.Index<StartingGearPrototype>(preset), "");
            // A costume must never replace the original job's access or leave a marine without a radio.
            kit.Equipment.Remove("id");
            if (job.StartingGear is { } original)
            {
                var standard = prototypes.Index(original);
                if (standard.Equipment.TryGetValue("id", out var card))
                    kit.Equipment["id"] = card;
                if (standard.Equipment.TryGetValue("ears", out var headset))
                    kit.Equipment.TryAdd("ears", headset);
            }
            return kit;
        }
        if (platoon != null && platoon.StartingGearJobOverrides.TryGetValue(job.ID, out var replacement))
            return prototypes.Index(replacement);
        var variant = Variant(prototypes, job, platoon?.ID ?? "");
        return variant.StartingGear is { } gear ? prototypes.Index(gear) : null;
    }
}
