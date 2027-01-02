using System.Globalization;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Database;
using Content.Shared.Administration;
using Robust.Server.ServerStatus;
using Robust.Shared.Enums;
using Robust.Shared.Network;
using DbRank = Content.Server.Database.AdminRank;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed record PortalRoleRequest(Guid Id, Guid Instance, string Subject, Guid Account,
        string[] Expected, string[] Add, string[] Remove,
        bool ChangeRank = false, int? RankId = null, string? RankVersion = null);

    private sealed record PortalStaffRoles(string? Rank, int? RankId, bool ManualReview,
        string[] Grantable, DbRank[] Ranks, string? RankVersion = null, bool CanClearRank = false);

    private Func<string?> _portalRoleSource = static () => null;

    internal void ConfigurePortalRoles(string? pairs) => ConfigurePortalRoleSource(() => pairs);
    internal void ConfigurePortalRoleSource(Func<string?> source) => _portalRoleSource = source;

    // Never cache permission to write. A missing file or any invalid row revokes the whole list.
    private bool PortalPairAllowed(ulong actor, ulong subject) => PortalPairAllowed(_portalRoleSource(), actor, subject);

    internal static bool PortalPairAllowed(string? pairs, ulong requestedActor, ulong requestedSubject)
    {
        if (pairs is not { Length: > 0 and <= 4096 })
            return false;
        var allowed = new HashSet<(ulong Actor, ulong Subject)>();
        foreach (var pair in pairs.Split(','))
        {
            if (pair.Split(':') is not [var a, var b] || !PortalSnowflake(a, out var actor)
                || !PortalSnowflake(b, out var subject) || actor == subject || !allowed.Add((actor, subject)))
                return false;
        }
        return allowed.Contains((requestedActor, requestedSubject));
    }

    private static bool PortalSnowflake(string? text, out ulong value) =>
        ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value)
        && text is { Length: >= 16 and <= 20 } && text[0] != '0' && text.All(char.IsAsciiDigit);

    private static bool PortalFlagList(string[]? names, out AdminFlags flags, bool rankSnapshot = false)
    {
        flags = AdminFlags.None;
        if (names == null || names.Length > (rankSnapshot ? 64 : 4))
            return false;
        foreach (var name in names)
        {
            if (name == null || !AdminFlagsHelper.TryNameToFlag(name, out var flag)
                || !rankSnapshot && (PortalRolePolicy.Managed & flag) != flag || (flags & flag) != 0)
                return false;
            flags |= flag;
        }
        return true;
    }

    private async Task<PortalStaffRoles> PortalGrantable(NexusIdentity actor, NexusStaffAccess access, NexusIdentity subject,
        CancellationToken cancel)
    {
        var stored = await _db.GetAdminDataForAsync(new NetUserId(subject.PlayerId), cancel);
        var direct = PortalRolePolicy.Direct(stored, out var current);
        var manual = !direct && (stored?.AdminRankId == null || stored.Title != null || stored.Flags.Count > 0);
        var readOnly = new PortalStaffRoles(stored?.AdminRank?.Name, stored?.AdminRankId, manual, [], []);
        var actorFlags = access.Data.Flags;
        if (!PortalRolePolicy.RankAccess(stored, null, out var required)
            || !PortalRolePolicy.MaySetRank(actorFlags, required)
            || !await RunOnMainThread(() => PortalSessionMatches(subject, PortalRolePolicy.Effective(stored))))
            return readOnly with { ManualReview = true };
        if (actor.PlayerId == subject.PlayerId || !PortalPairAllowed(actor.DiscordId, subject.DiscordId))
            return readOnly;
        var ranks = await _db.GetPortalRanks(cancel);
        var choices = ranks.Where(r => PortalRolePolicy.RankAccess(stored, r, out var flags)
            && PortalRolePolicy.MaySetRank(actorFlags, flags)).ToArray();
        if (!PortalPairAllowed(actor.DiscordId, subject.DiscordId))
            return readOnly;
        return readOnly with
        {
            Grantable = direct && PortalRolePolicy.MayChange(actorFlags, current, current)
                ? AdminFlagsHelper.FlagsToNames(actorFlags & PortalRolePolicy.Managed) : [],
            Ranks = choices,
            RankVersion = PortalRolePolicy.Version(actor, subject, stored, ranks),
            CanClearRank = stored?.AdminRankId != null,
        };
    }

    private bool PortalSessionMatches(NexusIdentity subject, AdminFlags expected)
    {
        if (!_playerManager.TryGetSessionById(new NetUserId(subject.PlayerId), out var session))
            return true;
        if (session.Status != SessionStatus.InGame)
            return false;
        var data = _portalAdmins.GetAdminData(session, includeDeAdmin: true);
        return data == null ? expected == AdminFlags.None : data.Active && !data.Stealth && data.Flags == expected;
    }

    private async Task PortalRoles(IStatusHandlerContext context, NexusIdentity actor, CancellationToken cancel)
    {
        var bytes = new byte[2049];
        var length = await context.RequestBody.ReadAtLeastAsync(bytes, bytes.Length, false, cancel);
        if (context.Url.Query.Length != 0 || length == bytes.Length
            || JsonSerializer.Deserialize<PortalRoleRequest>(bytes.AsSpan(0, length), PortalJson) is not {} request
            || request.Id == Guid.Empty || request.Account == Guid.Empty || request.Instance == Guid.Empty
            || !PortalSnowflake(request.Subject, out var discord)
            || !PortalFlagList(request.Expected, out var before, request.ChangeRank) || !PortalFlagList(request.Add, out var add)
            || !PortalFlagList(request.Remove, out var remove) || (add & remove) != 0
            || (request.ChangeRank
                ? (add | remove) != 0 || request.RankId is <= 0 || request.RankVersion is not { Length: 64 }
                    || !request.RankVersion.All(char.IsAsciiHexDigitLower)
                : (add | remove) == 0 || request.RankId != null || request.RankVersion != null))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var subject = new NexusIdentity(request.Account, discord);
        var after = before & ~remove | add;
        bool PairAllowed() => PortalPairAllowed(actor.DiscordId, discord);
        if (!PairAllowed() || actor.PlayerId == subject.PlayerId
            || await NexusStaffAsync(actor, AdminFlags.Permissions, cancel) is not {} access
            || !request.ChangeRank && !PortalRolePolicy.MayChange(access.Data.Flags, before, after))
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }
        if (request.Instance != _nexusInstance || (add & before) != 0 || (remove & before) != remove
            || await _db.GetNexusIdentityByDiscord(discord, cancel) != subject)
        {
            await context.RespondErrorAsync(HttpStatusCode.Conflict);
            return;
        }

        var required = before;
        string? afterVersion = null;
        if (request.ChangeRank)
        {
            var target = await _db.GetAdminDataForAsync(new NetUserId(subject.PlayerId), cancel);
            var ranks = await _db.GetPortalRanks(cancel);
            var selected = ranks.SingleOrDefault(r => r.Id == request.RankId);
            if (selected?.Id != request.RankId)
            {
                await context.RespondErrorAsync(HttpStatusCode.Conflict);
                return;
            }
            if (!PortalRolePolicy.RankAccess(target, selected, out required)
                || !PortalRolePolicy.MaySetRank(access.Data.Flags, required | before))
            {
                await context.RespondErrorAsync(HttpStatusCode.Forbidden);
                return;
            }
            var projected = PortalRolePolicy.WithRank(subject.PlayerId, target, selected);
            after = PortalRolePolicy.Effective(projected);
            afterVersion = PortalRolePolicy.Version(actor, subject, projected, ranks);
        }

        // All portal writes share one gate. Reserve the operation before mutation, including ambiguous failures.
        var digest = $"roles/{actor.DiscordId}/{actor.PlayerId:N}/" +
            Convert.ToHexString(SHA256.HashData(bytes.AsSpan(0, length)));
        var prior = await RunOnMainThread<PortalResponse?>(() =>
        {
            if (_portalOperations.TryGetValue(request.Id, out var entry))
                return entry.Digest == digest ? entry.Result : new(HttpStatusCode.Conflict);
            if (_portalOperations.Count >= 32768)
                return new(HttpStatusCode.TooManyRequests);
            _portalOperations.Add(request.Id, (digest, new(HttpStatusCode.Conflict)));
            return null;
        });

        if (prior == null)
        {
            // Inside the transaction recheck both session views without any nested DB calls.
            bool Current()
            {
                if (_playerManager.TryGetSessionById(access.UserId, out var online)
                    && (_portalAdmins.GetAdminData(online) is not {} active
                        || !(request.ChangeRank
                            ? PortalRolePolicy.MaySetRank(active.Flags, required | before)
                            : PortalRolePolicy.MayChange(active.Flags, before, after))))
                    return false;
                return PortalSessionMatches(subject, before);
            }
            var status = await RunOnMainThread<Task<HttpStatusCode>>(() =>
            {
                // The synchronous SQLite test manager must finish DB callbacks inline.
                var gameThread = Environment.CurrentManagedThreadId;
                Task<bool> Verify() => Environment.CurrentManagedThreadId == gameThread
                    ? Task.FromResult(Current()) : RunOnMainThread(Current).WaitAsync(cancel);
                return _db.ApplyPortalRoles(actor, subject, before, after,
                    request.RankId, request.RankVersion, Verify, PairAllowed, cancel);
            }).Unwrap();
            prior = new PortalResponse(status, RoleVersion: afterVersion);
            await RunOnMainThread(() =>
            {
                _portalOperations[request.Id] = (digest, prior);
                _sawmill.Info($"Portal {request.Id:N} actor={actor.PlayerId:N} action=staff.roles subject={subject.PlayerId:N} status={(int) status}");
                if (status == HttpStatusCode.OK
                    && _playerManager.TryGetSessionById(new NetUserId(subject.PlayerId), out var online))
                    _portalAdmins.ReloadAdmin(online);
            });
        }

        if (prior.Status != HttpStatusCode.OK)
        {
            await context.RespondErrorAsync(prior.Status);
            return;
        }

        // ReloadAdmin completes asynchronously. Confirm the effective live flags and read back durable state even on replay.
        for (var attempt = 0; attempt < 40 && !await RunOnMainThread(() => PortalSessionMatches(subject, after)); attempt++)
            await Task.Delay(50, cancel);
        var current = await _db.GetAdminDataForAsync(new NetUserId(subject.PlayerId), cancel);
        if ((request.ChangeRank
                ? prior.RoleVersion != afterVersion || current?.AdminRankId != request.RankId
                    || prior.RoleVersion != PortalRolePolicy.Version(actor, subject, current, await _db.GetPortalRanks(cancel))
                    || PortalRolePolicy.Effective(current) != after
                : !PortalRolePolicy.Direct(current, out var stored) || stored != after)
            || await _db.GetNexusIdentityByDiscord(discord, cancel) != subject
            || !await RunOnMainThread(() => PortalSessionMatches(subject, after)))
        {
            await context.RespondErrorAsync(HttpStatusCode.Conflict);
            return;
        }
        await context.RespondJsonAsync(new
        {
            id = request.Id, instance = _nexusInstance, account = subject.PlayerId,
            flags = AdminFlagsHelper.FlagsToNames(after),
            rankId = current?.AdminRankId, rank = current?.AdminRank?.Name
        });
    }
}
