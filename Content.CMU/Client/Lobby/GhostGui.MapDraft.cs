using Content.Client.Administration.Managers;
using Content.Client.CMU14.Spawning;
using Content.Client.UserInterface.Systems.DecalPlacer;
using Content.Shared.CMU14.Lobby;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.Console;
using Content.Shared.Administration;

namespace Content.Client.UserInterface.Systems.Ghost.Widgets;

public sealed partial class GhostGui
{
    private void SetupDraftControls()
    {
        var network = IoCManager.Resolve<IEntityNetworkManager>();
        var ui = IoCManager.Resolve<IUserInterfaceManager>();
        var admins = IoCManager.Resolve<IClientAdminManager>();
        PveOperation.OnPressed += _ => IoCManager.Resolve<IClientConsoleHost>().ExecuteCommand("cmu-operation");
        MarkDraft.OnPressed += _ =>
        {
            var window = new DefaultWindow { Title = Loc.GetString("cmu-pve-mark"), MinSize = new(410, 185) };
            var name = new LineEdit { PlaceHolder = Loc.GetString("cmu-pve-mark-name") };
            var save = new Button { Text = Loc.GetString("cmu-pve-mark-set"), HorizontalExpand = true };
            var remove = new Button { Text = Loc.GetString("cmu-operation-remove") };
            var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(10), SeparationOverride = 6 };
            column.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-pve-mark-help"), MaxWidth = 360 });
            column.AddChild(name);
            column.AddChild(new BoxContainer { SeparationOverride = 5, Children = { save, remove } });
            void Send(bool delete)
            {
                network.SendSystemNetworkMessage(new CMUMarkDraftPoint(name.Text.Trim(), delete));
                window.Close();
            }
            save.OnPressed += _ => Send(false);
            remove.OnPressed += _ => Send(true);
            name.OnTextEntered += _ => Send(false);
            window.Contents.AddChild(column);
            window.OpenCentered();
            name.GrabKeyboardFocus();
        };
        SaveMapDraft.OnPressed += _ => network.SendSystemNetworkMessage(new CMUMapDraftCommand(false));
        LeaveMapDraft.OnPressed += _ => network.SendSystemNetworkMessage(new CMUMapDraftCommand(true));
        DraftObjects.OnPressed += _ =>
        {
            if (admins.CanAdminPlace())
                ui.GetUIController<CMUEntitySpawningUIController>().ToggleWindow();
        };
        DraftTiles.OnPressed += _ =>
        {
            if (admins.CanAdminPlace())
                ui.GetUIController<CMUTileSpawningUIController>().ToggleWindow();
        };
        DraftDecals.OnPressed += _ =>
        {
            if (admins.CanAdminPlace())
                ui.GetUIController<DecalPlacerUIController>().ToggleWindow();
        };
    }

    internal void SetDraftMode(bool editing)
    {
        PveOperation.Visible = !editing && IoCManager.Resolve<IClientAdminManager>().HasFlag(AdminFlags.Admin | AdminFlags.Round) &&
            IoCManager.Resolve<IEntityManager>().System<Content.Client.CMU14.Lobby.CMUEventAccessSystem>().Board?.Pve == true;
        DraftButtons.Visible = editing;
        ReturnToBodyButton.Visible = GhostWarpButton.Visible = LateJoinButton.Visible = !editing;
    }
}
