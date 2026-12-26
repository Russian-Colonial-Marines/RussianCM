using System.Linq;
using Content.Shared._RMC14.Language.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Lobby;

public static class CMUOperationLanguages
{
    public static bool Valid(string? value, bool replace, IPrototypeManager prototypes)
    {
        if (value is not { Length: <= 768 })
            return false;
        if (value.Length == 0)
            return !replace;
        var ids = value.Split(',');
        return ids.Length <= 16 && ids.Distinct().Count() == ids.Length &&
            ids.All(id => prototypes.TryIndex<LanguagePrototype>(id, out var language) && !language.IsInvisibleLanguage);
    }
}
