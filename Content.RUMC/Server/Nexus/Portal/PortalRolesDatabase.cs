using System.Data;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    Task<AdminRank[]> GetPortalRanks(CancellationToken cancel);

    Task<HttpStatusCode> ApplyPortalRoles(NexusIdentity actor, NexusIdentity subject,
        AdminFlags before, AdminFlags after, int? rankId, string? rankVersion,
        Func<Task<bool>> liveCheck, Func<bool> pairAllowed, CancellationToken cancel);
}

public sealed partial class ServerDbManager
{
    public Task<AdminRank[]> GetPortalRanks(CancellationToken cancel) =>
        RunDbCommand(() => _db.GetPortalRanks(cancel));

    public Task<HttpStatusCode> ApplyPortalRoles(NexusIdentity actor, NexusIdentity subject,
        AdminFlags before, AdminFlags after, int? rankId, string? rankVersion,
        Func<Task<bool>> liveCheck, Func<bool> pairAllowed, CancellationToken cancel) =>
        RunDbCommand(() => _db.ApplyPortalRoles(actor, subject, before, after, rankId, rankVersion, liveCheck, pairAllowed, cancel));
}

internal static class PortalRolePolicy
{
    internal const AdminFlags Managed = AdminFlags.Adminhelp | AdminFlags.AdminWho |
        AdminFlags.Adminchat | AdminFlags.MentorHelp;

    internal static bool Direct(Admin? target, out AdminFlags flags)
    {
        flags = AdminFlags.None;
        if (target == null)
            return true;
        if (target.AdminRankId != null || target.AdminRank != null || target.Title != null
            || target.Deadminned || target.Suspended || target.Flags == null)
            return false;
        foreach (var row in target.Flags)
        {
            if (row.Negative || !AdminFlagsHelper.TryNameToFlag(row.Flag, out var bit)
                || (bit & Managed) != bit || (flags & bit) != 0)
                return false;
            flags |= bit;
        }
        return true;
    }

    internal static bool MayChange(AdminFlags actor, AdminFlags before, AdminFlags after) =>
        (actor & AdminFlags.Permissions) != 0 && ((before | after) & ~Managed) == 0 &&
        AdminFlagsHelper.CanGrant(actor, before | after);

    // Include all ranks, even those the actor cannot grant, and every individual exception.
    // Stable ordering avoids conflicts caused by the database's row order.
    internal static string Version(NexusIdentity actor, NexusIdentity subject, Admin? target, AdminRank[] ranks)
    {
        var snapshot = new
        {
            actor, subject,
            entry = target == null ? null : new
            {
                target.UserId, target.AdminRankId, target.Title, target.Deadminned, target.Suspended,
                flags = target.Flags.OrderBy(f => f.Id).Select(f => new { f.Id, f.Flag, f.Negative }),
            },
            ranks = ranks.OrderBy(r => r.Id).Select(r => new
            {
                r.Id, r.Name, flags = r.Flags.OrderBy(f => f.Id).Select(f => new { f.Id, f.Flag }),
            }),
        };
        return Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(snapshot)));
    }

    // A personal denial never makes a more powerful rank grantable by a less privileged actor.
    internal static bool RankAccess(Admin? target, AdminRank? next, out AdminFlags required)
    {
        required = AdminFlags.None;
        if (target is { Suspended: true } or { Deadminned: true } || target?.AdminRankId != target?.AdminRank?.Id)
            return false;
        foreach (var rank in new[] { target?.AdminRank, next })
        {
            if (rank == null)
                continue;
            if (rank.Id <= 0 || string.IsNullOrWhiteSpace(rank.Name) || rank.Flags == null)
                return false;
            var seen = AdminFlags.None;
            foreach (var row in rank.Flags)
            {
                if (!AdminFlagsHelper.TryNameToFlag(row.Flag, out var bit) || (seen & bit) != 0)
                    return false;
                seen |= bit;
            }
            required |= seen;
        }
        if (target == null)
            return true;
        var personal = AdminFlags.None;
        foreach (var row in target.Flags)
        {
            if (!AdminFlagsHelper.TryNameToFlag(row.Flag, out var bit) || (personal & bit) != 0)
                return false;
            personal |= bit;
            if (!row.Negative)
                required |= bit;
        }
        return true;
    }

    internal static bool MaySetRank(AdminFlags actor, AdminFlags required) =>
        (actor & AdminFlags.Permissions) != 0 && AdminFlagsHelper.CanGrant(actor, required);

    internal static Admin? WithRank(Guid userId, Admin? target, AdminRank? next) =>
        next == null && target?.Title == null && target?.Flags.Count is null or 0
            ? null
            : new Admin
            {
                UserId = userId, AdminRankId = next?.Id, AdminRank = next,
                Title = target?.Title, Flags = target?.Flags ?? [],
            };

    internal static AdminFlags Effective(Admin? target) =>
        target == null ? AdminFlags.None : AdminManager.GetStoredAdminFlags(target);
}

public abstract partial class ServerDbBase
{
    public async Task<AdminRank[]> GetPortalRanks(CancellationToken cancel)
    {
        await using var guard = await GetDb(cancel);
        return await guard.DbContext.AdminRank.AsNoTracking().Include(r => r.Flags).OrderBy(r => r.Id).ToArrayAsync(cancel);
    }

