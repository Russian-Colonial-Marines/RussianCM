using System.Globalization;
using System.Linq;
using System.Net;
using System.Text.Json;
using Content.Server._RuMC14.Nexus;
using Content.Server.Chat.Systems;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server.RoundEnd;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.Chat;
using Robust.Shared;
using Robust.Shared.Utility;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    internal static AdminFlags? RequiredPortalFlags(string action) => action switch
    {
        "round.start" or "round.end" or "round.restart" or "lobby.pause" or "lobby.resume" or "lobby.delay"
            or "round.mode" or "vote.start" or "vote.cancel" => AdminFlags.Round,
        "round.map" => AdminFlags.Round | AdminFlags.Admin,
        "server.restart" or "server.maintenance" or "server.open" => AdminFlags.Server,
        "cvar.set" => AdminFlags.Server | AdminFlags.VarEdit,
        "announcement.send" => AdminFlags.Moderator,
        _ => null,
    };

    private static string PortalPhase(GameTicker ticker) => ticker.RunLevel switch
    {
        GameRunLevel.PreRoundLobby => "lobby",
        GameRunLevel.InRound => "round",
        _ => "end",
    };

    private IEnumerable<string> PortalActions(GameTicker ticker, AuRoundSystem round)
    {
        yield return "announcement.send";
        yield return "cvar.set";
        if (!_config.GetCVar(CCVars.WhitelistEnabled))
            yield return "server.maintenance";
        else if (_portalMaintenance)
            yield return "server.open";
        if (_portalAllowRestart && !_portalUpdates.PortalRestartPending)
            yield return "server.restart";

        if (ticker.DummyTicker)
            yield break;

        yield return "round.restart";
        if (ticker.RunLevel == GameRunLevel.InRound)
            yield return "round.end";
        if (ticker.RunLevel != GameRunLevel.PreRoundLobby)
            yield break;

        if (!round.PortalVotePending && !round.PortalNeedsPlanet)
            yield return "round.start";
        if (!ticker.Paused || !round.PortalNeedsPlanet)
            yield return ticker.Paused ? "lobby.resume" : "lobby.pause";
        if (ticker.PortalLobbySeconds > 0)
            yield return "lobby.delay";
        if (round.KabanSelectionOpen)
        {
            if (ticker.Paused)
                yield return "round.mode";
            if (ticker.Preset != null)
                yield return "round.map";
            yield return round.PortalVotePending ? "vote.cancel" : "vote.start";
        }
    }

    internal object PortalState(NexusStaffAccess staff)
    {
        var ticker = _entityManager.System<GameTicker>();
        var round = _entityManager.System<AuRoundSystem>();
        var phase = PortalPhase(ticker);
        var actions = PortalActions(ticker, round)
            .Where(a => RequiredPortalFlags(a) is {} required && staff.Data.HasFlag(required)).ToArray();
        var mode = ticker.Decoy ?? (phase == "lobby" ? ticker.Preset : ticker.CurrentPreset);
        var showAdmins = staff.Data.HasFlag(AdminFlags.AdminWho);
        var edit = actions.Contains("cvar.set");
        var selected = round.PortalNeedsPlanet ? "" : round.GetSelectedPlanetId() ?? _gameMapManager.GetSelectedMap()?.ID ?? "";
        var maps = actions.Contains("round.map")
            ? round.KabanCatalog().Where(o => o.Mode == ticker.Preset?.ID).Select(o => o.Planet).Distinct().Order().ToArray()
            : [];
        return new
        {
            instance = _nexusInstance,
            account = staff.UserId.UserId,
            flags = AdminFlagsHelper.FlagsToNames(staff.Data.Flags),
            round = ticker.RoundId,
            phase,
            players = _playerManager.PlayerCount,
            capacity = Math.Min(_playerManager.MaxPlayers, _config.GetCVar(CCVars.SoftMaxPlayers)),
            mode = mode?.ID ?? "",
            map = ticker.Decoy == null ? selected : "",
            seconds = phase == "lobby" ? 0 : Math.Max(0, (int) ticker.RoundDuration().TotalSeconds),
            paused = ticker.Paused,
            lobbySeconds = ticker.PortalLobbySeconds,
            adminsVisible = showAdmins,
            admins = showAdmins ? _portalAdmins.ActiveAdmins.Where(a =>
                    _adminManager.GetAdminData(a) is {} data && (!data.Stealth || staff.Data.CanStealth()))
                .Select(a => a.Name).Order().ToArray() : [],
            commit = _config.GetCVar(CVars.BuildVersion),
            engine = _config.GetCVar(CVars.BuildEngineVersion),
            nextMap = phase == "lobby" ? selected : "",
            nextMode = ticker.Preset?.ID ?? "",
            maintenance = _config.GetCVar(CCVars.WhitelistEnabled),
            restartPending = _portalUpdates.PortalRestartPending,
            maps,
            modes = actions.Contains("round.mode")
                ? round.KabanCatalog().Select(o => o.Mode).Distinct().Order().ToArray() : _portalModes,
            actions,
            motd = actions.Contains("announcement.send") ? _config.GetCVar(CCVars.MOTD) : null,
            canPersist = edit && _portalFile != null,
            cvars = edit ? PortalVariableSnapshot() : [],
        };
    }

    private PortalResponse ApplyPortalCommand(AdminData actor, PortalCommand request, NexusPortalOverrides? prepared)
    {
        var ticker = _entityManager.System<GameTicker>();
        var round = _entityManager.System<AuRoundSystem>();
        if (request.Round != ticker.RoundId || request.Phase != PortalPhase(ticker)
            || !PortalActions(ticker, round).Contains(request.Action))
            return new(HttpStatusCode.Conflict);

        if (request.Action is not ("round.mode" or "round.map" or "lobby.delay") && request.Target != "")
            return new(HttpStatusCode.BadRequest);

        switch (request.Action)
        {
            case "round.start":
                ticker.StartRound();
                if (ticker.RunLevel != GameRunLevel.InRound)
                    return new(HttpStatusCode.Conflict);
                break;
            case "round.end":
                _entityManager.System<RoundEndSystem>().EndRound();
                break;
            case "round.restart":
                ticker.RestartRound();
                break;
            case "lobby.pause":
            case "lobby.resume":
                if (!ticker.PauseStart(request.Action == "lobby.pause"))
                    return new(HttpStatusCode.Conflict);
                break;
            case "lobby.delay":
                if (!int.TryParse(request.Target, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
                    || seconds is < 1 or > 3600 || !ticker.DelayStart(TimeSpan.FromSeconds(seconds)))
                    return new(HttpStatusCode.BadRequest);
                break;
            case "round.mode":
                if (!_portalModes.Contains(request.Target)
                    || !_prototypeManager.TryIndex<GamePresetPrototype>(request.Target, out var preset)
                    || !round.KabanCatalog(fresh: true).Any(o => o.Mode == preset.ID))
                    return new(HttpStatusCode.Conflict);
                round.SelectPortalPreset(preset, null);
                break;
            case "round.map":
                if (ticker.Preset is not {} next
                    || !round.KabanCatalog(fresh: true).Any(o => o.Mode == next.ID && o.Planet == request.Target))
                    return new(HttpStatusCode.Conflict);
                round.SelectPortalPreset(next, request.Target);
                break;
            case "vote.start":
                round.StartVoteSequence();
                break;
            case "vote.cancel":
                round.StopVoteSequence();
                break;
            case "server.restart":
                _portalUpdates.SchedulePortalRestart();
                break;
            case "server.maintenance":
                _config.SetCVar(CCVars.WhitelistEnabled, true);
                _portalMaintenance = true;
                break;
            case "server.open":
                _config.SetCVar(CCVars.WhitelistEnabled, false);
                _portalMaintenance = false;
                break;
            case "announcement.send":
                if (request.Data.Deserialize<PortalMessage>(PortalJson) is not {} message || !SendPortalMessage(message))
                    return new(HttpStatusCode.BadRequest);
                break;
            case "cvar.set":
                return ApplyPortalVariables(actor, request.Data.Deserialize<PortalChanges>(PortalJson), prepared);
            default:
                return new(HttpStatusCode.Forbidden);
        }

        return new(HttpStatusCode.OK);
    }

    internal sealed record PortalMessage(string Kind, string Title, string Text, string Sender, string Color, string Sound);

    internal static bool ValidPortalMessage(PortalMessage message)
    {
        if (message.Kind is not ("server" or "global" or "custom" or "motd")
            || message.Title is not { Length: <= 80 } || message.Title.Any(char.IsControl)
            || message.Sender is not { Length: <= 60 } || message.Sender.Any(char.IsControl)
            || message.Kind == "custom" && string.IsNullOrWhiteSpace(message.Sender)
            || message.Text is not { Length: <= 1000 }
            || message.Kind != "motd" && string.IsNullOrWhiteSpace(message.Text)
            || message.Text.Any(c => char.IsControl(c) && c != '\n')
            || message.Sound is not ("none" or "default")
            || message.Color is not { Length: 7 } || message.Color[0] != '#' || !message.Color.Skip(1).All(Uri.IsHexDigit))
            return false;

        if (message.Kind is "global" or "custom")
            return true; // ChatSystem escapes the text. The sender is escaped separately.

        // Only balanced, parameter-free style tags are allowed through the unescaped chat paths.
        var stack = new Stack<string>();
        var text = message.Text;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
                return false;
            if (text[i] != '[')
                continue;
            var end = text.IndexOf(']', i + 1);
            if (end < 0 || end - i > 8)
                return false;
            var tag = text[(i + 1)..end];
            if (tag is "bold" or "italic" && stack.Count < 8)
                stack.Push(tag);
            else if (!stack.TryPop(out var open) || tag != "/" + open)
                return false;
            i = end;
        }
        return stack.Count == 0;
    }

    private bool SendPortalMessage(PortalMessage message)
    {
        if (!ValidPortalMessage(message))
            return false;

        var color = Color.FromHex(message.Color);
        if (message.Kind is "global" or "custom")
        {
            var heading = message.Title == "" ? "" : message.Title + "\n";
            _entityManager.System<ChatSystem>().DispatchGlobalAnnouncement(heading + message.Text,
                message.Kind == "custom" ? FormattedMessage.EscapeText(message.Sender) : null,
                message.Sound == "default", colorOverride: color);
            return true;
        }

        var title = message.Title == "" ? "" : FormattedMessage.EscapeText(message.Title) + "\n";
        var body = title + message.Text;
        if (message.Kind == "motd")
            _config.SetCVar(CCVars.MOTD, body);
        else
            _portalChat.ChatMessageToAll(ChatChannel.Server, body,
                _loc.GetString("chat-manager-server-wrap-message", ("message", body)), EntityUid.Invalid,
                hideChat: false, recordReplay: true, colorOverride: color);
        return true;
    }
}
