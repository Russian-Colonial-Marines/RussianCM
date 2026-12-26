using Content.Server.CMU14.Lobby;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.CMU14.util;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.Server.Station.Systems;

// CMU14: platoons swap starting equipment for their own versions (see PlatoonPrototype.StartingGearOverrides).
public sealed partial class StationSpawningSystem
{
    /// <summary>The platoon swaps in effect while the current character is being equipped, if any.</summary>
    private Dictionary<EntProtoId, EntProtoId>? _cmuGearOverrides;

    /// <summary>
    ///     Applies the side's platoon equipment swaps to everything equipped until the returned scope is disposed:
    ///     the job's starting gear and the player's loadout alike.
    /// </summary>
    private CMUGearOverrideScope CMUPushGearOverrides(RoundJobSide side, PlatoonPrototype? unit = null)
    {
        var platoon = unit ?? (side switch
        {
            RoundJobSide.Govfor => _platoonSpawnRuleSystem.SelectedGovforPlatoon,
            RoundJobSide.Opfor => _platoonSpawnRuleSystem.SelectedOpforPlatoon,
            _ => null,
        });

        var previous = _cmuGearOverrides;
        _cmuGearOverrides = platoon is { StartingGearOverrides.Count: > 0 } ? platoon.StartingGearOverrides : null;
        return new CMUGearOverrideScope(this, previous);
    }

    /// <summary>The starting gear a job spawns with under its side's platoon: the platoon's own set, if it has one.</summary>
    private ProtoId<StartingGearPrototype> CMUPlatoonStartingGear(RoundJobSide side, string jobId, ProtoId<StartingGearPrototype> gear)
    {
        var platoon = side switch
        {
            RoundJobSide.Govfor => _platoonSpawnRuleSystem.SelectedGovforPlatoon,
            RoundJobSide.Opfor => _platoonSpawnRuleSystem.SelectedOpforPlatoon,
            _ => null,
        };

        return platoon != null && platoon.StartingGearJobOverrides.TryGetValue(jobId, out var platoonGear)
            ? platoonGear
            : gear;
    }

    private void CMUAssignOperationUnit(EntityUid mob, PlatoonPrototype? unit)
    {
        if (unit != null)
            EnsureComp<CMUOperationUnitComponent>(mob).Platoon = unit;
    }

    protected override EntProtoId CMUOverrideGear(EntProtoId proto)
    {
        if (_cmuGearOverrides == null ||
            !_cmuGearOverrides.TryGetValue(proto, out var replacement))
        {
            return proto;
        }

        if (!CMUOperationUnits.Fits(_prototypeManager, EntityManager.ComponentFactory, proto, replacement))
        {
            Log.Warning($"Platoon gear override {proto} -> {replacement} skipped: insufficient storage.");
            return proto;
        }
        return replacement;
    }

    private readonly struct CMUGearOverrideScope(StationSpawningSystem system, Dictionary<EntProtoId, EntProtoId>? previous)
        : IDisposable
    {
        public void Dispose()
        {
            system._cmuGearOverrides = previous;
        }
    }
}
