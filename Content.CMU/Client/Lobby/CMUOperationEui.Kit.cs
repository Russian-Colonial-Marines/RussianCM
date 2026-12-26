using System.Linq;
using Content.Shared.CMU14.util;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Roles;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    [Dependency] private IEntityManager _entities = default!;
    private SpriteSystem Sprites => _entities.System<SpriteSystem>();
    private CMUOperationKitWindow? _kit;
    private string _itemEdits = "";
    private string[]? _itemIds;

    private void SetItems(string edits)
    {
        _itemEdits = edits;
        PreviewGear();
        var count = edits.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        _ui.Customize.Text = Loc.GetString("cmu-kit-edit", ("count", count));
    }

    private StartingGearPrototype? KitBasis()
    {
        if (_job.Length == 0)
            return null;
        var job = _prototypes.Index<JobPrototype>(_job);
        var unit = Selected(_ui.Unit, _units);
        if (unit.Length == 0)
            unit = DefaultUnit(job);
        var platoon = unit.Length > 0 ? _prototypes.Index<PlatoonPrototype>(unit) : null;
        return CMUOperationUnits.Issued(_prototypes, _factory, job, platoon, Selected(_ui.Gear, _gear));
    }

    private void PreviewGear()
    {
        var gear = CMUOperationKit.Apply(KitBasis(), _itemEdits);
        CMUKitIcons.Fill(_ui.GearIcons, CMUOperationKit.Icons(gear, _itemEdits), Sprites, _prototypes);
        var preset = Selected(_ui.Gear, _gear);
        _ui.Gear.ToolTip = preset.Length == 0 ? KitBasis()?.ID : preset;
        var custom = _itemEdits.Length > 0 || preset.Length > 0;
        var fixedBody = _job.Length > 0 && _prototypes.Index<JobPrototype>(_job).JobEntity != null;
        _ui.Gear.Disabled = _ui.Customize.Disabled = fixedBody;
        _ui.FieldGear.Visible = !fixedBody && _job.Length > 0 &&
            _prototypes.Index<JobPrototype>(_job).DummyStartingGear != null;
        _ui.ResetGear.Disabled = !custom;
        _ui.GearSearch.Editable = !fixedBody;
        _ui.Issued.Text = Loc.GetString(fixedBody ? "cmu-kit-body" : custom ? "cmu-kit-issued" : "cmu-kit-standard");
    }

    private void OpenKit()
    {
        if (_kit != null)
        {
            _kit.MoveToFront();
            return;
        }
        _kit = new CMUOperationKitWindow();
        var ids = _itemIds ??= _prototypes.EnumeratePrototypes<EntityPrototype>()
            .Where(p => CMUOperationKit.IsItem(p, _factory)).Select(p => p.ID).Order().ToArray();
        _kit.Setup(_ui.Editing.Text ?? "", KitBasis(), _itemEdits, ids, Sprites, _prototypes, _factory, SetItems);
        _kit.OnClose += () => _kit = null;
        _kit.OpenCentered();
    }
}

internal static class CMUKitIcons
{
    public static void Fill(BoxContainer row, IEnumerable<string> items, SpriteSystem sprites, IPrototypeManager prototypes)
    {
        row.RemoveAllChildren();
        foreach (var id in items.Distinct().Take(9))
        {
            if (!prototypes.TryIndex<EntityPrototype>(id, out var item))
                continue;
            row.AddChild(new TextureRect
            {
                Texture = sprites.GetPrototypeIcon(item).Default,
                CanShrink = true,
                Stretch = TextureRect.StretchMode.KeepAspectCentered,
                SetSize = new(32, 32),
                ToolTip = $"{item.Name} · {item.ID}",
                MouseFilter = Control.MouseFilterMode.Stop,
            });
        }
        row.Visible = row.ChildCount > 0;
    }
}
