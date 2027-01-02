using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._RuMC14.Kaban;
using Microsoft.EntityFrameworkCore;

namespace Content.Server._RuMC14.Kaban;

public static partial class KabanEconomy
{
    // Keep consent and internal delivery data out of ordinary inventory and the audit feed.
    // The operator sees one page of cases, but totals always cover the entire economy.
    public static async Task LoadManagement(ServerDbContext db, KabanPolicy policy, KabanState view, long now)
    {
        if (!policy.Manager)
            return;

        Require(policy.CaseFilter is "" or "attention" or "discord" or "voice" or "force" or "tokens"
            && policy.CaseSearch.Length <= 64 && policy.CaseOffset >= 0);
        view.CaseFilter = policy.CaseFilter;
        view.CaseSearch = policy.CaseSearch.Trim();
        view.DiscordReady = policy.Discord && policy.DiscordReady;
        var wallets = db.Set<KabanWallet>().AsNoTracking();
        view.WalletCount = await wallets.CountAsync();
        view.Circulation = await wallets.SumAsync(w => w.Balance);
        view.Wallets = await wallets.OrderByDescending(w => w.Balance).ThenBy(w => w.UserId)
            .Take(100).Select(w => new KabanWalletView(w.UserId, w.Balance, w.Earned)).ToListAsync();

        await LoadCases(db, policy, view, now);
        await LoadAudit(db, view);
        var accounts = view.Wallets.Select(w => w.UserId).Concat(view.Cases.Select(c => c.UserId))
            .Concat(view.Audit.Select(a => a.Actor)).Concat(view.Audit.Select(a => a.Target))
            .Append(policy.Actor).Where(id => id != Guid.Empty).Distinct().ToArray();
        view.Accounts = await db.Player.AsNoTracking().Where(p => accounts.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.LastSeenUserName);
    }

    private static async Task LoadCases(ServerDbContext db, KabanPolicy policy, KabanState view, long now)
    {
        var purchases = db.Set<KabanPurchase>().AsNoTracking();
        var voices = db.Set<KabanVoice>().AsNoTracking().Where(v => v.Status == "pending");
        var roles = db.Set<KabanDiscordRole>().AsNoTracking().Where(r => r.Status != "active" && r.Status != "rejected");
        var round = db.Set<KabanRoundRequest>().AsNoTracking().Where(r => r.Status == "queued" || r.Status == "applying");
        var open = voices.Select(v => v.PurchaseId).Concat(roles.Select(r => r.PurchaseId)).Concat(round.Select(q => q.Id));
        // Linked IDs are unsigned numbers while receipts retain the original snowflake as text.
        // Compare only open roles in memory to keep conversion identical on SQLite and PostgreSQL.
        var linkPairs = await (from role in roles
            join account in db.RMCLinkedAccounts on role.UserId equals account.PlayerId into links
            from link in links.DefaultIfEmpty()
            select new { role.PurchaseId, Expected = role.DiscordId, Current = (ulong?)link.DiscordId }).ToArrayAsync();
        var changedLinks = linkPairs.Where(pair => pair.Current?.ToString(System.Globalization.CultureInfo.InvariantCulture)
                != pair.Expected)
            .Select(pair => pair.PurchaseId).ToArray();
        var overdue = now - TimeSpan.TicksPerMinute * 10;
        var attention = from r in roles
            join p in purchases on r.PurchaseId equals p.Id
            where r.Status == "failed" || r.Status == "review" || changedLinks.Contains(p.Id)
                || (r.Status == "delivering" || r.Status == "reconciling") && r.LeaseUntil <= now
                || r.Status == "pending" && r.LeaseUntil > 0
                || (r.Status == "approved" || r.Status == "retry") && p.At <= overdue
            select p.Id;

        view.OpenCount = await open.CountAsync();
        view.AttentionCount = await attention.CountAsync();
        var ids = view.CaseFilter switch
        {
            "attention" => attention,
            "voice" => voices.Select(v => v.PurchaseId),
            "discord" => roles.Select(r => r.PurchaseId),
            "force" => round.Select(q => q.Id),
            "tokens" => RefundableTokens(db, now),
            _ => open,
        };
        var query = purchases.Where(p => ids.Contains(p.Id));
        if (view.CaseSearch.Length > 0)
        {
            if (Guid.TryParse(view.CaseSearch, out var id))
                query = query.Where(p => p.Id == id || p.UserId == id);
            else
            {
                var term = view.CaseSearch.ToUpperInvariant();
                var users = db.Player.Where(p => p.LastSeenUserName.ToUpper().Contains(term)).Select(p => p.UserId);
                query = query.Where(p => users.Contains(p.UserId));
            }
        }

        view.CaseCount = await query.CountAsync();
        const int size = KabanState.CasePageSize;
        view.CaseOffset = Math.Min(policy.CaseOffset / size, Math.Max(0, view.CaseCount - 1) / size) * size;
        if (view.CaseCount == 0)
            return;

        var page = await query.Select(p => new { Purchase = p, Attention = attention.Contains(p.Id) })
            .OrderByDescending(c => c.Attention).ThenBy(c => c.Purchase.At).ThenBy(c => c.Purchase.Id)
            .Skip(view.CaseOffset).Take(size).ToArrayAsync();
        var keys = page.Select(c => c.Purchase.Id).ToArray();
        var speakers = await voices.Where(v => keys.Contains(v.PurchaseId)).ToDictionaryAsync(v => v.PurchaseId);
        var discord = await roles.Where(r => keys.Contains(r.PurchaseId)).ToDictionaryAsync(r => r.PurchaseId);
        var queued = await round.Where(q => keys.Contains(q.Id)).ToDictionaryAsync(q => q.Id);
        var attempts = await db.Set<KabanAudit>().AsNoTracking()
            .Where(a => keys.Contains(a.Operation) && (a.Action == "DiscordAttempt" || a.Action == "DiscordFailed"))
            .Select(a => new { a.Operation, a.Action, a.Detail, a.At }).ToListAsync();
        foreach (var row in page)
        {
            var p = row.Purchase;
            if (speakers.TryGetValue(p.Id, out var voice))
                view.Cases.Add(new(p.Id, p.UserId, p.ProductId, p.Price, p.At, voice.Status,
                    voice.Speaker, voice.Consent, false, true, false, policy.Tts));
            else if (discord.TryGetValue(p.Id, out var role))
            {
                var history = attempts.Where(a => a.Operation == p.Id).ToArray();
                var linked = !changedLinks.Contains(p.Id);
                var lastError = !linked ? "link" : history.Where(a => a.Action == "DiscordFailed").OrderByDescending(a => a.At)
                    .Select(a => a.Detail).FirstOrDefault() ?? "";
                view.Cases.Add(new(p.Id, p.UserId, p.ProductId, p.Price, p.At, role.Status,
                    $"{role.Name} #{role.Color}", "", row.Attention, CanRefundRole(role, p.ProductId),
                    view.DiscordReady && linked && CanRetryRole(role, now),
                    view.DiscordReady && linked && role.Status == "pending" && role.LeaseUntil == 0,
                    history.Count(a => a.Action == "DiscordAttempt"), lastError, role.LeaseUntil));
            }
            else if (queued.TryGetValue(p.Id, out var request))
            {
                var payload = ForcePayload(request);
                var description = payload == null ? "" : string.Join(" · ", new[] { payload.Server, payload.Choice.Mode,
                    payload.Choice.Planet, payload.Choice.Govfor, payload.Choice.Opfor }.Where(s => s.Length > 0));
                view.Cases.Add(new(p.Id, p.UserId, p.ProductId, p.Price, p.At, request.Status,
                    description, "", false, request.Status == "queued", false, false));
            }
            else if (IsPriority(p.ProductId))
                view.Cases.Add(new(p.Id, p.UserId, p.ProductId, p.Price, p.At, "available", "", "", false, true, false, false));
        }
    }