    // UpdateAdminAsync replaces the whole record. Change either checked direct flags or only the rank FK.
    public async Task<HttpStatusCode> ApplyPortalRoles(NexusIdentity actor, NexusIdentity subject,
        AdminFlags before, AdminFlags after, int? rankId, string? rankVersion,
        Func<Task<bool>> liveCheck, Func<bool> pairAllowed, CancellationToken cancel)
    {
        if (actor.PlayerId == subject.PlayerId || actor.DiscordId == subject.DiscordId || rankVersion == null && (rankId != null || before == after))
            return HttpStatusCode.Forbidden;

        await using var guard = await GetDb(cancel);
        var db = guard.DbContext;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancel);
            if (db is PostgresServerDbContext)
            {
                if (rankVersion != null)
                {
                    // Pin the reviewed catalogue, including new rows, before the first snapshot read.
                    await db.Database.ExecuteSqlRawAsync("LOCK TABLE admin_rank, admin_rank_flag IN SHARE MODE", cancel);
                }
                // Other in-game permission writers also update these rows. SQLite already holds the writer lock.
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT player_id FROM rmc_linked_accounts WHERE player_id IN ({actor.PlayerId}, {subject.PlayerId}) ORDER BY player_id FOR UPDATE", cancel);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT user_id FROM admin WHERE user_id IN ({actor.PlayerId}, {subject.PlayerId}) ORDER BY user_id FOR UPDATE", cancel);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT admin_id FROM admin_flag WHERE admin_id IN ({actor.PlayerId}, {subject.PlayerId}) ORDER BY admin_id, flag FOR UPDATE", cancel);
            }

            if (await NexusIdentityQuery.GetByDiscord(db, actor.DiscordId, cancel) != actor
                || await NexusIdentityQuery.GetByDiscord(db, subject.DiscordId, cancel) != subject)
                return HttpStatusCode.Conflict;
            var stored = await db.Admin.Include(a => a.Flags).Include(a => a.AdminRank).ThenInclude(r => r!.Flags)
                .AsSplitQuery().SingleOrDefaultAsync(a => a.UserId == actor.PlayerId, cancel);
            if (stored is not { Suspended: false, Deadminned: false })
                return HttpStatusCode.Forbidden;
            var actorFlags = AdminManager.GetStoredAdminFlags(stored);
            var target = await db.Admin.Include(a => a.Flags).Include(a => a.AdminRank).ThenInclude(r => r!.Flags)
                .AsSplitQuery().SingleOrDefaultAsync(a => a.UserId == subject.PlayerId, cancel);
            AdminFlags actual;
            AdminRank? next = null;
            if (rankVersion != null)
            {
                var ranks = await db.AdminRank.Include(r => r.Flags).ToArrayAsync(cancel);
                next = ranks.SingleOrDefault(r => r.Id == rankId);
                if (next?.Id != rankId || target?.AdminRankId == rankId
                    || rankVersion != PortalRolePolicy.Version(actor, subject, target, ranks))
                    return HttpStatusCode.Conflict;
                if (!PortalRolePolicy.RankAccess(target, next, out var required)
                    || !PortalRolePolicy.MaySetRank(actorFlags, required))
                    return HttpStatusCode.Forbidden;
                actual = PortalRolePolicy.Effective(target);
                if (after != PortalRolePolicy.Effective(PortalRolePolicy.WithRank(subject.PlayerId, target, next)))
                    return HttpStatusCode.Conflict;
            }
            else if (!PortalRolePolicy.Direct(target, out actual) || !PortalRolePolicy.MayChange(actorFlags, before, after))
                return HttpStatusCode.Forbidden;
            if (actual != before || !await liveCheck())
                return HttpStatusCode.Conflict;

            if (target == null)
                target = db.Admin.Add(new Admin { UserId = subject.PlayerId, Flags = [] }).Entity;
            if (rankVersion != null)
            {
                if (next == null && target.Flags.Count == 0 && target.Title == null)
                    db.Admin.Remove(target);
                else
                    target.AdminRank = next;
            }
            else if (after == AdminFlags.None)
                db.Admin.Remove(target);
            else
            {
                target.Flags.RemoveAll(f => (AdminFlagsHelper.NameToFlag(f.Flag) & after) == 0);
                foreach (var flag in AdminFlagsHelper.FlagsToNames(after & ~before))
                    target.Flags.Add(new AdminFlag { Flag = flag });
            }

            await db.SaveChangesAsync(cancel);
            // The operator may have withdrawn approval while the transaction was waiting on database locks.
            if (!pairAllowed())
                return HttpStatusCode.Forbidden;
            await transaction.CommitAsync(cancel);
            return HttpStatusCode.OK;
        }
        catch (Exception e) when (e is DbUpdateConcurrencyException ||
            (e.InnerException ?? e) is PostgresException { SqlState: "23505" or "40001" or "40P01" }
                or SqliteException { SqliteErrorCode: 5 or 6 or 19 })
        {
            return HttpStatusCode.Conflict;
        }
    }
}
