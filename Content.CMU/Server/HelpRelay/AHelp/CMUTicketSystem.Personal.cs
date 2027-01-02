using System.Linq;
using Content.Server._RuMC14.Nexus;
using Content.Server.Administration.Managers;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Damage.Systems;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    [Dependency] private readonly GameTicker _contextTicker = default!;
    [Dependency] private readonly SharedJobSystem _contextJobs = default!;
    [Dependency] private readonly SharedMindSystem _contextMinds = default!;
    [Dependency] private readonly MobStateSystem _contextStates = default!;
    [Dependency] private readonly SquadSystem _contextSquads = default!;
    [Dependency] private readonly SharedTransformSystem _contextTransforms = default!;

    // Store only a short tail for controlled characters. Resolve names when opening a ticket,
    // so ordinary damage events don't format strings or retain deleted entities' names.
    private readonly Dictionary<NetUserId, Queue<Hit>> _recentHits = new();
    private readonly record struct Hit(TimeSpan At, float Damage, EntityUid? Origin, EntityUid? Tool);

    partial void InitializePlayerTickets()
        => SubscribeLocalEvent<ActorComponent, DamageChangedEvent>(OnPlayerDamage);

    private void OnPlayerDamage(Entity<ActorComponent> actor, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.DamageDelta is not { } delta)
            return;

        var player = actor.Comp.PlayerSession.UserId;
        if (!_recentHits.TryGetValue(player, out var hits))
            _recentHits[player] = hits = new Queue<Hit>(5);
        if (hits.Count == 5)
            hits.Dequeue();
        hits.Enqueue(new Hit(_contextTicker.RoundDuration(), delta.GetTotal().Float(), args.Origin, args.Tool));
    }

    private string DescribeHit(Hit hit)
    {
        var source = TryComp(hit.Origin, out MetaDataComponent? origin) ? origin.EntityName : "—";
        var tool = TryComp(hit.Tool, out MetaDataComponent? item) ? $" ({item.EntityName})" : "";
        return $"{hit.At:hh\\:mm\\:ss}  +{hit.Damage:0.##} · {source}{tool}";
    }

    partial void CaptureTicketContext(ref CMUTicketInfo ticket)
    {
        var elapsed = _contextTicker.RoundDuration();
        var incident = elapsed - TimeSpan.FromMinutes(ticket.MinutesAgo);
        var damage = _recentHits.TryGetValue(ticket.Player, out var hits)
            ? hits.Select(DescribeHit).ToArray() : Array.Empty<string>();
        var character = "—";
        var job = "—";
        var squad = "—";
        var faction = "—";
        var position = "—";
        var condition = "—";
        _contextMinds.TryGetMind(ticket.Player, out var mindId, out var mind);
        if (_contextJobs.MindTryGetJobName(mindId, out var role))
            job = role;

        // A ghost may be looking at a different incident. Use their owned body when it still exists.
        _playerManager.TryGetSessionById(ticket.Player, out var session);
        var body = mind?.OwnedEntity is { } owned && Exists(owned) ? owned : session?.AttachedEntity;
        if (body is { } uid && Exists(uid))
        {
            character = Name(uid);
            squad = _contextSquads.GetSquadName(uid) ?? squad;
            if (TryComp(uid, out MarineComponent? marine) && marine.Faction != null)
                faction = marine.Faction;
            else if (TryComp(uid, out NpcFactionMemberComponent? npc) && npc.Factions.Count != 0)
                faction = string.Join(", ", npc.Factions);
            if (HasComp<MobStateComponent>(uid))
            {
                condition = Loc.GetString(_contextStates.IsDead(uid) ? "cmu-ahelp-body-dead" :
                    _contextStates.IsCritical(uid) ? "cmu-ahelp-body-critical" : "cmu-ahelp-body-alive");
            }

            var transform = Transform(uid);
            var map = _contextTransforms.GetMapCoordinates(uid, transform);
            if (transform.GridUid is { } grid && Exists(grid))
            {
                var local = _contextTransforms.ToCoordinates(grid, map);
                position = $"{Name(grid)} ({local.X:F0}, {local.Y:F0})";
            }
            else
                position = $"{map.MapId} ({map.X:F0}, {map.Y:F0})";
        }

        ticket = ticket with
        {
            Context = new AHelpContext(character, job, squad, faction, position, condition, damage,
                _contextTicker.RoundId, elapsed, incident < TimeSpan.Zero ? TimeSpan.Zero : incident),
        };
    }

    private bool CanViewContext(ICommonSession session)
        => ((AdminManager) _adminManager).CMUGetAhelpAdminData(session)?.HasFlag(AdminFlags.Logs) == true;

    private static CMUPersonalTicket Personal(CMUTicketInfo ticket)
        => new(ticket.Id, ticket.Status, ticket.WaitingForPlayer, ticket.CloseReason,
            ticket.ClosedAt?.ToUniversalTime().AddMinutes(CMUTicketLimits.ReopenMinutes),
            ticket.Status == CMUTicketStatus.Closed ? ticket.Revision : 0, ticket.Outcome);

    // The rendered staff line can contain real staff names and privileged quick-info links.
    // Use the original plain body exclusively, with a separate, anonymous acknowledgement.
    public CMUPersonalTicketEvent BuildPersonalHistory(NetUserId player)
    {
        var lines = new List<CMUPersonalLine>();
        foreach (var entry in GetHistory(player))
        {
            if (entry.AdminOnly || entry.TrueSender == SharedBwoinkSystem.SystemUserId)
                continue;
            var body = entry.PlayerVisibleText;
            if (NexusTicketJournal.IsAcknowledgement(player, entry))
                body = Loc.GetString("cmu-ahelp-ticket-acknowledge-text");
            if (body != null)
                lines.Add(new CMUPersonalLine(entry.SentAt, entry.TrueSender == player, body));
        }

        return new CMUPersonalTicketEvent(GetTicket(player) is { } ticket ? Personal(ticket) : null, lines.ToArray());
    }

    private void SendPersonalHistory(ICommonSession session)
        => RaiseNetworkEvent(BuildPersonalHistory(session.UserId), session.Channel);

    partial void UpdatePlayerTicket(CMUTicketInfo ticket)
    {
        if (_playerManager.TryGetSessionById(ticket.Player, out var session) && !IsTicketAdmin(session))
            RaiseNetworkEvent(new CMUPersonalTicketEvent(Personal(ticket)), session.Channel);
    }

    partial void ResetPlayerTickets()
    {
        _recentHits.Clear();
        foreach (var session in _playerManager.Sessions)
        {
            if (!IsTicketAdmin(session))
                RaiseNetworkEvent(new CMUPersonalTicketEvent(null, []), session.Channel);
        }
    }
}
