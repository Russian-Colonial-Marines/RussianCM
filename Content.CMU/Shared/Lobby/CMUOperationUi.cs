using System.Linq;
using Content.Shared.Eui;
using Content.Shared.Preferences;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Lobby;

[Serializable, NetSerializable]
public enum CMUDeployment : byte
{
    Default, Planet, GovforShip, OpforShip,
}

[ByRefEvent]
public record struct CMUJobPlaytimeQuery(string Job, bool Waived = false);

public static class CMUOperationDefaults
{
    // Zero retains the default job timers. Positive minutes add a minimum overall playtime.
    public const int NoPlaytime = -1;

    public static CMUOperationRole[] MarineSquad() =>
    [
        Marine("AU14JobGOVFORSquadSergeant", 1, "RMCRankSergeant"),
        Marine("AU14JobGOVFORPlatoonCorpsman", 1),
        Marine("AU14JobGOVFORSquadAutomaticRifleman", 1),
        Marine("AU14JobGOVFORSquadRifleman", 5),
    ];

    private static CMUOperationRole Marine(string job, int slots, string rank = "") =>
        new(job, slots, "", 0, 0, rank, "", CMUDeployment.Default, 0, 0);
}

/// <summary>One canonical station job. An empty roster is open to all otherwise eligible players.</summary>
[Serializable, NetSerializable]
public sealed record CMUOperationRole(string Job, int Slots, string Roster, int LockMinutes, int PlayMinutes,
    string Rank, string Gear, CMUDeployment Destination, float X, float Y, string Items = "", string Platoon = "", string Languages = "", bool OnlyLanguages = false);

[Serializable, NetSerializable]
public sealed record CMUOperator(NetUserId Id, string Name, bool GameMaster, bool Standing = false);

[Serializable, NetSerializable]
public sealed class CMUOperationState : EuiStateBase
{
    public List<CMUOperator> Players = new();
    public List<CMUOperationRole> Roles = new();
    public List<CMUOperator> OfflineGms = new();
    public bool CanAppoint;
    public bool CanDraft;
    public Dictionary<string, string> Ships = new();
    public string EffectiveGovShip = "", EffectiveOpShip = "";
    public string GovforShip => Choice(Govfor, EffectiveGovShip);
    public string OpforShip => Choice(Opfor, EffectiveOpShip);

    private static string Choice(string unit, string ship) => unit.Length == 0 ? "" : ship.Length == 0 ? "-" : ship;

    public List<CMUDraftPoint> Points = new();
    public CMUOperationFleet GovFleet = new(), OpFleet = new();
    public Dictionary<string, List<string>> VehicleParts = new();
    public List<CMUGhostOffer> GhostOffers = new();
    public string OperationName = "";
    public CMUPveOptions Options = new();
    public Dictionary<string, int> OpenSlots = new();
    public int[] SquadMembers = new int[6];
    public bool LateJoinExpired;
    public List<CMUMapDraftInfo> Drafts = new();
    public bool Lobby;
    public bool Pve;
    public string Govfor = "", Opfor = "", Planet = "";
    public CMUEventSetupState? Events;
    public bool OpenEvents;
    public bool Paused;
    public bool Exclusive;
    public int Revision;
    public string Briefing = "";
    public string Feedback = "";
}

[Serializable, NetSerializable]
public enum CMUOperationAction : byte
{
    Refresh, Appoint, Revoke, Publish, Pause, Countdown, SetForces, NewMapDraft, EditMapDraft, UseMapDraft, ClearMapDraft, SetAvailability, ReserveGhost, SetFleet,
}

[Serializable, NetSerializable]
public sealed class CMUOperationMessage(CMUOperationAction action) : EuiMessageBase
{
    public CMUOperationAction Action = action;
    public NetUserId? Player;
    public string DraftMap = "", DraftName = "";
    public CMUPveOptions Options = new();
    public List<CMUOperationRole> Roles = new();
    public bool Exclusive;
    public int Revision;
    public string Briefing = "";
    public int Seconds;
    public string OperationName = "";
    public CMUOperationFleet Fleet = new();
    public bool GovSide;
    public bool Standing;
    public uint GhostRole;
    public string Planet = "", Govfor = "", Opfor = "", GovforShip = "", OpforShip = "";
}

