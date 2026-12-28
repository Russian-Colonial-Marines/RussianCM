namespace Content.Shared.Maps;

public sealed partial class GameMapPrototype
{
    /// <summary>Offer this carrier to either side in the PvE operation editor.</summary>
    [DataField]
    public bool PveShip { get; private set; }
}
