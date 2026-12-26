using System.Linq;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Network;

namespace Content.Server.Ghost.Roles;

public sealed partial class GhostRoleSystem
{
    private readonly Dictionary<uint, NetUserId> _operationReservations = new();

    private bool OperationEligible(uint id, NetUserId user) =>
        !_operationReservations.TryGetValue(id, out var reserved) || reserved == user;

    public List<CMUGhostOffer> OperationOffers() => GetGhostRolesInfo(null)
        .Select(role => new CMUGhostOffer(role.Identifier, role.Name,
            _operationReservations.TryGetValue(role.Identifier, out var reserved) ? reserved : null))
        .OrderBy(offer => offer.Label).ThenBy(offer => offer.Id).ToList();

    public bool ReserveOperationRole(uint id, NetUserId? player)
    {
        if (!_ghostRoles.TryGetValue(id, out var role) || role.Comp.Taken || _callInChoices.ContainsKey(id) ||
            TerminatingOrDeleted(role.Owner) || IsControlledGhostRole(role.Owner) || MetaData(role.Owner).EntityPaused)
            return false;

        if (player is { } user)
            _operationReservations[id] = user;
        else
            _operationReservations.Remove(id);
        UpdateAllEui();
        return true;
    }
}
