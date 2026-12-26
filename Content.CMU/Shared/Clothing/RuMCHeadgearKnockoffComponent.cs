namespace Content.Shared.CMU14.Clothing;

/// <summary>Optional overrides for items worn in the head slot.</summary>
[RegisterComponent]
public sealed partial class RuMCHeadgearKnockoffComponent : Component
{
    public const float DefaultHeadshotChance = 0.10f;
    public const float DefaultExplosionChance = 0.35f;

    [DataField]
    public bool CanBeKnockedOff = true;

    [DataField]
    public float HeadshotChance = DefaultHeadshotChance;

    [DataField]
    public float ExplosionChance = DefaultExplosionChance;
}
