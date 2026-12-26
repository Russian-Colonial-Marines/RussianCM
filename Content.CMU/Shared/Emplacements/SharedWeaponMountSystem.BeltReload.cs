using Content.Shared.DoAfter;
using Content.Shared.Foldable;
using Content.Shared.Weapons.Ranged.Components;

namespace Content.Shared._RMC14.Emplacements;

public abstract partial class SharedWeaponMountSystem
{
    internal void CMUStartBeltReload(EntityUid gun, EntityUid? mount, EntityUid? previous,
        EntityUid belt, EntityUid user, TimeSpan delay)
    {
        if (!_hands.IsHolding(user, belt))
            return;

        var ev = new CMUBeltReloadDoAfterEvent(GetNetEntity(previous));
        _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, delay, ev, gun, mount ?? gun, belt)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
            CancelDuplicate = false,
        });
    }

    [SubscribeLocalEvent]
    private void OnCMUBeltReload(Entity<MountableWeaponComponent> gun, ref CMUBeltReloadDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } target || args.Used is not { } belt ||
            !_hands.IsHolding(args.User, belt) || !TryComp<BallisticAmmoProviderComponent>(belt, out var ammo))
            return;

        // A gun can be detached or replaced while a loader is busy.
        if (target == gun.Owner
                ? gun.Comp.MountedTo != null
                : !TryComp<WeaponMountComponent>(target, out var mount) || mount.MountedEntity != gun.Owner)
            return;

        if (!_slots.TryGetSlot(gun.Owner, MagazineKey, out var slot) ||
            GetNetEntity(slot.Item) != args.Previous ||
            !_slots.CMUFinishBeltReload(gun.Owner, slot, belt, args.User))
            return;

        args.Handled = true;
        if (target == gun.Owner)
            return;

        var layer = TryComp<FoldableComponent>(target, out var foldable) && foldable.IsFolded
            ? WeaponMountComponentVisualLayers.FoldedAmmo
            : WeaponMountComponentVisualLayers.MountedAmmo;
        _appearance.SetData(target, layer, ammo.Count > 0);
    }
}
