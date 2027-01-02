using Content.Shared._RMC14.NightVision;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Client._RMC14.NightVision;

/// <summary>
/// Applies client-side lighting, overlay, and FoV effects for RMC night vision.
/// </summary>
public sealed partial class NightVisionSystem : SharedNightVisionSystem
{
    [Dependency] private ILightManager _light = default!;
    [Dependency] private IOverlayManager _overlay = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedEyeSystem _eye = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<NightVisionComponent, LocalPlayerAttachedEvent>(OnNightVisionAttached);
        SubscribeLocalEvent<NightVisionComponent, LocalPlayerDetachedEvent>(OnNightVisionDetached);
        SubscribeLocalEvent<NightVisionComponent, EntParentChangedMessage>(OnNightVisionParentChanged);
        SubscribeLocalEvent<NightVisionComponent, MapUidChangedEvent>(OnNightVisionMapChanged);
    }

    private void OnNightVisionAttached(Entity<NightVisionComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        NightVisionChanged(ent);
    }

    private void OnNightVisionDetached(Entity<NightVisionComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        Off();
    }

    private void OnNightVisionParentChanged(Entity<NightVisionComponent> ent, ref EntParentChangedMessage args)
    {
        NightVisionChanged(ent);
    }

    private void OnNightVisionMapChanged(Entity<NightVisionComponent> ent, ref MapUidChangedEvent args)
    {
        NightVisionChanged(ent);
    }

    protected override void NightVisionChanged(Entity<NightVisionComponent> ent)
    {
        if (ent != _player.LocalEntity)
            return;

        switch (ent.Comp.State)
        {
            case NightVisionState.Off:
                Off();
                break;
            case NightVisionState.Half:
                Half(ent);
                break;
            case NightVisionState.Full:
                Full(ent);
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }
    }

    protected override void NightVisionRemoved(Entity<NightVisionComponent> ent)
    {
        if (ent != _player.LocalEntity)
            return;

        Off();
    }

    private void SetExperimentalMesons(bool on)
    {
        // Entity deletion can remove the eye before night vision and the local player session.
        if (_player.LocalEntity is not { } local || !TryComp<EyeComponent>(local, out var eye))
            return;

        // Experimental synth mesons use FoV only; older RMC meson optics keep their existing visuals.
        _eye.SetDrawFov(local, !on, eye);
    }

    private void Off()
    {
        _overlay.RemoveOverlay<NightVisionOverlay>();
        // RuMC edit start
        if (_overlay.TryGetOverlay<NightVisionFilterOverlay>(out var filter))
        {
            _overlay.RemoveOverlay(filter);
            filter.Dispose();
        }
        // RuMC edit end
        _overlay.RemoveOverlay<HalfNightVisionBrightnessOverlay>();
        _light.DrawLighting = true;
        SetExperimentalMesons(false);
    }

    private void Half(Entity<NightVisionComponent> ent)
    {
        if (ent.Comp.Overlay)
            _overlay.AddOverlay(new NightVisionOverlay());
        else // RuMC edit
            _overlay.RemoveOverlay<NightVisionOverlay>(); // RuMC edit

        // RuMC edit start
        if (ent.Comp.Green && !_overlay.HasOverlay<NightVisionFilterOverlay>())
            _overlay.AddOverlay(new NightVisionFilterOverlay());

        _overlay.RemoveOverlay<HalfNightVisionBrightnessOverlay>();
        // RuMC edit end
        _overlay.AddOverlay(new HalfNightVisionBrightnessOverlay());

        _light.DrawLighting = true;
        SetExperimentalMesons(ent.Comp.ExperimentalMesonFov);
    }

    private void Full(Entity<NightVisionComponent> ent)
    {
        if (ent.Comp.Overlay)
            _overlay.AddOverlay(new NightVisionOverlay());
        else // RuMC edit
            _overlay.RemoveOverlay<NightVisionOverlay>(); // RuMC edit

        // RuMC edit start
        if (ent.Comp.Green && !_overlay.HasOverlay<NightVisionFilterOverlay>())
            _overlay.AddOverlay(new NightVisionFilterOverlay());

        // Keep real lamps and flashes in the image for adaptive optics.
        var adaptive = ent.Comp.Optics == RuMCNightVisionOptics.Circular;
        _light.DrawLighting = adaptive;
        _overlay.RemoveOverlay<HalfNightVisionBrightnessOverlay>();
        if (adaptive)
            _overlay.AddOverlay(new HalfNightVisionBrightnessOverlay(0.78f));
        // RuMC edit end
        SetExperimentalMesons(ent.Comp.ExperimentalMesonFov);
    }
}
