using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Kaban;
using Content.Server.Database;
using Discord;

namespace Content.Server._RMC14.Discord;

// CMU14: reuse the connected Discord.Net bot. The economy never waits for Discord while spending KBK.
public sealed partial class RMCDiscordManager
{
    public bool KabanConnected => _client?.ConnectionState == ConnectionState.Connected;

    private sealed class KabanDeliveryFailure(string code) : Exception
    {
        public string Code { get; } = code;
    }

    private static string KabanFailureCode(Exception failure) => failure switch
    {
        KabanDeliveryFailure denied => denied.Code,
        OperationCanceledException or TimeoutException => "timeout",
        global::Discord.Net.HttpException { HttpCode: HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized }
            => "permissions",
        global::Discord.Net.HttpException { HttpCode: HttpStatusCode.NotFound } => "missing",
        global::Discord.Net.HttpException or global::Discord.Net.RateLimitedException or HttpRequestException => "network",
        _ => "unknown",
    };

    public async Task DeliverKabanRole(KabanDiscordRole request, ulong guildId, ulong boundaryId,
        IServerDbManager db, string lease)
    {
        var uncertain = request.Status == "reconciling";
        try
        {
            var client = _client;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_linkLifetime.Token);
            var remaining = request.LeaseUntil - DateTime.UtcNow.Ticks;
            if (remaining <= 0)
                return;
            timeout.CancelAfter(TimeSpan.FromTicks(Math.Min(remaining, 30 * TimeSpan.TicksPerSecond)));
            var options = new RequestOptions
            {
                CancelToken = timeout.Token, Timeout = 10000,
                // Retrying POST after a lost response could create a second role.
                RetryMode = RetryMode.AlwaysFail,
                AuditLogReason = $"RuCM KBK {request.UserId} {request.Delivery}",
            };

            async Task<bool> CheckLease(string knownId)
            {
                timeout.Token.ThrowIfCancellationRequested();
                if (!await db.KabanRecordDiscord(request.UserId, request.Delivery, lease, knownId,
                    false, DateTime.UtcNow.Ticks))
                    return false;
                timeout.Token.ThrowIfCancellationRequested();
                return DateTime.UtcNow.Ticks < request.LeaseUntil;
            }

            var guild = (IGuild) await client.Rest.GetGuildAsync(guildId, options);
            var roles = guild.Roles;
            var boundary = roles.SingleOrDefault(r => r.Id == boundaryId);
            var bot = await guild.GetCurrentUserAsync(CacheMode.AllowDownload, options);
            if (boundary == null || boundary.Id == guildId
                || !roles.Any(r => bot.RoleIds.Contains(r.Id) && r.Position > boundary.Position))
                throw new KabanDeliveryFailure("hierarchy");
            if (!bot.GuildPermissions.ManageRoles)
                throw new KabanDeliveryFailure("permissions");
            if (!KabanEconomy.ValidRoleName(request.Name)
                || !uint.TryParse(request.Color, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var color)
                || color > 0xFFFFFF
                || roles.Any(r => r.Id.ToString() != request.RoleId
                    && r.Name.Equals(request.Name, StringComparison.OrdinalIgnoreCase)))
                throw new KabanDeliveryFailure("name");
            if (!ulong.TryParse(request.DiscordId, out var member))
                throw new KabanDeliveryFailure("link");
            var user = await guild.GetUserAsync(member, CacheMode.AllowDownload, options);
            if (user == null)
                throw new KabanDeliveryFailure("member");

            IRole role;
            if (request.RoleId.Length > 0)
            {
                role = roles.SingleOrDefault(r => r.Id.ToString() == request.RoleId)
                    ?? throw new KabanDeliveryFailure("missing");
            }
            else
            {
                // A lost create response is recoverable only while the unique marker is still present.
                var marker = $"kbk-{request.UserId:N}";
                var placeholders = roles.Where(r => r.Name == marker).ToArray();
                if (placeholders.Length > 1 || placeholders.Length == 1 && !uncertain)
                    throw new KabanDeliveryFailure("ambiguous");
                if (placeholders.Length == 1)
                    role = placeholders[0];
                else
                {
                    // The transaction grants a single POST only with a durable pre-create audit trail.
                    if (!await CheckLease(""))
                        throw new KabanDeliveryFailure("missing");
                    uncertain = true;
                    role = await guild.CreateRoleAsync(marker, GuildPermissions.None,
                        isHoisted: false, isMentionable: false, options: options);
                }
            }

            var roleId = role.Id.ToString(CultureInfo.InvariantCulture);
            if (role.IsManaged || role.Id == guildId || role.Permissions.RawValue != 0)
                throw new KabanDeliveryFailure("permissions");
            if (role.Id == boundaryId || request.RoleId.Length > 0 && role.Position >= boundary.Position)
                throw new KabanDeliveryFailure("hierarchy");

            bool Matches(IRole current) => current.Name == request.Name && current.Color.RawValue == color
                && !current.IsHoisted && !current.IsMentionable;
            var assigned = user.RoleIds.Contains(role.Id);
            if (assigned && Matches(role))
            {
                // The gateway may have lost the response after Discord completed the original delivery.
                uncertain = true;
                await db.KabanRecordDiscord(request.UserId, request.Delivery, lease, roleId,
                    true, DateTime.UtcNow.Ticks);
                return;
            }

            // Persist the ID before any move or rename. Stop immediately if another worker owns this request.
            if (!await CheckLease(roleId))
                return;
            uncertain = true;
            try
            {
                role = await KabanDiscordRolePosition.PlaceBelowBoundary(
                    async () => (IGuild) await client.Rest.GetGuildAsync(guildId, options),
                    role.Id, boundaryId, options);
            }
            catch (InvalidOperationException)
            {
                throw new KabanDeliveryFailure("hierarchy");
            }
            if (!Matches(role))
            {
                if (!await CheckLease(roleId))
                    return;
                await role.ModifyAsync(p =>
                {
                    p.Name = request.Name;
                    p.Color = new global::Discord.Color(color);
                    p.Permissions = GuildPermissions.None;
                    p.Hoist = false;
                    p.Mentionable = false;
                }, options);
            }
            if (!assigned)
            {
                if (!await CheckLease(roleId))
                    return;
                await user.AddRoleAsync(role.Id, options);
            }
            await db.KabanRecordDiscord(request.UserId, request.Delivery, lease, roleId, true, DateTime.UtcNow.Ticks);
        }
        catch (Exception failure)
        {
            var reason = KabanFailureCode(failure);
            if (await db.KabanFailDiscord(request.UserId, request.Delivery, lease, reason,
                uncertain, DateTime.UtcNow.Ticks))
                _sawmill.Warning($"Kaban Discord delivery {request.Delivery} requires attention ({reason}).");
        }
    }
}
