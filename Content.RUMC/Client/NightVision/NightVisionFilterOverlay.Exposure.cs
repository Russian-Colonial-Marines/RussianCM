using System.Numerics;
using Content.Client._RuMC14.NightVision;
using Content.Shared.Inventory;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._RMC14.NightVision;

public sealed partial class NightVisionFilterOverlay
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IGameTiming _clock = default!;

    private static readonly ProtoId<ShaderPrototype> MeterId = "RuMCNightVisionMeter";
    private ShaderInstance? _meter;
    private IRenderTexture? _history;
    private IRenderTexture? _output;
    private EntityUid? _source;
    private TimeSpan _lastSample;

    private void ApplyOptics(DrawingHandleWorld handle, ShaderInstance filter, Texture screen)
    {
        if (_players.LocalEntity is not { } user ||
            !_entity.System<InventorySystem>().TryGetSlotEntity(user, "eyes", out var goggles) ||
            !_entity.TryGetComponent(goggles, out RuMCNightVisionEffectsComponent? settings))
        {
            _source = null;
            filter.SetParameter("exposure_map", Texture.Black);
            filter.SetParameter("bloom_strength", 0f);
            filter.SetParameter("dark_noise", 1f);
            return;
        }

        filter.SetParameter("bloom_strength", Math.Clamp(settings.BloomStrength, 0f, 1f));
        filter.SetParameter("bloom_threshold", Math.Clamp(settings.BloomThreshold, 0f, 0.99f));
        filter.SetParameter("bloom_radius", Math.Clamp(settings.BloomRadius, 0f, 12f));
        filter.SetParameter("dark_noise", Math.Clamp(settings.DarkNoiseMultiplier, 1f, 6f));

        var now = _clock.RealTime;
        var dt = (float) (now - _lastSample).TotalSeconds;
        var reset = goggles != _source || dt > 0.5f;
        if (reset || dt >= 1f / 30f)
        {
            _meter ??= _prototypes.Index(MeterId).InstanceUnique();
            _history ??= _clyde.CreateRenderTarget(Vector2i.One, RenderTargetColorFormat.Rgba8, name: "RuMC NV history");
            _output ??= _clyde.CreateRenderTarget(Vector2i.One, RenderTargetColorFormat.Rgba8, name: "RuMC NV meter");
            _meter.SetParameter("SCREEN_TEXTURE", screen);
            _meter.SetParameter("previous_gain", reset ? Texture.Black : _history.Texture);
            _meter.SetParameter("limits", new Vector2(Math.Clamp(settings.MinGain, 0.2f, 1f),
                Math.Clamp(settings.MaxGain, 1f, 2f)));
            _meter.SetParameter("response", new Vector2(Response(dt, settings.AttackSeconds),
                Response(dt, settings.RecoverySeconds)));
            // A single fragment measures the visible scene. Keep both samples on the GPU.
            handle.RenderInRenderTarget(_output, () =>
            {
                handle.SetTransform(Matrix3x2.Identity);
                handle.UseShader(_meter);
                handle.DrawRect(new Box2(0, 0, 1, 1), Color.White);
                handle.UseShader(null);
            }, null);
            (_history, _output) = (_output, _history);
            _lastSample = now;
            _source = goggles;
        }
        filter.SetParameter("exposure_map", _history!.Texture);
    }

    // Seconds to reach 95% of the target, independent of the client's frame rate.
    public static float Response(float dt, float seconds) =>
        1f - MathF.Exp(-3f * Math.Clamp(dt, 0f, 0.5f) / Math.Max(0.01f, seconds));

    protected override void DisposeBehavior()
    {
        _history?.Dispose();
        _output?.Dispose();
        _meter?.Dispose();
        _circular?.Dispose();
        _shader.Dispose();
        base.DisposeBehavior();
    }
}
