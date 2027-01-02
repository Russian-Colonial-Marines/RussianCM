using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RMC14.LinkAccount;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Database;
using Content.Shared.Administration;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private LinkAccountManager _portalLinks = default!;

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    private sealed class PortalLinkRequest
    {
        public required Guid Code { get; init; }
    }

    // The only actor is the authenticated portal session. Never accept a target Discord ID or SS14 UUID.
    private async Task PortalSelfLink(IStatusHandlerContext context, ulong discord, CancellationToken cancel)
    {
        if (context.Url.Query.Length != 0)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (context.RequestMethod == HttpMethod.Get)
        {
            await RespondPortalAccount(context, await _db.GetNexusIdentityByDiscord(discord, cancel), cancel);
            return;
        }

        var buffer = new byte[129];
        var length = await context.RequestBody.ReadAtLeastAsync(buffer, buffer.Length,
            throwOnEndOfStream: false, cancellationToken: cancel);
        if (length == buffer.Length
            || JsonSerializer.Deserialize<PortalLinkRequest>(buffer.AsSpan(0, length), PortalJson) is not {} request
            || request.Code == Guid.Empty)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        cancel.ThrowIfCancellationRequested();
        // Same transaction, row lock, expiry and unique constraints as the game's Discord modal.
        // The older LinkDiscordAccountByCode API can detach an existing owner.
        var result = await _db.CompleteDiscordLink(request.Code, discord, DateTime.UtcNow);
        if (result.Status is not (RMCDiscordLinkStatus.Success or RMCDiscordLinkStatus.AlreadyLinked))
        {
            await context.RespondErrorAsync(result.Status == RMCDiscordLinkStatus.Conflict
                ? HttpStatusCode.Conflict
                : HttpStatusCode.BadRequest);
            return;
        }

        try
        {
            await RunOnMainThread(() => _portalLinks.RefreshPatron(new NetUserId(result.Player), cancel));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The link already committed. A disconnected client will resync on its next login.
            _sawmill.Warning($"Portal link refresh failed ({e.GetType().Name})");
        }
        await RespondPortalAccount(context, new NexusIdentity(result.Player, discord), cancel);
    }

    private async Task RespondPortalAccount(IStatusHandlerContext context, NexusIdentity? link, CancellationToken cancel,
        PortalStaffRoles? roles = null)
    {
        string? name = null;
        string[] flags = [];
        if (link != null)
        {
            var user = new NetUserId(link.PlayerId);
            var staff = await ResolveNexusStaffAsync(user, AdminFlags.None, cancel);
            name = staff?.Name ?? (await _db.GetPlayerRecordByUserId(user, cancel))?.LastSeenUserName;
            flags = AdminFlagsHelper.FlagsToNames(staff?.Data.Flags ?? AdminFlags.None);
            if (await _db.GetNexusIdentityByDiscord(link.DiscordId, cancel) != link)
            {
                await context.RespondErrorAsync(HttpStatusCode.Conflict);
                return;
            }
        }

        if (roles == null)
            await context.RespondJsonAsync(new { account = link?.PlayerId, name, flags });
        else
            await context.RespondJsonAsync(new
            {
                account = link?.PlayerId, name, flags, instance = _nexusInstance,
                grantable = roles.Grantable, rank = roles.Rank, rankId = roles.RankId,
                ranks = roles.Ranks.Select(r => new
                {
                    id = r.Id, name = r.Name, flags = r.Flags.Select(f => f.Flag).Order(StringComparer.Ordinal).ToArray(),
                }).ToArray(),
                rankVersion = roles.RankVersion, canClearRank = roles.CanClearRank, manualReview = roles.ManualReview,
            });
    }
}
