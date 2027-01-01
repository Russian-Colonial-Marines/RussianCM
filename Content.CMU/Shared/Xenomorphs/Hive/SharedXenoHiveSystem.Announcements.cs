using Content.Shared._RMC14.Onboarding;
using Content.Shared._RMC14.Xenonids.Evolution;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Xenonids.Hive;

public abstract partial class SharedXenoHiveSystem
{
    private IEnumerable<EntityPrototype> CMUEnumerateHiveCastes(Entity<HiveComponent> hive)
    {
        // Training choices are set by the lesson, independently of round time.
        if (HasComp<CMUTrainingHiveComponent>(hive.Owner))
            yield break;

        // NPCs and training variants inherit UnlockAt. Only follow actual evolution choices.
        var larva = hive.Comp.BurrowedLarvaId;
        var seen = new HashSet<EntProtoId>();
        var pending = new List<EntProtoId> { larva };
        for (var i = 0; i < pending.Count; i++)
        {
            var id = pending[i];
            if (!seen.Add(id) || !_prototypes.TryIndex(id, out var prototype))
                continue;

            if (id != larva)
                yield return prototype;

            if (!prototype.TryComp(out XenoEvolutionComponent? evolution, _compFactory))
                continue;

            pending.AddRange(evolution.EvolvesTo);
            pending.AddRange(evolution.EarlyEvolvesTo);
            pending.AddRange(evolution.EvolvesToWithoutPoints);
        }
    }
}
