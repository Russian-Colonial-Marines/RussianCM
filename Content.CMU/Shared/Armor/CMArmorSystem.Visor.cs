using Content.Shared._RMC14.Clothing;
using Content.Shared.Body.Part;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage;

namespace Content.Shared._RMC14.Armor;

public sealed partial class CMArmorSystem
{
    [Dependency] private ItemToggleSystem _visorToggle = default!;

    // Read the same toggle as the equipped sprite. Never mutate the shell's base ratings.
    internal (int Melee, int Bullet) PhysicalArmor(Entity<CMArmorComponent> armor,
        BodyPartType? part = null, TargetBodyZone? zone = null)
    {
        var shell = (armor.Comp.Melee, armor.Comp.Bullet);
        if (part is not (null or BodyPartType.Head) || zone is not (null or TargetBodyZone.Head))
            return shell;

        // A built-in visor takes precedence even while raised. Multiple stored shields never stack.
        if (TryComp<RuMCVisorArmorComponent>(armor, out var visor))
            return !visor.Accessory && _visorToggle.IsActivated(armor.Owner)
                ? (shell.Melee + visor.Melee, shell.Bullet + visor.Bullet)
                : shell;

        if (!TryComp<HelmetAccessoryHolderComponent>(armor, out var holder) || holder.IsHat ||
            !TryComp<StorageComponent>(armor, out var storage) || storage.Container == null)
            return shell;

        foreach (var item in storage.Container.ContainedEntities)
        {
            if (TryComp<RuMCVisorArmorComponent>(item, out var shield) && shield.Accessory &&
                _visorToggle.IsActivated(item))
                return (shell.Melee + shield.Melee, shell.Bullet + shield.Bullet);
        }

        return shell;
    }
}
