using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Microsoft.EntityFrameworkCore;

namespace Content.Server._RuMC14.Kaban;

public static partial class KabanEconomy
{
    private const long DiscordLeaseTicks = 2 * TimeSpan.TicksPerMinute;
    private const string DiscordFreshAttempt = "v2:delivering";

    private static async Task LockDiscordQueue(ServerDbContext db)
        => Require(await db.Database.ExecuteSqlRawAsync(
            "UPDATE rucm_kaban_lock SET revision = revision + 1 WHERE kaban_lock_id = 1") == 1,
            "cmu-kaban-storage-unavailable");

    private static async Task<bool> DiscordLinkMatches(ServerDbContext db, KabanDiscordRole role)
    {
        var linked = await db.RMCLinkedAccounts.Where(a => a.PlayerId == role.UserId)
            .Select(a => a.DiscordId).SingleOrDefaultAsync();
        return linked != 0 && linked.ToString(CultureInfo.InvariantCulture) == role.DiscordId;
    }

    private static void AuditDiscord(ServerDbContext db, KabanDiscordRole role, string action, string detail, long now)
    {
        db.Add(new KabanAudit
        {
            Id = Guid.NewGuid(), Operation = role.Delivery, Actor = Guid.Empty, Target = role.UserId,
            Action = action, Detail = detail, At = now,
        });
    }

    private static void MarkDiscordFailure(ServerDbContext db, KabanDiscordRole role, string error,
        bool uncertain, long now)
    {
        // A later failure before a write cannot undo uncertainty inherited from a previous attempt.
        role.Status = uncertain || role.Status == "reconciling" ? "review" : "failed";
        role.Lease = "";
        role.LeaseUntil = 0;
        var reason = error is "link" or "hierarchy" or "name" or "member" or "missing" or "ambiguous"
            or "permissions" or "timeout" or "network" ? error : "unknown";
        AuditDiscord(db, role, "DiscordFailed", reason, now);
    }

    /// <summary>Expired workers may have changed Discord, so a manager must explicitly retry.</summary>
    public static async Task<KabanDiscordRole?> ClaimDiscord(ServerDbContext db, string lease, long now)
    {
        Require(!string.IsNullOrWhiteSpace(lease));
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockDiscordQueue(db);
        var role = await (from r in db.Set<KabanDiscordRole>()
            join purchase in db.Set<KabanPurchase>() on r.PurchaseId equals purchase.Id
            where (r.Status == "approved" || r.Status == "retry") && r.LeaseUntil <= now
            orderby purchase.At, r.UserId
            select r).FirstOrDefaultAsync();
        if (role == null)
            return null;

        // Older builds could put a previously leased delivery back through pending and approved on relinking.
        role.Status = role.Status == "retry" || role.LeaseUntil > 0 ? "reconciling" : "delivering";
        role.Lease = lease;
        role.LeaseUntil = checked(now + DiscordLeaseTicks);
        var fresh = role.Status == "delivering" && role.RoleId.Length == 0;
        AuditDiscord(db, role, "DiscordAttempt", fresh ? DiscordFreshAttempt : role.Status, now);
        var linked = await DiscordLinkMatches(db, role);
        if (!linked)
            MarkDiscordFailure(db, role, "link", false, now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return linked ? role : null;
    }

    private static Task<KabanDiscordRole?> LeasedDiscordRole(ServerDbContext db, Guid user, Guid delivery,
        string lease, long now)
        => db.Set<KabanDiscordRole>().SingleOrDefaultAsync(r =>
            r.UserId == user && r.Delivery == delivery && r.Lease == lease && r.LeaseUntil > now
            && (r.Status == "delivering" || r.Status == "reconciling"));

    private static Task<bool> HasDiscordCreateIntent(ServerDbContext db, KabanDiscordRole role)
        => db.Set<KabanAudit>().AnyAsync(a => a.Target == role.UserId && a.Operation == role.Delivery
            && a.Actor == Guid.Empty && a.Action == "DiscordCreateIntent");

    // Both workers and staff hold the same economic lock. A retry can recover a crash before this point
    // only if a known version logged the original claim and its entire lease has elapsed.
    private static async Task<bool> ReserveDiscordCreate(ServerDbContext db, KabanDiscordRole role, long now)
    {
        if (await HasDiscordCreateIntent(db, role))
            return false;
        var fresh = role.Status == "delivering";
        var started = role.LeaseUntil - DiscordLeaseTicks;
        var expiredBy = now - DiscordLeaseTicks;
        if (!await db.Set<KabanAudit>().AnyAsync(a => a.Target == role.UserId && a.Operation == role.Delivery
            && a.Actor == Guid.Empty && a.Action == "DiscordAttempt" && a.Detail == DiscordFreshAttempt
            && (fresh ? a.At == started : a.At <= expiredBy)))
            return false;

        // Commit before POST. An interrupted or uncertain POST permanently consumes the only create attempt.
        AuditDiscord(db, role, "DiscordCreateIntent", "v2", now);
        return true;
    }

    /// <summary>Check the lease and link before each write. An empty ID reserves the only create attempt.</summary>
    public static async Task<bool> RecordDiscord(ServerDbContext db, Guid user, Guid delivery,
        string lease, string roleId, bool complete, long now)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockDiscordQueue(db);
        var role = await LeasedDiscordRole(db, user, delivery, lease, now);
        if (role == null || role.RoleId.Length > 0 && role.RoleId != roleId
            || complete && string.IsNullOrWhiteSpace(roleId))
            return false;

        if (!await DiscordLinkMatches(db, role))
        {
            var uncertain = complete || roleId.Length > 0 || await HasDiscordCreateIntent(db, role);
            MarkDiscordFailure(db, role, "link", uncertain, now);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return false;
        }

        if (roleId.Length == 0 && !await ReserveDiscordCreate(db, role, now))
            return false;
        role.RoleId = roleId;
        if (complete)
        {
            role.Status = "active";
            role.Lease = "";
            role.LeaseUntil = 0;
            AuditDiscord(db, role, "DiscordDelivered", roleId, now);
        }
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    public static async Task<bool> FailDiscord(ServerDbContext db, Guid user, Guid delivery,
        string lease, string error, bool uncertain, long now)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockDiscordQueue(db);
        var role = await LeasedDiscordRole(db, user, delivery, lease, now);
        if (role == null)
            return false;
        // The commit may have succeeded even if the worker never saw its acknowledgement.
        MarkDiscordFailure(db, role, error, uncertain || await HasDiscordCreateIntent(db, role), now);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}
