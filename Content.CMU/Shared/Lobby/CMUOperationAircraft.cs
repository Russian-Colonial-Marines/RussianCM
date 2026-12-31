using System.Linq;
using Robust.Shared.Utility;

namespace Content.Shared.CMU14.Lobby;

public static class CMUOperationAircraft
{
    // Raijin's cave and facility roofs do not support Lexington operations.
    public static bool Allowed(string? map, ResPath path) =>
        map != "AUTrijentMap" || path.Filename is not ("dynamic_gunship.yml" or "lexingtonsmall.yml");

    // A fleet saved before changing planets can lose its only transport.
    // Preserve an explicit empty or fighter-only selection.
    public static List<ResPath> Dropships(string? map, IEnumerable<ResPath> compatible, CMUOperationFleet? fleet)
    {
        var available = compatible.Where(path => Allowed(map, path)).ToList();
        if (fleet is not { CustomAircraft: true })
            return available;

        var selected = available.Where(path => fleet.Aircraft.Contains(path.ToString())).Distinct().ToList();
        if (selected.Count == 0 && available.Count > 0 &&
            compatible.Any(path => fleet.Aircraft.Contains(path.ToString())))
            selected.Add(available[0]);
        return selected;
    }
}
