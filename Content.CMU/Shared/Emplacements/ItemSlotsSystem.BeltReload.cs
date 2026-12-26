using Content.Shared._RMC14.Emplacements;

namespace Content.Shared.Containers.ItemSlots;

public sealed partial class ItemSlotsSystem
{
    // Called after slot validation. True consumes the interaction even if the
    // do-after is blocked, so another insertion path cannot skip the delay.
    internal bool CMUBeginBeltReload(EntityUid gun, ItemSlot slot, EntityUid belt, EntityUid user,
        EntityUid? mount = null)
    {
        if (slot.ContainerSlot?.ID != "gun_magazine" ||
            !TryComp<CMUBeltReloadComponent>(belt, out var reload) ||
            reload.Delay <= TimeSpan.Zero ||
            !HasComp<MountableWeaponComponent>(gun))
            return false;

        EntityManager.System<SharedWeaponMountSystem>().CMUStartBeltReload(
            gun, mount, slot.Item, belt, user, reload.Delay);
        return true;
    }

    internal bool CMUFinishBeltReload(EntityUid gun, ItemSlot slot, EntityUid belt, EntityUid user)
    {
        if (!CanInsert(gun, slot, belt, user, true) || !_handsSystem.TryDrop(user, belt))
            return false;

        var old = slot.Item;
        if (old is { } previous && !_handsSystem.TryPickupAnyHand(user, previous))
        {
            _handsSystem.TryPickupAnyHand(user, belt);
            return false;
        }

        if (Insert(gun, slot, belt, user, excludeUserAudio: true))
            return true;

        // A container veto must not strand the replacement on the floor.
        if (old is { } restore && slot.ContainerSlot != null)
            _containers.Insert(restore, slot.ContainerSlot);
        _handsSystem.TryPickupAnyHand(user, belt);
        return false;
    }
}
