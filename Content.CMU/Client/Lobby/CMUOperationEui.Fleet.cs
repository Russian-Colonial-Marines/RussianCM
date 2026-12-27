using System.Linq;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.util;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private DefaultWindow? _fleetWindow;

    private void OpenFleet()
    {
        if (_fleetWindow != null)
        {
            _fleetWindow.MoveToFront();
            return;
        }

        var window = _fleetWindow = new DefaultWindow { Title = Loc.GetString("cmu-pve-fleet"), MinSize = new(625, 540) };
        window.OnClose += () => _fleetWindow = null;
        var state = _state;
        var map = _prototypes.TryIndex<EntityPrototype>(state.Planet, out var planet) &&
            planet.TryComp(out RMCPlanetMapPrototypeComponent? settings, _factory) ? settings.MapId : null;
        var tabs = new TabContainer { Margin = new Thickness(10) };
        window.Contents.AddChild(tabs);
        void Side(bool gov)
        {
            var unit = gov ? state.Govfor : state.Opfor;
            if (!_prototypes.TryIndex<PlatoonPrototype>(unit, out var platoon))
                return;
            var fleet = gov ? state.GovFleet : state.OpFleet;
            var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(10), SeparationOverride = 7 };
            tabs.AddChild(column);
            tabs.SetTabTitle(tabs.ChildCount - 1, $"{Loc.GetString(gov ? "cmu-op-gov" : "cmu-op-op")}  /  {unit}");
            var custom = new CheckBox { Text = Loc.GetString("cmu-pve-aircraft"), Pressed = fleet.CustomAircraft };
            column.AddChild(custom);
            var aircraft = new Dictionary<string, CheckBox>();
            var dropships = CMUOperationAircraft.Dropships(map, platoon.CompatibleDropships, fleet);
            var air = new GridContainer { Columns = 2, Visible = custom.Pressed };
            column.AddChild(air);
            foreach (var file in platoon.CompatibleDropships.Concat(platoon.CompatibleFighters).Distinct())
            {
                var path = file.ToString();
                var title = file.Filename switch
                {
                    "dynamic_gunship.yml" => "Lexington",
                    "omaha_deployment.yml" => "Mohawk · Omaha",
                    _ => Readable(file.Filename.Replace(".yml", "").Replace('_', ' ')),
                };
                // Enabling the override should start with the available aircraft.
                // Previously the first Apply silently selected an empty fleet.
                var allowed = CMUOperationAircraft.Allowed(map, file);
                var box = new CheckBox
                {
                    Text = Short(title, 29),
                    ToolTip = allowed ? path : Loc.GetString("cmu-pve-aircraft-restricted"),
                    Disabled = !allowed,
                    Pressed = allowed && (dropships.Contains(file) || fleet.CustomAircraft && fleet.Aircraft.Contains(path)),
                };
                aircraft.Add(path, box);
                air.AddChild(box);
            }
            custom.OnToggled += _ => air.Visible = custom.Pressed;
            column.AddChild(new RichTextLabel { Text = Loc.GetString("cmu-pve-fleet-hint"), MaxWidth = 550 });
            var vehicles = platoon.VehicleSupplyCatalog.Select(p => p.Id).ToHashSet();
            var parts = vehicles.SelectMany(id => state.VehicleParts.GetValueOrDefault(id) ?? new()).Distinct().ToArray();
            var choices = new Dictionary<string, CheckBox>();
            var filter = new LineEdit { PlaceHolder = Loc.GetString("cmu-pve-fleet-search"), HorizontalExpand = true };
            var all = new CMUActionButton { Text = Loc.GetString("cmu-pve-all") };
            var none = new CMUActionButton { Text = Loc.GetString("cmu-pve-none") };
            var group = new OptionButton { MinWidth = 132 };
            group.AddItem(Loc.GetString("cmu-pve-vehicles"), 0);
            group.AddItem(Loc.GetString("cmu-pve-parts"), 1);
            group.SelectId(0);
            column.AddChild(new BoxContainer { SeparationOverride = 5, Children = { group, filter, all, none } });
            var rows = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 3 };
            column.AddChild(new ScrollContainer { HScrollEnabled = false, VerticalExpand = true, Children = { rows } });
            var items = vehicles.Concat(parts).Distinct().Where(id => _prototypes.HasIndex<EntityPrototype>(id))
                .Select(id => _prototypes.Index<EntityPrototype>(id)).OrderBy(proto => proto.Name).ToList();
            foreach (var proto in items)
            {
                var line = new BoxContainer { SeparationOverride = 7 };
                var icon = new BoxContainer();
                CMUKitIcons.Fill(icon, new[] { proto.ID }, Sprites, _prototypes);
                var check = new CheckBox { Text = Short(proto.Name, 51), ToolTip = proto.ID, Pressed = !fleet.Blocked.Contains(proto.ID) };
                line.AddChild(icon);
                line.AddChild(check);
                rows.AddChild(line);
                choices[proto.ID] = check;
            }
            void Refresh()
            {
                var text = filter.Text.Trim();
                foreach (var proto in items)
                    choices[proto.ID].Parent!.Visible = vehicles.Contains(proto.ID) == (group.SelectedId == 0) &&
                        (proto.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || proto.ID.Contains(text, StringComparison.OrdinalIgnoreCase));
            }
            void SetVisible(bool enabled)
            {
                foreach (var box in choices.Values)
                    if (box.Parent!.Visible)
                        box.Pressed = enabled;
            }
            all.OnPressed += _ => SetVisible(true);
            none.OnPressed += _ => SetVisible(false);
            filter.OnTextChanged += _ => Refresh();
            group.OnItemSelected += args =>
            {
                group.SelectId(args.Id);
                filter.Text = "";
                Refresh();
            };
            Refresh();
            var apply = new CMUActionButton { Text = Loc.GetString("cmu-pve-fleet-apply", ("unit", unit)), Primary = true };
            apply.OnPressed += _ =>
            {
                SendMessage(new CMUOperationMessage(CMUOperationAction.SetFleet)
                {
                    GovSide = gov, Govfor = state.Govfor, Opfor = state.Opfor,
                    Fleet = new CMUOperationFleet
                    {
                        Revision = fleet.Revision, CustomAircraft = custom.Pressed,
                        Aircraft = custom.Pressed ? aircraft.Where(p => p.Value.Pressed).Select(p => p.Key).ToList() : new(),
                        Blocked = choices.Where(p => !p.Value.Pressed).Select(p => p.Key).ToHashSet(),
                    },
                });
                window.Close();
            };
            column.AddChild(apply);
        }
        Side(true);
        Side(false);
        window.OpenCentered();
    }
}
