using Content.Server.Administration;
using Content.Server.EUI;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server.CMU14.Lobby;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class CMUEventSetupCommand : LocalizedEntityCommands
{
    [Dependency] private EuiManager _euis = default!;

    [Dependency] private IAdminManager _admins = default!;
    public override string Command => "eventsetup";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }
        if (_admins.HasAdminFlag(player, AdminFlags.Admin | AdminFlags.Round))
            _euis.OpenEui(new CMUOperationEui { OpenEvents = true }, player);
        else
            _euis.OpenEui(new CMUEventSetupEui(), player);
    }
}
