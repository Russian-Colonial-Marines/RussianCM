using Robust.Shared.Configuration;

namespace Content.Shared.CMU14.CCVar;

[CVarDefs]
public sealed class CMUWelcomeCVars
{
    public static readonly CVarDef<bool> Autoplay =
        CVarDef.Create("cmu.welcome_autoplay", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    public static readonly CVarDef<bool> Sound =
        CVarDef.Create("cmu.welcome_sound", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}
