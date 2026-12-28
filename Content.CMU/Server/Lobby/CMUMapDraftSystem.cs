using System.Linq;
using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Database;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.ContentPack;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Lobby;

/// <summary>Each open draft owns one uninitialized map. Editors share that map, never the round's map.</summary>
public sealed partial class CMUMapDraftSystem : EntitySystem
{
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private IAdminManager _admins = default!;
    [Dependency] private IAdminLogManager _logs = default!;
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private MapLoaderSystem _loader = default!;
    [Dependency] private MapSystem _maps = default!;
    [Dependency] private MetaDataSystem _metadata = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private CMUEventAccessSystem _access = default!;
    [Dependency] private AuRoundSystem _round = default!;

    private const AdminFlags Tools = AdminFlags.Admin | AdminFlags.Round | AdminFlags.Spawn | AdminFlags.Mapping | AdminFlags.AdminGhost;
    private static readonly ResPath Folder = new("/CMUPveDrafts");
    private sealed record Key(string Map, string Name);
    private sealed record Room(MapId Map, EntityCoordinates Center)
    {
        public TimeSpan NextSave;
        public readonly Dictionary<string, Mark> Marks = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<ICommonSession, EntityUid> Editors = new();
    }

    private readonly Dictionary<Key, Room> _rooms = new();
    private readonly Dictionary<Key, ResPath> _files = new();
    private readonly Dictionary<string, Key> _selected = new();
    private bool _indexed;
    public event Action? Changed;
    public bool HasEditors => _rooms.Count != 0;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<CMUMapDraftCommand>(OnCommand);
        SubscribeNetworkEvent<CMUMarkDraftPoint>((request, args) =>
        {
            var player = args.SenderSession;
            var ok = MarkPoint(player, request.Name, request.Remove);
            _chat.DispatchServerMessage(player, Loc.GetString(!ok ? "cmu-pve-mark-error" :
                request.Remove ? "cmu-pve-mark-removed" : "cmu-pve-mark-ok"));
        });
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            _rooms.Clear();
            _selected.Clear();
        });
    }

    public bool CanEdit(ICommonSession player) => _access.PveLobby && _ticker.RunLevel == GameRunLevel.PreRoundLobby &&
        _ticker.CurrentPreset == null && _admins.HasAdminFlag(player, Tools);

    private static bool ValidKey(string? map, string? name) =>
        map is { Length: > 0 and <= 128 } && map.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') &&
        name is { Length: > 0 and <= 36 } && name == name.Trim() &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '_' or '-');

    // Publish each save under a fresh filename. A failed write or interrupted rename keeps the previous save readable.
    private void IndexFiles()
    {
        if (_indexed)
            return;
        var data = _resources.UserData;
        data.CreateDir(Folder);
        foreach (var file in data.DirectoryEntries(Folder).Order(StringComparer.Ordinal))
        {
            if (!file.EndsWith(".yml", StringComparison.Ordinal))
                continue;
            var parts = file[..^4].Split('~');
            if (parts.Length == 3 && ValidKey(parts[0], parts[1]) && long.TryParse(parts[2], out _))
                _files[new Key(parts[0], parts[1])] = Folder / file;
        }
        _indexed = true;
    }

    public List<CMUMapDraftInfo> ListDrafts()
    {
        IndexFiles();
        return _files.Keys.Union(_rooms.Keys).OrderBy(key => key.Map).ThenBy(key => key.Name)
            .Select(key => new CMUMapDraftInfo(key.Map, key.Name, _rooms.GetValueOrDefault(key)?.Editors.Count ?? 0,
                _files.ContainsKey(key), _selected.GetValueOrDefault(key.Map) == key)).ToList();
    }

    public GameMapPrototype ResolveMap(GameMapPrototype original)
    {
        if (!_access.PveLobby || _ticker.RunLevel != GameRunLevel.PreRoundLobby ||
            !_selected.TryGetValue(original.ID, out var key) || !_files.TryGetValue(key, out var file))
            return original;
        var copy = original.Persistence(file);
        copy.IsGrid = false; // A grid-based source is saved as a full map, including any added grids.
        return copy;
    }

    public bool Request(ICommonSession player, CMUOperationMessage request, out string message)
    {
        message = Loc.GetString("cmu-map-invalid");
        if (!CanEdit(player) || !ValidKey(request.DraftMap, request.DraftName) ||
            !ProtoMan.TryIndex<GameMapPrototype>(request.DraftMap, out var proto))
            return false;
        IndexFiles();
        var key = new Key(proto.ID, request.DraftName);
        switch (request.Action)
        {
            case CMUOperationAction.UseMapDraft:
                if (!_files.ContainsKey(key) || _rooms.ContainsKey(key))
                    return false;
                if (_round.GetSelectedPlanet()?.MapId != key.Map && _round.ResolveGovforShip(_ticker.Preset) != key.Map &&
                    _round.ResolveOpforShip(_ticker.Preset) != key.Map)
                {
                    message = Loc.GetString("cmu-map-mismatch", ("map", proto.MapName));
                    return false;
                }
                _selected[key.Map] = key;
                break;
            case CMUOperationAction.ClearMapDraft:
                if (_selected.GetValueOrDefault(key.Map) != key)
                    return false;
                _selected.Remove(key.Map);
                break;
            case CMUOperationAction.NewMapDraft:
            case CMUOperationAction.EditMapDraft:
                if (player.AttachedEntity != null || _ticker.UserHasJoinedGame(player))
                    return false;
                var create = request.Action == CMUOperationAction.NewMapDraft;
                var exists = _files.ContainsKey(key) || _rooms.ContainsKey(key);
                if (create == exists)
                {
                    message = Loc.GetString(create ? "cmu-map-exists" : "cmu-map-invalid");
                    return false;
                }
                if (!_rooms.TryGetValue(key, out var room))
                {
                    if (!TryOpen(proto, key, out room))
                    {
                        message = Loc.GetString("cmu-map-load-error");
                        return false;
                    }
                    _rooms.Add(key, room);
                }
                var ghost = SpawnAtPosition("CMUMapDraftGhost", room.Center);
                EntityManager.RunMapInit(ghost, MetaData(ghost));
                _metadata.SetEntityName(ghost, player.Name);
                if (!_players.SetAttachedEntity(player, ghost))
                {
                    Del(ghost);
                    CloseIfEmpty(key, room);
                    return false;
                }
                room.Editors.Add(player, ghost);
                _ticker.PauseStart();
                _ticker.PlayerJoinGame(player, silent: true);
                _chat.DispatchServerMessage(player, Loc.GetString("cmu-map-entered", ("name", key.Name), ("map", proto.MapName)));
                break;
            default:
                return false;
        }

        _logs.Add(LogType.AdminCommands, LogImpact.High, $"{player.Name} used {request.Action} on {key.Map} / {key.Name}");
        message = Loc.GetString("cmu-operation-saved");
        Changed?.Invoke();
        return true;
    }

    private bool TryOpen(GameMapPrototype proto, Key key, out Room room)
    {
        room = default!;
        var saved = _files.TryGetValue(key, out var file);
        if (!TryLoadCopy(saved ? file : proto.MapPath, proto.IsGrid && !saved, out var id, out var center))
            return false;
        room = new Room(id, center);
        if (saved)
            foreach (var mark in ReadMarks(file))
                room.Marks[mark.Name] = mark;
        return true;
    }

    internal GameMapPrototype? SpawnMap(CMUDeployment destination)
    {
        if (!_access.PveLobby || _ticker.RunLevel != GameRunLevel.PreRoundLobby || _ticker.CurrentPreset != null)
            return null;
        var id = destination switch
        {
            CMUDeployment.Planet => _round.GetSelectedPlanet()?.MapId,
            CMUDeployment.GovforShip => _round.ResolveGovforShip(_ticker.Preset),
            CMUDeployment.OpforShip => _round.ResolveOpforShip(_ticker.Preset),
            _ => null,
        };
        return id != null && ProtoMan.TryIndex<GameMapPrototype>(id, out var proto) ? ResolveMap(proto) : null;
    }

    internal bool TryLoadCopy(ResPath path, bool isGrid, out MapId id, out EntityCoordinates center)
    {
        id = default;
        center = default;
        var options = new DeserializationOptions { StoreYamlUids = true };
        if (isGrid)
        {
            _maps.CreateMap(out id, runMapInit: false);
            if (!_loader.TryLoadGrid(id, path, out var grid, options))
            {
                _maps.DeleteMap(id);
                return false;
            }
            center = new EntityCoordinates(grid.Value.Owner, grid.Value.Comp.LocalAABB.Center);
        }
        else
        {
            if (!_loader.TryLoadMap(path, out var map, out var grids, options))
                return false;
            id = map.Value.Comp.MapId;
            var main = grids.OrderByDescending(g => g.Comp.ChunkCount).FirstOrDefault();
            center = grids.Count == 0 ? new EntityCoordinates(map.Value.Owner, 0, 0)
                : new EntityCoordinates(main.Owner, main.Comp.LocalAABB.Center);
        }
        if (_maps.IsInitialized(id))
        {
            _maps.DeleteMap(id);
            return false;
        }
        return true;
    }

    private bool Save(Key key, Room room)
    {
        if (!_maps.MapExists(room.Map) || _maps.IsInitialized(room.Map))
            return false;
        var data = _resources.UserData;
        var file = Folder / $"{key.Map}~{key.Name}~{DateTime.UtcNow.Ticks:D19}.yml";
        var pending = Folder / $"{key.Map}~{key.Name}.tmp";
        try
        {
            var options = SerializationOptions.Default with { MissingEntityBehaviour = MissingEntityBehaviour.Error };
            if (!_loader.TrySaveMap(room.Map, pending, options))
                return false;
            if (room.Marks.Count > 0)
                data.WriteAllText(MarkFile(file), System.Text.Json.JsonSerializer.Serialize(room.Marks.Values));
            data.Rename(pending, file);
            var hadPrevious = _files.TryGetValue(key, out var previous);
            _files[key] = file;
            if (hadPrevious && data.Exists(previous))
            {
                data.Delete(previous);
                if (data.Exists(MarkFile(previous)))
                    data.Delete(MarkFile(previous));
            }
            return true;
        }
        catch (Exception e)
        {
            Log.Error($"Failed to save PvE map draft {key}: {e}");
            return false;
        }
    }

    private void OnCommand(CMUMapDraftCommand request, EntitySessionEventArgs args) =>
        Finish(args.SenderSession, request.Leave);

    public bool Finish(ICommonSession player, bool leave)
    {
        if (!CanEdit(player))
            return false;
        foreach (var (key, room) in _rooms)
        {
            if (!room.Editors.TryGetValue(player, out var ghost) || player.AttachedEntity != ghost)
                continue;
            if (!leave && room.NextSave > _time.RealTime)
                return false;
            room.NextSave = _time.RealTime + TimeSpan.FromSeconds(3);
            if (!Save(key, room))
            {
                _chat.DispatchServerMessage(player, Loc.GetString("cmu-map-save-error"));
                return false;
            }
            _logs.Add(LogType.AdminCommands, LogImpact.High, $"{player.Name} saved PvE draft {key.Map} / {key.Name}");
            foreach (var editor in room.Editors.Keys)
                _chat.DispatchServerMessage(editor, Loc.GetString("cmu-map-saved", ("name", key.Name), ("editor", player.Name)));
            if (leave)
                Leave(key, room, player);
            Changed?.Invoke();
            return true;
        }
        return false;
    }

    private void Leave(Key key, Room room, ICommonSession player)
    {
        var ghost = room.Editors[player];
        room.Editors.Remove(player);
        if (player.AttachedEntity == ghost)
        {
            _players.SetAttachedEntity(player, null);
            if (player.Status == SessionStatus.InGame)
                _ticker.Respawn(player);
        }
        if (Exists(ghost))
            Del(ghost);
        CloseIfEmpty(key, room);
    }

    private void CloseIfEmpty(Key key, Room room)
    {
        if (room.Editors.Count != 0)
            return;
        _rooms.Remove(key);
        if (_maps.MapExists(room.Map))
            _maps.DeleteMap(room.Map);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!HasEditors)
            return;
        foreach (var (key, room) in _rooms.ToArray())
        foreach (var (player, ghost) in room.Editors.ToArray())
        {
            if (player.Status == SessionStatus.InGame && player.AttachedEntity == ghost && CanEdit(player))
                continue;
            if (room.Editors.Count == 1 && !Save(key, room))
                Log.Warning($"Could not autosave disconnected editor's PvE draft {key}.");
            Leave(key, room, player);
            Changed?.Invoke();
        }
    }
}
