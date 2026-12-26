using Content.Client.Examine;
using Content.Shared._RMC14.NightVision;
using Content.Shared._RMC14.Stealth;
using Content.Shared._RMC14.Synth;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.NightVision;

/// <summary>Outlines the normal visible sprites without redrawing bodies above walls.</summary>
public sealed class CMULifeOutlineSystem : EntitySystem
{
    internal const string ShaderKey = "cmu-nv-life";
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(125);

    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private ContainerSystem _containers = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    private readonly HashSet<Entity<MobStateComponent>> _candidates = new();
    private readonly HashSet<EntityUid> _outlined = new();
    private readonly HashSet<EntityUid> _visible = new();
    private ShaderInstance? _outline;
    private TimeSpan _next;

    public override void FrameUpdate(float frameTime)
    {
        if (_players.LocalEntity is not { } wearer ||
            !TryComp<NightVisionComponent>(wearer, out var vision) ||
            vision.State == NightVisionState.Off || vision.Optics != CMUNightVisionOptics.LifeOutline)
        {
            if (_outlined.Count > 0)
                Clear();
            _next = default;
            return;
        }

        if (_timing.CurTime < _next)
            return;
        _next = _timing.CurTime + Interval;
        Refresh(wearer, _eye.CurrentEye.Position.MapId, _eye.GetWorldViewbounds());
    }

    internal void Refresh(EntityUid wearer, MapId map, Box2Rotated bounds)
    {
        _candidates.Clear();
        _visible.Clear();
        _lookup.GetEntitiesIntersecting(map, bounds, _candidates);
        foreach (var (uid, mob) in _candidates)
        {
            if (uid == wearer || _mobs.IsDead(uid, mob) || _mobs.IsInvalidState(uid, mob) ||
                HasComp<SynthComponent>(uid) || HasComp<EntityActiveInvisibleComponent>(uid) ||
                TryComp<CMUYautjaOpticalCloakComponent>(uid, out var cloak) && cloak.Enabled ||
                !TryComp<SpriteComponent>(uid, out var sprite) || !sprite.Visible || sprite.Color.A <= 0 ||
                _containers.IsEntityOrParentInContainer(uid) ||
                !_examine.InRangeUnOccluded(wearer, uid, float.MaxValue))
                continue;

            _visible.Add(uid);
            if (_sprites.TryGetPostShader(sprite, ShaderKey, out _))
                continue;

            _outline ??= CreateOutline();
            _sprites.SetPostShader(sprite, new SpriteComponent.PostShaderArgs(ShaderKey, _outline));
        }

        foreach (var uid in _outlined)
        {
            if (!_visible.Contains(uid))
                Remove(uid);
        }
        _outlined.Clear();
        _outlined.UnionWith(_visible);
        _candidates.Clear();
    }

    private ShaderInstance CreateOutline()
    {
        var shader = _prototypes.Index<ShaderPrototype>("RMCAuraOutline").InstanceUnique();
        shader.SetParameter("outline_color", Color.Red);
        shader.SetParameter("outline_width", 1.5f);
        shader.SetParameter("outline_fullbright", true);
        return shader;
    }

    private void Remove(EntityUid uid)
    {
        if (!TerminatingOrDeleted(uid) && TryComp<SpriteComponent>(uid, out var sprite))
            _sprites.RemovePostShader(sprite, ShaderKey);
    }

    private void Clear()
    {
        foreach (var uid in _outlined)
            Remove(uid);
        _outlined.Clear();
        _visible.Clear();
    }

    public override void Shutdown()
    {
        Clear();
        base.Shutdown();
    }
}
