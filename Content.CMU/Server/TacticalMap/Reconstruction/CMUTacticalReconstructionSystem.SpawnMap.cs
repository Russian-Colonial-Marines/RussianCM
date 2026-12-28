using System.Linq;
using System.Numerics;
using Content.Server.CMU14.Lobby;
using Content.Server.GameTicking;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.TacticalMap.Reconstruction;
using Content.Shared.GameTicking;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.TacticalMap.Reconstruction;

public sealed partial class CMUTacticalReconstructionSystem
{
    // Only the selected base maps can be surveyed. Keep their terrain for the next role,
    // and discard each uninitialized map as soon as extraction finishes.
    private sealed record SpawnMap(ResPath Path, Atlas Terrain, Matrix3x2 ToWorld)
    {
        public MapId? TemporaryMap;
    }

    private sealed record SpawnView(int Id, CMUDeployment Destination, SpawnMap Map, Survey Survey);

    private readonly Dictionary<CMUDeployment, SpawnMap> _spawnMaps = new();
    private readonly Dictionary<CMUOperationEui, SpawnView> _spawnViews = new();

    private void InitializeSpawnMaps()
    {
        SubscribeLocalEvent<LoadingMapsEvent>(_ => ClearSpawnMaps());
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ClearSpawnMaps());
    }

    private void ClearSpawnMaps()
    {
        foreach (var map in _spawnMaps.Values)
            ReleaseCopy(map);
        _spawnMaps.Clear();
        _spawnViews.Clear();
    }

    private void ReleaseCopy(SpawnMap map)
    {
        if (map.TemporaryMap is { } id && _maps.MapExists(id))
            _maps.DeleteMap(id);
        map.TemporaryMap = null;
    }

    internal void CloseSpawnMap(CMUOperationEui ui) => _spawnViews.Remove(ui);

    internal CMUSpawnMapReply RequestSpawnMap(CMUOperationEui ui, CMUSpawnMapRequest request)
    {
        var reply = new CMUSpawnMapReply(request.Id);
        var drafts = EntityManager.System<CMUMapDraftSystem>();
        var destination = request.Destination;
        if (drafts.SpawnMap(destination) is not { } source)
            return reply;

        if (request.Tile is { } tile)
        {
            if (!_spawnViews.TryGetValue(ui, out var view) || view.Id != request.Id ||
                view.Destination != destination || view.Map.Path != source.MapPath)
                return reply;
            var terrain = view.Map.Terrain;
            var local = tile - terrain.Origin;
            if (local.X < 0 || local.X >= terrain.Width || local.Y < 0 || local.Y >= terrain.Height ||
                !CMUReconGeometry.CanOrder(terrain.Cells[CMUReconGeometry.Index(local.X, local.Y, 0, terrain.Width, terrain.Height)]))
                return reply;
            var position = (Vector2) tile + new Vector2(0.5f);
            if (destination == CMUDeployment.Planet)
                position = Vector2.Transform(position, view.Map.ToWorld);
            reply.Point = new CMUDraftPoint(source.MapName, destination, position.X, position.Y);
            return reply;
        }

        CloseSpawnMap(ui);
        if (!_spawnMaps.TryGetValue(destination, out var map) || map.Path != source.MapPath)
        {
            if (map != null)
                ReleaseCopy(map);
            if (!drafts.TryLoadCopy(source.MapPath, source.IsGrid, out var id, out var center))
                return reply;

            var grid = center.EntityId;
            if (!TryCreateAtlas(grid, grid, 0, [grid], null, out var atlas))
            {
                _maps.DeleteMap(id);
                return reply;
            }
            map = new SpawnMap(source.MapPath, atlas, _transform.GetWorldMatrix(grid)) { TemporaryMap = id };
            _spawnMaps[destination] = map;
        }

        // Lobby viewers have no actor. Only send static terrain, without contacts, orders or cameras.
        var a = map.Terrain;
        var survey = CreateSurvey(a, "");
        survey.ChunkOrder = Enumerable.Range(0, a.Revisions.Length).ToArray();
        foreach (var i in survey.ChunkOrder)
        {
            if ((a.EmptyChunks[i / 8] & (1 << (i % 8))) == 0)
                continue;
            survey.Sent[i] = 1;
            survey.Loaded++;
        }
        _spawnViews[ui] = new SpawnView(request.Id, destination, map, survey);
        reply.Scene = new CMUReconSnapshotMessage(survey.Generation, a.Origin, 0, 1, [], [], false, a.Width, a.Height)
        {
            Labels = a.Labels, EmptyChunks = a.EmptyChunks, LoadedChunks = survey.Loaded, TotalChunks = a.Revisions.Length,
        };
        return reply;
    }

    private void UpdateSpawnMaps()
    {
        if (_spawnMaps.Count == 0)
            return;
        var drafts = EntityManager.System<CMUMapDraftSystem>();
        foreach (var (destination, map) in _spawnMaps.ToArray())
        {
            if (drafts.SpawnMap(destination)?.MapPath != map.Path)
            {
                ReleaseCopy(map);
                _spawnMaps.Remove(destination);
            }
            else if (map.TemporaryMap != null && map.Terrain.Loaded == map.Terrain.Revisions.Length)
                ReleaseCopy(map);
        }

        foreach (var (ui, view) in _spawnViews.ToArray())
        {
            if (ui.IsShutDown || !ui.Player.Channel.IsConnected)
            {
                CloseSpawnMap(ui);
                continue;
            }
            if (_spawnMaps.GetValueOrDefault(view.Destination) != view.Map)
            {
                CloseSpawnMap(ui);
                ui.SendMessage(new CMUSpawnMapReply(view.Id));
                continue;
            }
            if (view.Survey.Loaded < view.Survey.Sent.Length &&
                GeometryPatch(view.Survey, 128, 44 * 1024) is { } patch)
                ui.SendMessage(new CMUSpawnMapReply(view.Id) { Patch = patch });
        }
    }
}