    private static IQueryable<Guid> RefundableTokens(ServerDbContext db, long now)
        => from token in db.Set<KabanToken>()
           join p in db.Set<KabanPurchase>() on token.PurchaseId equals p.Id
           group token by new { p.Id, p.UserId, p.ProductId } into pack
           where pack.Count() == (pack.Key.ProductId.StartsWith("pack") ? 3 : 1)
               && pack.Count(t => t.Status == "available" && t.Expires > now && t.Reservation == Guid.Empty
                   && t.UserId == pack.Key.UserId) == pack.Count()
           select pack.Key.Id;

    private static async Task LoadAudit(ServerDbContext db, KabanState view)
    {
        var events = await db.Set<KabanAudit>().AsNoTracking().OrderByDescending(a => a.At)
            .ThenBy(a => a.Id).Take(100).ToListAsync();
        var operations = events.Select(a => a.Operation).Distinct().ToArray();
        var ledger = await db.Set<KabanLedger>().AsNoTracking().Where(l => operations.Contains(l.Id))
            .ToDictionaryAsync(l => l.Id);
        var receipts = await db.Set<KabanPurchase>().AsNoTracking().Where(p => operations.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id);

        foreach (var entry in events)
        {
            // System events share the original operation ID. Never attribute its debit to a later delivery.
            var system = entry.Actor == Guid.Empty;
            var delta = !system && ledger.TryGetValue(entry.Operation, out var l) ? l.Delta : 0;
            receipts.TryGetValue(entry.Operation, out var purchase);
            var product = purchase?.ProductId ?? "";
            var reference = purchase?.Id ?? Guid.Empty;
            var note = "";
            if (system)
            {
                if (entry.Action == "ForceReturned")
                    delta = purchase?.Price ?? 0;
                if (entry.Action is "DiscordFailed" or "ForceReturned" or "ForceCompleted")
                    note = entry.Detail;
            }
            else
            {
                try
                {
                    if (JsonSerializer.Deserialize<KabanRequest>(entry.Detail) is { } request)
                    {
                        if (entry.Action is "RefundPurchase" or "RejectPrivilege" or "RetryDiscord" or "CorrectBalance")
                            note = request.Text.Trim();
                        if (entry.Action is "RefundPurchase" or "RejectPrivilege" or "RetryDiscord"
                            or "ApproveVoice" or "ApproveDiscord" or "CancelRequest")
                            reference = request.Item;
                        if (entry.Action is "RefundPurchase" or "RetryDiscord" or "RejectPrivilege" or "SetProduct")
                            product = request.Product;
                    }
                }
                catch (JsonException)
                {
                    // Older audit formats may not be request JSON. Do not send the raw payload to the UI.
                }
            }

            view.Audit.Add(new(entry.Operation, entry.At, note, delta, Actor: entry.Actor,
                Target: entry.Target, Action: entry.Action, Purchase: reference, Product: product));
        }
    }
}
