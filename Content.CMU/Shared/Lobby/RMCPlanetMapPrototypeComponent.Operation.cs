using Robust.Shared.Serialization.Manager;

namespace Content.Shared._RMC14.Rules;

public sealed partial class RMCPlanetMapPrototypeComponent
{
    [Access(Other = AccessPermissions.ReadExecute)]
    public RMCPlanetMapPrototypeComponent ForOperation(ISerializationManager serializer, bool govShip, bool opShip)
    {
        var copy = serializer.CreateCopy(this, notNullableOverride: true);
        copy.GovforInShip = govShip;
        copy.OpforInShip = opShip;
        return copy;
    }
}
