using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._RuMC14.Kaban;
using Microsoft.EntityFrameworkCore;

namespace Content.Server._RuMC14.Kaban;

public static partial class KabanEconomy
{
    // Older servers could return an interrupted delivery to pending on a link change.
    // Its non-zero lease is evidence of an attempt, even before a role ID was recorded.
    private static bool CanRefundRole(KabanDiscordRole role, string product)
        => role.Status is "pending" or "approved" or "failed" && role.LeaseUntil == 0
            && (product == "rename" ? role.RoleId.Length > 0 && role.PreviousName.Length > 0 : role.RoleId.Length == 0);

    private static bool CanRetryRole(KabanDiscordRole role, long now)
        => role.Status is "failed" or "review"
            || role.Status is "delivering" or "reconciling" && role.LeaseUntil <= now
            || role.Status == "pending" && role.LeaseUntil > 0 && role.LeaseUntil <= now;

    private static async Task RequireDiscordLink(ServerDbContext db, KabanDiscordRole role)
    {
        Require(await DiscordLinkMatches(db, role), "cmu-kaban-link-changed");
    }

    // Called only inside Execute, under the same lock as purchases, claims, approvals and settlement.
    // The operator confirms a snapshot. All financial data comes from the immutable purchase.
    private static async Task<Guid> ResolvePurchase(ServerDbContext db, KabanPolicy policy, KabanRequest request, long now)
    {
        const string changed = "cmu-kaban-case-changed";
        Require(policy.Manager, "cmu-kaban-forbidden");
        Require(request.Confirmed, "cmu-kaban-confirm-required");
        Require(request.Text.Trim().Length is >= 3 and <= 300 && !request.Text.Any(char.IsControl),
            "cmu-kaban-resolution-reason");
        var purchase = await db.Set<KabanPurchase>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.Item);
        Require(purchase != null && purchase.UserId == request.Target && purchase.ProductId == request.Product
            && purchase.Price == request.Amount && purchase.Price >= 0, changed);
        var user = purchase.UserId;
        var product = purchase.ProductId;
        if (request.Action == KabanAction.RejectPrivilege)
            Require(request.Category == "pending" && product is "voice" or "discord" or "rename", changed);
        if (request.Action == KabanAction.RetryDiscord)
            Require(product is "discord" or "rename", changed);

        string reason;
        if (product is "discord" or "rename")
        {
            var role = await db.Set<KabanDiscordRole>().SingleOrDefaultAsync(r => r.UserId == user);
            Require(role != null && role.PurchaseId == purchase.Id && role.Delivery == purchase.Id
                && role.Status == request.Category, changed);
            if (request.Action == KabanAction.RetryDiscord)
            {
                Require(policy.Discord && policy.DiscordReady, "cmu-kaban-discord-offline");
                Require(CanRetryRole(role, now), changed);
                await RequireDiscordLink(db, role);
                // Never downgrade an uncertain attempt into a refundable approval on a retry.
                role.Status = role.Status == "failed" ? "approved" : "retry";
                role.Lease = "";
                role.LeaseUntil = 0;
                return user;
            }

            Require(CanRefundRole(role, product), "cmu-kaban-delivery-uncertain");
            role.Status = product == "rename" ? "active" : "rejected";
            role.Name = role.PreviousName;
            role.Color = role.PreviousColor;
            role.Lease = "";
            reason = "privilege-refund";
        }
        else if (product == "voice")
        {
            var voice = await db.Set<KabanVoice>().SingleOrDefaultAsync(v => v.UserId == user);
            Require(voice != null && voice.PurchaseId == purchase.Id && request.Category == "pending"
                && voice.Status == request.Category, changed);
            voice.Status = "rejected";
            reason = "privilege-refund";
        }
        else if (IsForcing(product))
        {
            var queue = await db.Set<KabanRoundRequest>().SingleOrDefaultAsync(q => q.Id == purchase.Id);
            Require(queue != null && queue.UserId == user && queue.ProductId == product && queue.Price == purchase.Price
                && request.Category == "queued" && queue.Status == "queued", changed);
            queue.Status = "refunded";
            reason = "force-refund";
        }
        else
        {
            Require(IsPriority(product) && request.Category == "available", changed);
            var tokens = await db.Set<KabanToken>().Where(t => t.PurchaseId == purchase.Id).ToListAsync();
            Require(tokens.Count == (product.StartsWith("pack", StringComparison.Ordinal) ? 3 : 1)
                && tokens.All(t => t.UserId == user && t.Status == "available"
                    && t.Reservation == Guid.Empty && t.Expires > now), changed);
            foreach (var token in tokens)
                token.Status = "refunded";
            reason = "token-refund";
        }

        await ChangeBalance(db, user, policy.Actor, purchase.Price, request.Operation, now, reason);
        return user;
    }
}