// The public lobby never receives account lists or privileged editor state.
[Serializable, NetSerializable]
public sealed record CMUOperationListing(string Job, int Slots, bool Locked, bool Reserved, int PlayMinutes,
    bool PersonalGear, string Rank, CMUDeployment Destination, JobPriority Priority, List<string> GearIcons, string Platoon = "",
    bool StartAvailable = true, bool LateAvailable = true);

[Serializable, NetSerializable]
public sealed class CMUOperationBoard(string briefing, List<CMUOperationListing> roles, bool exclusive,
    string? selected, bool pve) : EntityEventArgs
{
    public bool Pve { get; } = pve;
    public CMUPveOptions Options = new();
    public string Briefing { get; } = briefing;
    public List<CMUOperationListing> Roles { get; } = roles;
    public bool Exclusive { get; } = exclusive;
    public string? Selected { get; } = selected;
}

[Serializable, NetSerializable]
public sealed class CMUChooseOperationRole(string? job, JobPriority priority = JobPriority.High) : EntityEventArgs
{
    public JobPriority Priority { get; } = priority;
    public string? Job { get; } = job;
}

[Serializable, NetSerializable]
public sealed record CMUMapDraftInfo(string Map, string Name, int Editors, bool Saved, bool Selected);

[Serializable, NetSerializable]
public sealed class CMUMapDraftCommand(bool leave) : EntityEventArgs
{
    public bool Leave { get; } = leave;
}

[Serializable, NetSerializable]
public sealed class CMUPveOptions
{
    public const int MaxExtraSlots = 500;
    // Absolute additions to each published job, activated only after the starting roll.
    public Dictionary<string, int> ExtraSlots = new();
    public bool LateJoin = true;
    public List<string> Closed = new();
    public int CloseAfterMinutes;
    public CMUPveSquad[] GovSquads = [new(), new(), new()];
    public CMUPveSquad[] OpSquads = [new(), new(), new()];
    public int Revision;

    public CMUPveSquad[] Squads(bool gov) => gov ? GovSquads : OpSquads;
}

[Serializable, NetSerializable]
public enum CMUSquadIntake : byte
{
    Both, RoundStart, LateJoin, Off,
}

[Serializable, NetSerializable]
public sealed record CMUPveSquad(string Name = "", int Limit = 0, CMUSquadIntake Intake = CMUSquadIntake.Both)
{
    public const int MaxLength = 24;
    public const int MaxSize = 500;

    public bool Accepts(bool late, int members) =>
        (Intake == CMUSquadIntake.Both || Intake == (late ? CMUSquadIntake.LateJoin : CMUSquadIntake.RoundStart)) &&
        (Limit == 0 || members < Limit);

    public bool Valid() => Limit is >= 0 and <= MaxSize && Enum.IsDefined(Intake) &&
        Name is { Length: <= MaxLength } && Name == Name.Trim() &&
        Name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '\'' or '.');
}

[Serializable, NetSerializable]
public sealed record CMUGhostOffer(uint Id, string Label, NetUserId? Reserved);

[Serializable, NetSerializable]
public sealed record CMUDraftPoint(string Name, CMUDeployment Destination, float X, float Y);

[Serializable, NetSerializable]
public sealed class CMUMarkDraftPoint(string name, bool remove) : EntityEventArgs
{
    public string Name { get; } = name;
    public bool Remove { get; } = remove;
}

[Serializable, NetSerializable]
public sealed class CMUOperationFleet
{
    public int Revision;
    public bool CustomAircraft;
    public List<string> Aircraft = new();
    public HashSet<string> Blocked = new();
}
