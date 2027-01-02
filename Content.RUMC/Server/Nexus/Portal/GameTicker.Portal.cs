namespace Content.Server.GameTicking;

public sealed partial class GameTicker
{
    internal int PortalLobbySeconds => RunLevel != GameRunLevel.PreRoundLobby || _roundStartTime == TimeSpan.Zero
        ? 0
        : Math.Max(0, (int) Math.Ceiling((_roundStartTime - (Paused ? _pauseTime : _gameTiming.CurTime)).TotalSeconds));
}
