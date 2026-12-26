using Robust.Shared.Audio;
using Robust.Shared.GameStates;

namespace Content.Shared.Projectiles;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMURicochetProjectileComponent : Component
{
    /// <summary>Maximum grazing angle in degrees from the surface plane.</summary>
    [DataField, AutoNetworkedField]
    public float MaxAngle = 30f;

    /// <summary>Probability used independently at launch and at each eligible surface.</summary>
    [DataField, AutoNetworkedField]
    public float Chance = 0.35f;

    [AutoNetworkedField]
    public bool EligibleAtLaunch;

    [DataField, AutoNetworkedField]
    public int Remaining = 1;

    [DataField]
    public SoundSpecifier? Sound = new SoundCollectionSpecifier("MetalBulletImpact", AudioParams.Default.WithVolume(-4f));

    [AutoNetworkedField]
    public EntityUid? LastSurface;

    [AutoNetworkedField]
    public float Travelled;
}
