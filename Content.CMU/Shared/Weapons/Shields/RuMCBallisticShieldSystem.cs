using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.DoAfter;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Movement.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;

namespace Content.Shared.CMU14.Weapons.Shields;

public sealed partial class RuMCBallisticShieldSystem : EntitySystem
{
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedItemSystem _items = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private SharedWieldableSystem _wield = default!;
    [Dependency] private DamageableSystem _damage = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<RuMCBallisticShieldComponent, UseInHandEvent>(OnUse, before: [typeof(SharedWieldableSystem)]);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, GotEquippedHandEvent>(OnPickup);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, BreakageEventArgs>(OnBreak);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, DamageChangedEvent>(OnDamageChanged);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, ItemWieldedEvent>(OnWield);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, ItemUnwieldedEvent>(OnUnwield);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, GotUnequippedHandEvent>(OnDrop);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, RuMCRaiseShieldEvent>(OnRaised);
        SubscribeLocalEvent<RuMCBallisticShieldComponent, HeldRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnSpeed);
    }

    private void OnPickup(Entity<RuMCBallisticShieldComponent> ent, ref GotEquippedHandEvent args)
    {
        if (ent.Comp.CarrySpeed != 1f)
            _movement.RefreshMovementSpeedModifiers(args.User);
    }

    private void OnBreak(Entity<RuMCBallisticShieldComponent> ent, ref BreakageEventArgs args)
    {
        if (ent.Comp.Broken)
            return;

        ent.Comp.Broken = true;
        if (_hands.IsHeld(ent.Owner, out var user))
        {
            Lower(ent, user.Value);
            if (HasComp<WieldableComponent>(ent))
                _wield.TryUnwield((ent.Owner, null), user.Value, force: true);
        }
        Dirty(ent);
        UpdateVisuals(ent);
    }

    private void OnDamageChanged(Entity<RuMCBallisticShieldComponent> ent, ref DamageChangedEvent args)
    {
        if (!ent.Comp.Broken || _damage.GetTotalDamage((ent.Owner, args.Damageable)) > 0)
            return;

        ent.Comp.Broken = false;
        Dirty(ent);
        UpdateVisuals(ent);
    }

    private void OnUse(Entity<RuMCBallisticShieldComponent> ent, ref UseInHandEvent args)
    {
        if (ent.Comp.Broken)
        {
            args.Handled = true;
            return;
        }
        // Two-handed shields use the normal wield action, including its alternate verb.
        if (args.Handled || HasComp<WieldableComponent>(ent))
            return;

        args.Handled = true;
        if (ent.Comp.Raised || ent.Comp.Raising != null)
            Lower(ent, args.User);
        else
            Start(ent, args.User);
    }

    private void OnWield(Entity<RuMCBallisticShieldComponent> ent, ref ItemWieldedEvent args)
    {
        if (ent.Comp.Broken)
        {
            _wield.TryUnwield((ent.Owner, null), args.User, force: true);
            return;
        }
        Start(ent, args.User);
    }

    private void Start(Entity<RuMCBallisticShieldComponent> ent, EntityUid user)
    {
        var action = new DoAfterArgs(EntityManager, user, ent.Comp.RaiseTime, new RuMCRaiseShieldEvent(), ent.Owner, used: ent.Owner)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
        };
        if (!_doAfter.TryStartDoAfter(action, out var id))
        {
            if (HasComp<WieldableComponent>(ent))
                _wield.TryUnwield((ent.Owner, null), user, force: true);
            return;
        }

        ent.Comp.Raising = id.Value.Index;
        Dirty(ent);
    }

    private void OnRaised(Entity<RuMCBallisticShieldComponent> ent, ref RuMCRaiseShieldEvent args)
    {
        if (ent.Comp.Raising != args.DoAfter.Id.Index)
            return;

        ent.Comp.Raising = null;
        Dirty(ent);
        if (args.Cancelled || !_hands.IsHolding(args.User, ent.Owner))
        {
            if (HasComp<WieldableComponent>(ent))
                _wield.TryUnwield((ent.Owner, null), args.User, force: true);
            return;
        }

        args.Handled = true;
        SetRaised(ent, args.User, true);
    }

    private void OnUnwield(Entity<RuMCBallisticShieldComponent> ent, ref ItemUnwieldedEvent args)
    {
        Lower(ent, args.User);
    }

    private void OnDrop(Entity<RuMCBallisticShieldComponent> ent, ref GotUnequippedHandEvent args)
    {
        Lower(ent, args.User);
        if (ent.Comp.CarrySpeed != 1f)
            _movement.RefreshMovementSpeedModifiers(args.User);
    }

    private void Lower(Entity<RuMCBallisticShieldComponent> ent, EntityUid user)
    {
        if (ent.Comp.Raising is { } id)
        {
            ent.Comp.Raising = null;
            Dirty(ent);
            _doAfter.Cancel(new DoAfterId(user, id));
        }

        if (ent.Comp.Raised)
            SetRaised(ent, user, false);
    }

    private void SetRaised(Entity<RuMCBallisticShieldComponent> ent, EntityUid user, bool raised)
    {
        ent.Comp.Raised = raised;
        Dirty(ent);
        UpdateVisuals(ent);
        if (ent.Comp.Speed != ent.Comp.CarrySpeed)
            _movement.RefreshMovementSpeedModifiers(user);
    }

    private void UpdateVisuals(Entity<RuMCBallisticShieldComponent> ent)
    {
        var shield = ent.Comp;
        _items.SetHeldPrefix(ent.Owner, shield.Broken ? "broken" : shield.Raised ? shield.RaisedPrefix : shield.LoweredPrefix);
        _appearance.SetData(ent.Owner, RuMCShieldVisuals.State, shield.Broken ? "Broken" : shield.Raised ? "Raised" : "Lowered");
    }

    private void OnSpeed(Entity<RuMCBallisticShieldComponent> ent, ref HeldRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        args.Args.ModifySpeed(ent.Comp.Raised ? ent.Comp.Speed : ent.Comp.CarrySpeed);
    }
}
