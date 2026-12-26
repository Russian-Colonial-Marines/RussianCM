using System.Linq;
using System.Text.Json;
using Robust.Shared.ContentPack;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Lobby;

public sealed partial class CMUMapDraftSystem
{
    [Dependency] private SharedTransformSystem _transforms = default!;
    private sealed record Mark(string Name, float WorldX, float WorldY, float LocalX, float LocalY);
    private static ResPath MarkFile(ResPath file) => new(file.ToString() + ".points");

    private List<Mark> ReadMarks(ResPath file)
    {
        try
        {
            if (_resources.UserData.TryReadAllText(MarkFile(file), out var text))
                return JsonSerializer.Deserialize<List<Mark>>(text) ?? new();
        }
        catch (Exception e)
        {
            Log.Warning($"Could not read PvE spawn points for {file}: {e.Message}");
        }
        return new();
    }

    public bool MarkPoint(ICommonSession player, string name, bool remove)
    {
        if (!CanEdit(player) || !ValidKey("point", name))
            return false;
        foreach (var room in _rooms.Values)
        {
            if (!room.Editors.TryGetValue(player, out var ghost) || player.AttachedEntity != ghost)
                continue;
            if (remove)
                return room.Marks.Remove(name);
            var xform = Transform(ghost);
            if (xform.MapID != room.Map || xform.GridUid is not { } grid ||
                room.Marks.Count >= 64 && !room.Marks.ContainsKey(name) ||
                !EntityManager.System<CMUOperationDeploymentSystem>().Valid(xform.Coordinates))
                return false;
            var world = _transforms.GetWorldPosition(ghost);
            var local = _transforms.ToCoordinates(grid, _transforms.GetMapCoordinates(ghost)).Position;
            room.Marks[name] = new Mark(name, world.X, world.Y, local.X, local.Y);
            return true;
        }
        return false;
    }

    public List<CMUDraftPoint> SelectedPoints()
    {
        var points = new List<CMUDraftPoint>();
        void Add(string? id, CMUDeployment destination)
        {
            if (id == null || !_selected.TryGetValue(id, out var key) || !_files.TryGetValue(key, out var file))
                return;
            var ship = destination != CMUDeployment.Planet;
            foreach (var mark in ReadMarks(file).OrderBy(m => m.Name))
                points.Add(new(mark.Name, destination, ship ? mark.LocalX : mark.WorldX, ship ? mark.LocalY : mark.WorldY));
        }
        Add(_round.GetSelectedPlanet()?.MapId, CMUDeployment.Planet);
        Add(_round.ResolveGovforShip(_ticker.Preset), CMUDeployment.GovforShip);
        Add(_round.ResolveOpforShip(_ticker.Preset), CMUDeployment.OpforShip);
        return points;
    }
}
