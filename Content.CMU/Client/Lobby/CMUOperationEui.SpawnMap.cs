using Content.Client.CMU14.TacticalMap.Reconstruction;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.TacticalMap.Reconstruction;
using Content.Shared.Eui;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private DefaultWindow? _spawnMap;
    private Action<CMUSpawnMapReply>? _spawnReply;
    private int _spawnRequest;

    private void UpdateSpawnButton()
    {
        var destination = (CMUDeployment) _ui.Destination.SelectedId;
        var available = destination switch
        {
            CMUDeployment.Planet => _state.Planet.Length > 0,
            CMUDeployment.GovforShip => _state.EffectiveGovShip.Length > 0,
            CMUDeployment.OpforShip => _state.EffectiveOpShip.Length > 0,
            _ => false,
        };
        _ui.PickSpawn.Visible = _state.Pve && _state.Lobby && destination != CMUDeployment.Default;
        _ui.PickSpawn.Disabled = !available || !_ui.SetForces.Disabled;
        _ui.PickSpawn.ToolTip = _ui.PickSpawn.Disabled ? Loc.GetString("cmu-op-spawn-unavailable") : null;
        if (_ui.PickSpawn.Disabled || !_ui.PickSpawn.Visible)
            _spawnMap?.Close();
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        if (msg is CMUSpawnMapReply reply && reply.Id == _spawnRequest)
            _spawnReply?.Invoke(reply);
    }

    private void OpenSpawnMap()
    {
        if (_spawnMap != null)
        {
            _spawnMap.MoveToFront();
            return;
        }

        var destination = (CMUDeployment) _ui.Destination.SelectedId;
        var id = ++_spawnRequest;
        var name = destination switch
        {
            CMUDeployment.GovforShip => ShipName(_state.EffectiveGovShip),
            CMUDeployment.OpforShip => ShipName(_state.EffectiveOpShip),
            _ => PlanetName(_state.Planet),
        };
        var window = _spawnMap = new DefaultWindow
        {
            Title = $"{Loc.GetString("cmu-op-pick-spawn")}  ·  {name}",
            MinSize = new(760, 520),
        };
        var view = new CMUReconstructionControl { VerticalExpand = true, HorizontalExpand = true };
        var status = new Label { Text = Loc.GetString("cmu-recon-loading"), HorizontalExpand = true };
        var reset = new CMUActionButton { Text = Loc.GetString("cmu-recon-reset") };
        var use = new CMUActionButton { Text = Loc.GetString("cmu-op-spawn-use"), Primary = true, Disabled = true };
        var help = new Label { Text = Loc.GetString("cmu-op-spawn-help") };
        window.Contents.AddChild(new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(8),
            SeparationOverride = 6,
            Children = { help, view, new BoxContainer { SeparationOverride = 6, Children = { status, reset, use } } },
        });
        window.OnClose += () =>
        {
            _spawnMap = null;
            _spawnReply = null;
            view.Release();
            if (!_closed)
                SendMessage(new CMUSpawnMapRequest(id, CMUDeployment.Default));
        };
        reset.OnPressed += _ =>
        {
            view.ResetCamera();
            view.SetTopDown();
        };
        view.OnTileSelected = tile =>
        {
            if (view.Scene is not { } scene)
                return;
            var local = tile - scene.Origin;
            var valid = local.X >= 0 && local.X < scene.Width && local.Y >= 0 && local.Y < scene.Height &&
                CMUReconGeometry.CanOrder(scene.Cells[CMUReconGeometry.Index(local.X, local.Y, 0, scene.Width, scene.Height)]);
            view.SelectedTile = valid ? tile : null;
            use.Disabled = !valid;
            status.Text = valid ? $"{name}  ·  {tile.X}, {tile.Y}" : Loc.GetString("cmu-op-spawn-invalid");
        };
        use.OnPressed += _ =>
        {
            if (view.SelectedTile is not { } tile)
                return;
            use.Disabled = true;
            SendMessage(new CMUSpawnMapRequest(id, destination, tile));
        };
        _spawnReply = reply =>
        {
            if (reply.Point is { } point)
            {
                SetSpawnPoint(point);
                return;
            }
            if (reply.Scene is { } scene)
            {
                view.SetScene(scene);
                view.SetTopDown();
            }
            else if (reply.Patch is { } patch)
                view.Apply(patch);
            else
            {
                view.ClearScene();
                use.Disabled = true;
                status.Text = Loc.GetString("cmu-op-spawn-unavailable");
                return;
            }
            if (view.SelectedTile == null && view.Scene is { } loaded)
                status.Text = loaded.LoadedChunks == loaded.TotalChunks ? name :
                    Loc.GetString("cmu-recon-progress", ("percent", 100 * loaded.LoadedChunks / loaded.TotalChunks));
        };
        window.OpenCentered();
        SendMessage(new CMUSpawnMapRequest(id, destination));
    }
}
