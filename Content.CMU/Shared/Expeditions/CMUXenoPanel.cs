using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Expeditions;

public static class CMUXenoPanelText
{
    // Keep the command and AI identifiers independent of the display language.
    public static string Label(ILocalizationManager loc, string value)
    {
        if (value.Length == 0)
            return value;

        var key = "cmu-xeno-label-" + value.Replace(' ', '-').ToLowerInvariant();
        return loc.TryGetString(key, out var label) ? label : value;
    }
}

[Serializable, NetSerializable]
public enum CMUXenoOrder : byte
{
    Refresh, Select, Deploy, Reinforce, Rally, Assault, Guard, Fortify, Release, Dismiss,
}

[Serializable, NetSerializable]
public sealed class CMUXenoPanelMessage : EuiMessageBase
{
    public CMUXenoOrder Order;
    public int Pack;
    public int Count;
    public string Caste = "";
    public string Layout = "";
    public bool Here = true;
    public int Map;
    public float X;
    public float Y;
}

[Serializable, NetSerializable]
public sealed record CMUXenoPackLabel(int Number, string Label);

[Serializable, NetSerializable]
public sealed class CMUXenoPanelState : EuiStateBase
{
    public int Selected;
    public string Status = "";
    public string Summary = "";
    public string Hive = "";
    public List<string> Castes = new();
    public List<CMUXenoPackLabel> Packs = new();
    public List<CMUSquadMemberView> Members = new();
}
