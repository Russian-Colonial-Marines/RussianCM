namespace Content.Client._RuMC14.NightVision;

/// <summary>Local optics tuning on the equipped goggles. No replicated exposure state.</summary>
[RegisterComponent]
public sealed partial class RuMCNightVisionEffectsComponent : Component
{
    [DataField] public float DarkNoiseMultiplier = 2f;
    [DataField] public float BloomStrength = 0.3f;
    [DataField] public float BloomThreshold = 0.55f;
    [DataField] public float BloomRadius = 4f;
    [DataField] public float MinGain = 0.65f;
    [DataField] public float MaxGain = 1.4f;
    [DataField] public float AttackSeconds = 0.12f;
    [DataField] public float RecoverySeconds = 1.5f;
}
