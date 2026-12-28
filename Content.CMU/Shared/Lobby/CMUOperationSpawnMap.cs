using Content.Shared.CMU14.TacticalMap.Reconstruction;
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Lobby;

[Serializable, NetSerializable]
public sealed class CMUSpawnMapRequest(int id, CMUDeployment destination, Vector2i? tile = null) : EuiMessageBase
{
    public int Id = id;
    public CMUDeployment Destination = destination;
    public Vector2i? Tile = tile;
}

[Serializable, NetSerializable]
public sealed class CMUSpawnMapReply(int id) : EuiMessageBase
{
    public int Id = id;
    public CMUReconSnapshotMessage? Scene;
    public CMUReconPatchMessage? Patch;
    public CMUDraftPoint? Point;
}
