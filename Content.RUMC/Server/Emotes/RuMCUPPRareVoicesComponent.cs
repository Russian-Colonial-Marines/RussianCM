namespace Content.Server._RuMC14.Emotes;

/// <summary>
/// Rare vocal emote variants granted by the character's UPP origin at spawn.
/// </summary>
[RegisterComponent]
public sealed partial class RuMCUPPRareVoicesComponent : Component
{
    [DataField]
    public float Chance = 0.1f;
}
