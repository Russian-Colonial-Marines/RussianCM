namespace Content.Server.ServerUpdates;

public sealed partial class ServerUpdateManager
{
    internal bool PortalRestartPending => _updateOnRoundEnd || _restartTime != null;

    // Reuse the normal safe shutdown points. The supervisor, never the portal, owns the new process.
    internal void SchedulePortalRestart()
    {
        _updateOnRoundEnd = true;
        ServerEmptyUpdateRestartCheck("portal");
    }
}
