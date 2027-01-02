using Content.Server.Administration.Logs;
using Content.Server.EUI;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Player;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    [Dependency] private EuiManager _ticketEuis = default!;

    private void OnTicketLogsRequest(CMUTicketLogsRequestEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (!IsTicketAdmin(admin) || !_adminManager.HasAdminFlag(admin, AdminFlags.Logs)
            || !IsCurrent(ev.Key) || GetTicket(ev.Key.Player) is not { Context: { } context } ticket)
            return;

        // Logs use UTC. Anchor on submission so a long lobby does not shift the selected time.
        var center = ticket.OpenedAt.ToUniversalTime() - (context.RoundTime - context.IncidentTime);
        var logs = new AdminLogsEui();
        _ticketEuis.OpenEui(logs, admin);
        logs.SendMessage(new AdminLogsEuiMsg.SetLogFilter(players: [ticket.Player.UserId])
        {
            CMUIncidentTime = center,
        });
    }
}
