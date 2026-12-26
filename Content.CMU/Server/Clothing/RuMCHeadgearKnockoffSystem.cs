using System.Numerics;
using Content.Shared._RMC14.Explosion;
using Content.Shared._RMC14.Weapons.Ranged;
using Content.Shared.Clothing.Components;
using Content.Shared.CMU14.Clothing;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Clothing;

public sealed partial class RuMCHeadgearKnockoffSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    private const float BlastRadius = 3f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<InventoryComponent, DamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<HitLocationComponent, ExplosionReceivedEvent>(OnExplosion);
    }

    // Resolve armor and hit location before removing the helmet.
    private void OnDamage(Entity<InventoryComponent> wearer, ref DamageChangedEvent args)
    {
        if (args.TargetZone == TargetBodyZone.Head &&
            args.Impact.Delivery == DamageImpactDelivery.Projectile &&
            args.DamageIncreased && HasComp<RMCBulletComponent>(args.Tool))
            TryKnockOff(wearer, explosion: false);
    }

    // One roll per blast, independent of how damage was split between limbs.
    private void OnExplosion(Entity<HitLocationComponent> wearer, ref ExplosionReceivedEvent args)
    {
        if (args.Damage.GetTotal() <= 0)
            return;

        var pos = _transform.GetMapCoordinates(wearer);
        if (pos.MapId == args.Epicenter.MapId &&
            Vector2.DistanceSquared(pos.Position, args.Epicenter.Position) <= BlastRadius * BlastRadius)
            TryKnockOff(wearer, explosion: true);
    }

    private void TryKnockOff(EntityUid wearer, bool explosion)
    {
        if (!_inventory.TryGetSlotEntity(wearer, "head", out var item) ||
            !HasComp<ClothingComponent>(item) || HasComp<AttachedClothingComponent>(item))
            return;

        TryComp(item, out RuMCHeadgearKnockoffComponent? settings);
        if (settings?.CanBeKnockedOff == false)
            return;

        var chance = explosion
            ? settings?.ExplosionChance ?? RuMCHeadgearKnockoffComponent.DefaultExplosionChance
            : settings?.HeadshotChance ?? RuMCHeadgearKnockoffComponent.DefaultHeadshotChance;

        if (_random.Prob(chance))
            _inventory.TryUnequip(wearer, "head", silent: true);
    }
}
