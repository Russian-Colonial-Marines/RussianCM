using System.Linq;
using Content.Server.CMU14.Lobby;
using Content.Shared._RMC14.Vehicle.Supply;
using Robust.Shared.Prototypes;

namespace Content.Server._RMC14.Vehicle;

public sealed partial class VehicleSupplySystem
{
    private Dictionary<string, List<string>>? _operationParts;

    public Dictionary<string, List<string>> OperationEquipment()
    {
        if (_operationParts != null)
            return _operationParts;
        _operationParts = new();
        foreach (var prototype in _prototypes.EnumeratePrototypes<EntityPrototype>())
        {
            if (prototype.Abstract || !prototype.TryComp(out VehicleSupplyConsoleComponent? console, _compFactory))
                continue;
            foreach (var entry in console.Vehicles)
            {
                var ids = GetHardpointsForVehicle(entry.Vehicle.Id, console.Vehicles)
                    .Concat(entry.FactoryModules.Select(i => i.Id))
                    .Concat(entry.Bundle.Select(i => i.Id))
                    .Concat(entry.LoadoutCategories.SelectMany(c => c.Options).Select(o => o.Item.Id));
                _operationParts.TryGetValue(entry.Vehicle.Id, out var current);
                _operationParts[entry.Vehicle.Id] = ids.Concat(current ?? new()).Distinct()
                    .Where(id => _prototypes.HasIndex<EntityPrototype>(id)).Order().ToList();
            }
        }
        return _operationParts;
    }

    private HashSet<string>? OperationBlockList(string? side)
    {
        var access = EntityManager.System<CMUEventAccessSystem>();
        return !access.PveLobby ? null : side switch
        {
            "govfor" => access.GovFleet.Blocked,
            "opfor" => access.OpFleet.Blocked,
            _ => null,
        };
    }

    private bool OperationBlocked(string? side, string id) => OperationBlockList(side)?.Contains(id) == true;

    private List<VehicleSupplyEntry> FilterOperationCatalog(string? side, IEnumerable<VehicleSupplyEntry> entries)
    {
        if (OperationBlockList(side) is not { Count: > 0 } blocked)
            return entries.ToList();

        // The console, lift and loadout validator all use this catalog. Never edit a shared prototype.
        var result = new List<VehicleSupplyEntry>();
        foreach (var entry in entries)
        {
            if (blocked.Contains(entry.Vehicle.Id))
                continue;
            result.Add(new VehicleSupplyEntry
            {
                Name = entry.Name, Vehicle = entry.Vehicle, Unlock = entry.Unlock, Group = entry.Group,
                Hardpoints = entry.Hardpoints,
                FactoryModules = entry.FactoryModules.Where(p => !blocked.Contains(p.Id)).ToList(),
                Bundle = entry.Bundle.Where(p => !blocked.Contains(p.Id)).ToList(),
                LoadoutCategories = entry.LoadoutCategories.Select(cat => new VehicleSupplyLoadoutCategory
                {
                    Id = cat.Id, Name = cat.Name,
                    Options = cat.Options.Where(o => !blocked.Contains(o.Item.Id)).ToList(),
                }).Where(cat => cat.Options.Count > 0).ToList(),
            });
        }
        return result;
    }
}
