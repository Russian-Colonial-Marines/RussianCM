using System;
using System.Linq;
using System.Threading.Tasks;
using Content.Server._RuMC14.Kaban;
using Content.Server.Database;
using Content.Shared._RuMC14.Kaban;
using Microsoft.EntityFrameworkCore;

namespace Content.IntegrationTests._RuMC14.Kaban;

// CMU14: use the same disposable SQLite and PostgreSQL fixtures as the purchase tests.
public sealed partial class KabanEconomyTests
{
    private KabanPolicy Reviewer => Policy(_manager, manager: true);

    private KabanRequest RecoveryRequest(KabanRequest buy, string status, KabanAction action = KabanAction.RefundPurchase)
        => new()
        {
            Action = action, Target = _user, Item = buy.Operation, Product = buy.Product, Amount = buy.Amount,
            Category = status, Confirmed = true, Text = "Verified the original purchase.",
        };

    private async Task<KabanState> Management(KabanPolicy policy, DateTime? now = null)
    {
        await using var db = Open();
        var view = new KabanState { Viewer = policy.Actor, Manager = policy.Manager, Senior = policy.Senior };
        await KabanEconomy.LoadManagement(db, policy, view, (now ?? Now).Ticks);
        return view;
    }

    private async Task AssertUserLedger(long balance, int entries)
    {
        await using var db = Open();
        var wallet = await db.Set<KabanWallet>().SingleAsync(w => w.UserId == _user);
        Assert.That(wallet.Balance, Is.EqualTo(balance));
        Assert.That(wallet.Earned, Is.EqualTo(1000));
        Assert.That(await db.Set<KabanLedger>().CountAsync(l => l.UserId == _user), Is.EqualTo(entries));
    }

    private static KabanRequest VoicePurchase()
    {
        var buy = Buy("voice", 600);
        buy.Category = "consented_voice";
        buy.Text = "Permission document approved by the original voice owner.";
        return buy;
    }

    [Test]
    public async Task RefundRequiresManagerConfirmationReasonAndExactReceipt()
    {
        var buy = VoicePurchase();
        await Execute(buy);
        var refund = RecoveryRequest(buy, "pending");
        Assert.ThrowsAsync<KabanDenied>(() => Execute(refund));
        foreach (var change in new Action<KabanRequest>[]
        {
            r => r.Confirmed = false,
            r => r.Text = "  ab  ",
            r => r.Text = "line\nbreak",
            r => r.Text = new string('x', 301),
            r => r.Target = _senior,
            r => r.Item = Guid.NewGuid(),
            r => r.Product = "discord",
            r => r.Amount++,
            r => r.Category = "active",
        })
        {
            var forged = RecoveryRequest(buy, "pending");
            change(forged);
            Assert.ThrowsAsync<KabanDenied>(() => Execute(forged, Reviewer));
        }

        await AssertUserLedger(400, 1);
        await using var db = Open();
        Assert.That(await db.Set<KabanOperation>().CountAsync(), Is.EqualTo(1));
        Assert.That(await db.Set<KabanAudit>().CountAsync(), Is.EqualTo(1));
        Assert.That((await db.Set<KabanVoice>().SingleAsync()).Status, Is.EqualTo("pending"));

        // An operator changing the catalogue cannot change how much the original buyer gets back.
        await Execute(new KabanRequest
        {
            Action = KabanAction.SetProduct, Product = "voice", Amount = 900, Confirmed = true,
        }, Policy(_senior, senior: true));
        await Execute(refund, Reviewer);
        await AssertUserLedger(1000, 2);
        var audit = await db.Set<KabanAudit>().SingleAsync(a => a.Operation == refund.Operation);
        Assert.That(audit.Actor, Is.EqualTo(_manager));
        Assert.That(audit.Target, Is.EqualTo(_user));
        Assert.That(audit.Detail, Does.Contain(refund.Text).And.Contain(buy.Operation.ToString()));
    }

    [Test]
    public async Task OldVoiceCardCannotApproveOrRefundAnIdenticalReplacement()
    {
        var first = VoicePurchase();
        await Execute(first);
        var refund = RecoveryRequest(first, "pending");
        await Execute(refund, Reviewer);
        var replacement = VoicePurchase();
        await Execute(replacement);
        await Execute(refund, Reviewer);
        var approve = new KabanRequest
        {
            Action = KabanAction.ApproveVoice, Target = _user, Item = first.Operation, Text = first.Category, Confirmed = true,
        };
        Assert.ThrowsAsync<KabanDenied>(() => Execute(approve, Reviewer));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(first, "pending"), Reviewer));
        var staleRejection = RecoveryRequest(first, "pending", KabanAction.RejectPrivilege);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(staleRejection, Reviewer));
        approve.Item = replacement.Operation;
        await Execute(approve, Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(replacement, "active"), Reviewer));
        await AssertUserLedger(400, 3);
    }

    [Test]
    public async Task DecliningAGrantedVoiceCannotCreateCurrency()
    {
        var grant = new KabanRequest
        {
            Action = KabanAction.GrantVoice, Target = _user, Category = "special_voice",
            Text = "Written consent from the original voice owner.", Confirmed = true,
        };
        await Execute(grant, Policy(_senior, senior: true));
        var refund = RecoveryRequest(grant, "pending");
        refund.Product = "voice";
        await Execute(refund, Reviewer);
        await Execute(refund, Reviewer);
        await using var db = Open();
        Assert.That((await db.Set<KabanVoice>().SingleAsync()).Status, Is.EqualTo("rejected"));
        Assert.That(await db.Set<KabanLedger>().AnyAsync(l => l.Delta != 0), Is.False);
        Assert.That((await db.Set<KabanWallet>().SingleAsync()).Balance, Is.EqualTo(1000));
        Assert.That(await db.Set<KabanAudit>().CountAsync(a => a.Operation == refund.Operation), Is.EqualTo(1));
    }

    [Test]
    public async Task CompetingPackRefundsAndConcurrentReplaysCreditOnce()
    {
        var buy = Buy("pack3", 165);
        await Execute(buy);
        var first = RecoveryRequest(buy, "available");
        var second = RecoveryRequest(buy, "available");
        var senior = Policy(_senior, senior: true);
        async Task<bool> TryRefund(KabanRequest request, KabanPolicy policy)
        {
            try { await Execute(request, policy); return true; }
            catch (KabanDenied) { return false; }
        }
        var results = await Task.WhenAll(Task.Run(() => TryRefund(first, Reviewer)),
            Task.Run(() => TryRefund(second, senior)));
        Assert.That(results.Count(ok => ok), Is.EqualTo(1));
        var (winner, actor) = results[0] ? (first, Reviewer) : (second, senior);
        await Task.WhenAll(Task.Run(() => Execute(winner, actor)), Task.Run(() => Execute(winner, actor)));
        winner.Text = "Different reason with the same operation";
        Assert.ThrowsAsync<KabanDenied>(() => Execute(winner, actor));
        await AssertUserLedger(1000, 2);
        await using var db = Open();
        var tokens = await db.Set<KabanToken>().ToArrayAsync();
        Assert.That(tokens.Length, Is.EqualTo(3));
        Assert.That(tokens.All(t => t.Status == "refunded"), Is.True);
        Assert.That(await db.Set<KabanOperation>().CountAsync(), Is.EqualTo(2));
        Assert.That(await db.Set<KabanAudit>().CountAsync(a => a.Operation == winner.Operation), Is.EqualTo(1));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(new KabanRequest
            { Action = KabanAction.Arm, Item = tokens[0].Id, Jobs = ["rifleman"] }));
    }

    [Test]
    public async Task APartialReservedSpentOrExpiredPackCannotBeRefunded()
    {
        var buy = Buy("pack3", 165);
        await Execute(buy);
        var refund = RecoveryRequest(buy, "available");
        Assert.ThrowsAsync<KabanDenied>(() => Execute(refund, Reviewer, Now.AddDays(46)));
        await using var db = Open();
        var id = await db.Set<KabanToken>().Select(t => t.Id).FirstAsync();
        var arm = new KabanRequest { Action = KabanAction.Arm, Item = id, Jobs = ["rifleman"] };
        await Execute(arm);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(refund, Reviewer));
        await Settle(arm.Operation, true, "rifleman");
        Assert.ThrowsAsync<KabanDenied>(() => Execute(refund, Reviewer));

        var incomplete = Buy("pack3", 165);
        await Execute(incomplete);
        var missing = await db.Set<KabanToken>().FirstAsync(t => t.PurchaseId == incomplete.Operation);
        db.Remove(missing);
        await db.SaveChangesAsync();
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(incomplete, "available"), Reviewer));
        Assert.That(await db.Set<KabanToken>().AnyAsync(t => t.Status == "refunded"), Is.False);
        await AssertUserLedger(670, 2);
    }

    [Test]
    public async Task OnlyTheOwnerCanCancelDirectlyAndOnlyQueuedRoundsCanBeRefunded()
    {
        var first = ForceBuy();
        await Execute(first, ForcePolicy());
        var cancel = new KabanRequest { Action = KabanAction.CancelRequest, Item = first.Operation };
        Assert.ThrowsAsync<KabanDenied>(() => Execute(cancel, Reviewer));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(cancel, Policy(_senior)));
        var refund = RecoveryRequest(first, "queued");
        await Execute(refund, Reviewer);
        await Execute(refund, Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(cancel));
        await AssertUserLedger(1000, 2);

        var second = ForceBuy();
        await Execute(second, ForcePolicy());
        var claimed = await ClaimForce();
        Assert.That(claimed!.Id, Is.EqualTo(second.Operation));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(second, "queued"), Reviewer));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(second, "applying"), Reviewer));
        await FinishForce(claimed, true);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(second, "completed"), Reviewer));
        await AssertUserLedger(650, 3);
    }

    private KabanRequest ApproveRole(KabanRequest buy)
        => new() { Action = KabanAction.ApproveDiscord, Target = _user, Item = buy.Operation, Confirmed = true };

    private async Task<KabanRequest> PurchaseRole(bool approve = true)
    {
        await LinkDiscord(await DiscordCode());
        var buy = Buy("discord", 300);
        buy.Text = "Space Boars";
        buy.Category = "12ab34";
        await Execute(buy);
        if (approve)
            await Execute(ApproveRole(buy), Reviewer);
        return buy;
    }

    private async Task<KabanDiscordRole?> ClaimRole(string lease, DateTime? now = null)
    {
        await using var db = Open();
        return await KabanEconomy.ClaimDiscord(db, lease, (now ?? Now).Ticks);
    }

    private async Task<bool> FailRole(KabanDiscordRole attempt, bool uncertain, DateTime? now = null)
    {
        await using var db = Open();
        return await KabanEconomy.FailDiscord(db, _user, attempt.Delivery, attempt.Lease,
            "timeout", uncertain, (now ?? Now).Ticks);
    }

    private async Task<bool> RecordRole(KabanDiscordRole attempt, bool complete, string id = "777", DateTime? now = null)
    {
        await using var db = Open();
        return await KabanEconomy.RecordDiscord(db, _user, attempt.Delivery, attempt.Lease,
            id, complete, (now ?? Now).Ticks);
    }

    [Test]
    public async Task ChangedDiscordLinkIsVisibleBeforeApprovalAndOfflinePurchaseCannotCharge()
    {
        var buy = await PurchaseRole(approve: false);
        var approve = ApproveRole(buy);
        approve.Confirmed = false;
        Assert.ThrowsAsync<KabanDenied>(() => Execute(approve, Reviewer));
        await using var db = Open();
        await db.RMCLinkedAccounts.ExecuteDeleteAsync();
        var attention = await Management(Reviewer with { CaseFilter = "attention" });
        Assert.That(attention.AttentionCount, Is.EqualTo(1));
        var pending = attention.Cases.Single();
        Assert.That(pending.Error, Is.EqualTo("link"));
        Assert.That(pending.CanRefund && !pending.CanApprove && !pending.CanRetry, Is.True);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(ApproveRole(buy), Reviewer));
        await Execute(RecoveryRequest(buy, "pending"), Reviewer with { Discord = false });
        await LinkDiscord(await DiscordCode());
        buy.Operation = Guid.NewGuid();
        Assert.ThrowsAsync<KabanDenied>(() => Execute(buy, Policy() with { DiscordReady = false }));
        await AssertUserLedger(1000, 2);
    }

    [Test]
    public async Task DiscordApprovalIsBoundToOneOrderAndApprovedOrdersCanStillBeWithdrawn()
    {
        var first = await PurchaseRole(approve: false);
        await Execute(RecoveryRequest(first, "pending"), Reviewer);
        var replacement = await PurchaseRole(approve: false);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(ApproveRole(first), Reviewer));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(ApproveRole(replacement), Reviewer with { DiscordReady = false }));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(first, "pending"), Reviewer));
        await Execute(ApproveRole(replacement), Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(replacement, "pending"), Reviewer));
        var rejectApproved = RecoveryRequest(replacement, "approved", KabanAction.RejectPrivilege);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(rejectApproved, Reviewer));
        await Execute(RecoveryRequest(replacement, "approved"), Reviewer);
        Assert.That(await ClaimRole("cancelled"), Is.Null);
        await AssertUserLedger(1000, 4);
    }

    [Test]
    public async Task FailedDiscordDeliveryRetriesOnceOnTheOriginalAccountWithoutASecondCharge()
    {
        var buy = await PurchaseRole();
        var claims = await Task.WhenAll(Task.Run(() => ClaimRole("worker-a")), Task.Run(() => ClaimRole("worker-b")));
        var first = claims.Single(c => c != null)!;
        Assert.That(first.Status, Is.EqualTo("delivering"));
        Assert.That(await FailRole(first, false), Is.True);
        Assert.That(await ClaimRole("automatic"), Is.Null);
        var retry = RecoveryRequest(buy, "failed", KabanAction.RetryDiscord);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(retry));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(retry, Reviewer with { DiscordReady = false }));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(retry, Reviewer with { Discord = false }));
        await using var db = Open();
        await db.RMCLinkedAccounts.ExecuteDeleteAsync();
        Assert.ThrowsAsync<KabanDenied>(() => Execute(retry, Reviewer));
        await LinkDiscord(await DiscordCode());
        await Execute(retry, Reviewer);
        await Execute(retry, Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "failed"), Reviewer));
        var second = (await ClaimRole("next-worker"))!;
        Assert.That(second.Delivery, Is.EqualTo(first.Delivery));
        Assert.That(second.Status, Is.EqualTo("delivering"));
        Assert.That(await FailRole(first, false), Is.False);
        Assert.That(await RecordRole(first, true), Is.False);
        Assert.That(await RecordRole(second, false), Is.True);
        Assert.That(await RecordRole(second, true, "999"), Is.False);
        Assert.That(await RecordRole(second, true), Is.True);
        Assert.That(await RecordRole(second, true), Is.False);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "active"), Reviewer));
        Assert.That((await db.Set<KabanDiscordRole>().SingleAsync()).Status, Is.EqualTo("active"));
        Assert.That(await db.Set<KabanAudit>().CountAsync(a => a.Action == "DiscordDelivered"), Is.EqualTo(1));
        Assert.That(await db.Set<KabanAudit>().CountAsync(a => a.Operation == retry.Operation), Is.EqualTo(1));
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task UncertainDiscordWritesStayProtectedEvenAfterASecondFailure()
    {
        var buy = await PurchaseRole();
        var first = (await ClaimRole("worker-a"))!;
        Assert.That(await RecordRole(first, false), Is.True);
        Assert.That(await FailRole(first, true), Is.True);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review"), Reviewer));
        await Execute(RecoveryRequest(buy, "review", KabanAction.RetryDiscord), Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "retry"), Reviewer));
        var second = (await ClaimRole("worker-b"))!;
        Assert.That(second.Status, Is.EqualTo("reconciling"));
        Assert.That(second.RoleId, Is.EqualTo("777"));
        Assert.That(await FailRole(second, false), Is.True);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review"), Reviewer));
        await Execute(RecoveryRequest(buy, "review", KabanAction.RetryDiscord), Reviewer);
        var third = (await ClaimRole("worker-c"))!;
        Assert.That(await RecordRole(third, true), Is.True);
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task ExpiredDiscordLeasesNeedExplicitReviewAndRejectLateWorkers()
    {
        var buy = await PurchaseRole();
        var attempt = (await ClaimRole("worker-a"))!;
        var time = Now;
        foreach (var status in new[] { "delivering", "reconciling" })
        {
            Assert.That(attempt.Status, Is.EqualTo(status));
            var retry = RecoveryRequest(buy, status, KabanAction.RetryDiscord);
            Assert.ThrowsAsync<KabanDenied>(() => Execute(retry, Reviewer, time));
            time = new DateTime(attempt.LeaseUntil, DateTimeKind.Utc);
            var overdue = await Management(Reviewer with { CaseFilter = "attention" }, time);
            Assert.That(overdue.Cases.Single().CanRetry, Is.True);
            Assert.That(overdue.Cases.Single().CanRefund, Is.False);
            Assert.That(await RecordRole(attempt, true, now: time), Is.False);
            Assert.That(await FailRole(attempt, false, time), Is.False);
            Assert.That(await ClaimRole("automatic", time), Is.Null);
            Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, status), Reviewer, time));
            await Execute(retry, Reviewer, time);
            attempt = (await ClaimRole("after-" + status, time))!;
        }
        Assert.That(await RecordRole(attempt, true, now: time), Is.True);
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task RefundingFailedRenameRestoresTheExistingRoleAndOnlyTheRenamePrice()
    {
        var original = await PurchaseRole();
        Assert.That(await RecordRole((await ClaimRole("create"))!, true), Is.True);
        var rename = Buy("rename", 50);
        rename.Text = "New Boars";
        rename.Category = "ffffff";
        await Execute(rename);
        await Execute(ApproveRole(rename), Reviewer);
        var attempt = (await ClaimRole("rename"))!;
        Assert.That(await FailRole(attempt, false), Is.True);
        await Execute(RecoveryRequest(rename, "failed"), Reviewer);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(original, "active"), Reviewer));
        await using var db = Open();
        var role = await db.Set<KabanDiscordRole>().SingleAsync();
        Assert.That(role.Status, Is.EqualTo("active"));
        Assert.That(role.RoleId, Is.EqualTo("777"));
        Assert.That(role.Name, Is.EqualTo(original.Text));
        Assert.That(role.Color, Is.EqualTo(original.Category));
        await AssertUserLedger(700, 3);
    }

    [Test]
    public async Task DiscordClaimAndApprovedRefundCannotBothSucceed()
    {
        var buy = await PurchaseRole();
        async Task<bool> TryRefund()
        {
            try { await Execute(RecoveryRequest(buy, "approved"), Reviewer); return true; }
            catch (KabanDenied) { return false; }
        }
        var claim = Task.Run(() => ClaimRole("worker"));
        var refund = Task.Run(TryRefund);
        await Task.WhenAll(claim, refund);
        var granted = await claim;
        Assert.That(await refund, Is.EqualTo(granted == null));
        if (granted != null)
            Assert.That(await RecordRole(granted, true), Is.True);
        await AssertUserLedger(granted == null ? 1000 : 700, granted == null ? 2 : 1);
    }

    [Test]
    public async Task DiscordLinkChangeDuringDeliveryCannotRedirectRetryOrReleaseMoney()
    {
        var buy = await PurchaseRole();
        var claim = (await ClaimRole("worker"))!;
        await using var db = Open();
        await db.RMCLinkedAccounts.ExecuteDeleteAsync();
        await LinkDiscord(await DiscordCode(), 67890);
        Assert.That(await RecordRole(claim, true), Is.False);
        var role = await db.Set<KabanDiscordRole>().SingleAsync();
        Assert.That(role.Status, Is.EqualTo("review"));
        Assert.That(role.DiscordId, Is.EqualTo("12345"));
        var card = (await Management(Reviewer)).Cases.Single();
        Assert.That(card.Attention, Is.True);
        Assert.That(card.CanRetry || card.CanRefund || card.CanApprove, Is.False);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review", KabanAction.RetryDiscord), Reviewer));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review"), Reviewer));
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task ManagementOnlyExposesPrivateCasesAndAuditToManagers()
    {
        var voice = VoicePurchase();
        await Execute(voice);
        await Execute(Adjust(int.MaxValue, _manager), Reviewer);
        var pack = Buy("pack3", 165);
        await Execute(pack, Policy(_manager));
        var player = await Management(Policy());
        Assert.That(player.Cases, Is.Empty);
        Assert.That(player.Audit, Is.Empty);
        Assert.That(player.Wallets, Is.Empty);
        Assert.That(player.Accounts, Is.Empty);
        Assert.That(player.Circulation, Is.Zero);
        Assert.That(player.OpenCount, Is.Zero);
        Assert.That(player.WalletCount, Is.Zero);
        Assert.ThrowsAsync<KabanDenied>(() => Management(Reviewer with { CaseOffset = -1 }));
        Assert.ThrowsAsync<KabanDenied>(() => Management(Reviewer with { CaseSearch = new string('x', 65) }));
        Assert.ThrowsAsync<KabanDenied>(() => Management(Reviewer with { CaseFilter = "invalid" }));

        var view = await Management(Reviewer);
        Assert.That(view.WalletCount, Is.EqualTo(2));
        Assert.That(view.Circulation, Is.EqualTo((long)int.MaxValue + 400 - 165));
        Assert.That(view.OpenCount, Is.EqualTo(1));
        var pending = view.Cases.Single();
        Assert.That(pending.Id, Is.EqualTo(voice.Operation));
        Assert.That(pending.UserId, Is.EqualTo(_user));
        Assert.That(pending.CanApprove && pending.CanRefund && !pending.CanRetry, Is.True);
        Assert.That(view.Accounts[_user], Is.EqualTo(UserName(_user)));
        Assert.That(view.Audit, Is.Not.Empty);
        Assert.That(view.Audit.Any(a => a.Description.Contains(voice.Text)), Is.False);
        Assert.That(view.Audit.Any(a => a.Description.Contains("\"TargetName\"")), Is.False);

        var refund = RecoveryRequest(voice, "pending");
        await Execute(refund, Reviewer);
        var after = await Management(Reviewer);
        Assert.That(after.OpenCount, Is.Zero);
        Assert.That(after.Circulation, Is.EqualTo(view.Circulation + voice.Amount));
        var entry = after.Audit.Single(a => a.Action == "RefundPurchase");
        Assert.That(entry.Actor, Is.EqualTo(_manager));
        Assert.That(entry.Target, Is.EqualTo(_user));
        Assert.That(entry.Purchase, Is.EqualTo(voice.Operation));
        Assert.That(entry.Product, Is.EqualTo(voice.Product));
        Assert.That(entry.Amount, Is.EqualTo(voice.Amount));
        Assert.That(entry.Description, Is.EqualTo(refund.Text));
    }

    [Test]
    public async Task ManagementCanFindOpenCasesByAccountOrReceiptAndFilterFailedDeliveries()
    {
        var voice = VoicePurchase();
        await Execute(voice);
        var discord = await PurchaseRole();
        Assert.That(await FailRole((await ClaimRole("worker"))!, false), Is.True);
        await Execute(Adjust(1000, _senior), Reviewer);
        var force = ForceBuy();
        await Execute(force, ForcePolicy(_senior));

        var all = await Management(Reviewer);
        Assert.That(all.OpenCount, Is.EqualTo(3));
        Assert.That(all.CaseCount, Is.EqualTo(3));
        Assert.That(all.AttentionCount, Is.EqualTo(1));
        Assert.That(all.Cases.First().Id, Is.EqualTo(discord.Operation));
        var failed = all.Audit.Single(a => a.Action == "DiscordFailed");
        Assert.That(failed.Amount, Is.Zero, "A delivery event must not reuse the original debit.");
        Assert.That(failed.Purchase, Is.EqualTo(discord.Operation));
        Assert.That(failed.Actor, Is.EqualTo(Guid.Empty));
        var attention = await Management(Reviewer with { CaseFilter = "attention" });
        Assert.That(attention.OpenCount, Is.EqualTo(all.OpenCount));
        Assert.That(attention.CaseCount, Is.EqualTo(all.AttentionCount));
        var failure = attention.Cases.Single(c => c.Id == discord.Operation);
        Assert.That(failure.Attention && failure.CanRetry && failure.CanRefund && !failure.CanApprove, Is.True);
        Assert.That(failure.Attempts, Is.EqualTo(1));
        Assert.That(failure.Error, Is.EqualTo("timeout"));
        var offline = await Management(Reviewer with { CaseFilter = "discord", DiscordReady = false });
        Assert.That(offline.Cases.Single().CanRetry, Is.False);
        var queues = await Management(Reviewer with { CaseFilter = "force" });
        Assert.That(queues.Cases.Single().Id, Is.EqualTo(force.Operation));
        Assert.That(queues.Cases.Single().CanRefund, Is.True);

        foreach (var query in new[] { "  kabanUSER  ", "bAnUs", _user.ToString() })
        {
            var found = await Management(Reviewer with { CaseSearch = query });
            Assert.That(found.Cases.Select(c => c.Id), Is.EquivalentTo(new[] { voice.Operation, discord.Operation }));
        }
        var receipt = await Management(Reviewer with { CaseSearch = discord.Operation.ToString() });
        Assert.That(receipt.Cases.Single().Id, Is.EqualTo(discord.Operation));
        var missing = await Management(Reviewer with { CaseFilter = "voice", CaseSearch = _senior.ToString() });
        Assert.That(missing.CaseCount, Is.Zero);
        Assert.That(missing.Cases, Is.Empty);
    }

    [Test]
    public async Task TokenCasesCountPurchasesAndPageWithoutSplittingPacksOrRepeatingTies()
    {
        await Execute(Adjust(2000), Reviewer);
        var pack = Buy("pack3", 165);
        await Execute(pack);
        for (var i = 0; i < KabanState.CasePageSize; i++)
            await Execute(Buy());

        var policy = Reviewer with { CaseFilter = "tokens" };
        var first = await Management(policy);
        var next = await Management(policy with { CaseOffset = KabanState.CasePageSize });
        Assert.That(first.CaseCount, Is.EqualTo(KabanState.CasePageSize + 1));
        Assert.That(first.Cases, Has.Count.EqualTo(KabanState.CasePageSize));
        Assert.That(next.CaseOffset, Is.EqualTo(KabanState.CasePageSize));
        Assert.That(next.Cases, Has.Count.EqualTo(1));
        var combined = first.Cases.Concat(next.Cases).ToArray();
        Assert.That(combined.Select(c => c.Id).Distinct().Count(), Is.EqualTo(first.CaseCount));
        Assert.That(combined.Single(c => c.Id == pack.Operation).Price, Is.EqualTo(pack.Amount));
        Assert.That(combined.All(c => c.CanRefund && !c.CanApprove && !c.CanRetry), Is.True);
        await Execute(RecoveryRequest(pack, "available"), Reviewer);
        var reduced = await Management(policy with { CaseOffset = KabanState.CasePageSize });
        Assert.That(reduced.CaseCount, Is.EqualTo(KabanState.CasePageSize));
        Assert.That(reduced.CaseOffset, Is.Zero);
        Assert.That(reduced.Cases.Any(c => c.Id == pack.Operation), Is.False);
    }

    [Test]
    public async Task DiscordCreateIntentIsUniqueEvenOnConcurrentCallsAndSurvivesManualRetry()
    {
        var buy = await PurchaseRole();
        var first = (await ClaimRole("first"))!;
        var intents = await Task.WhenAll(Task.Run(() => RecordRole(first, false, "")),
            Task.Run(() => RecordRole(first, false, "")));
        Assert.That(intents.Count(ok => ok), Is.EqualTo(1));
        Assert.That(await FailRole(first, false), Is.True);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review"), Reviewer));
        var later = Now.AddMinutes(3);
        await Execute(RecoveryRequest(buy, "review", KabanAction.RetryDiscord), Reviewer, later);
        var retry = (await ClaimRole("reconcile", later))!;
        Assert.That(retry.Status, Is.EqualTo("reconciling"));
        Assert.That(await RecordRole(retry, false, "", later), Is.False);
        // A role found by the marker can still be reconciled after the original POST response was lost.
        Assert.That(await RecordRole(retry, true, "777", later), Is.True);
        await using var db = Open();
        Assert.That(await db.Set<KabanAudit>().CountAsync(a =>
            a.Operation == buy.Operation && a.Action == "DiscordCreateIntent"), Is.EqualTo(1));
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task CrashedBeforeDiscordCreateAllowsExactlyOneReservationAfterLeaseExpiry()
    {
        var buy = await PurchaseRole();
        var first = (await ClaimRole("crashed"))!;
        var afterCrash = new DateTime(first.LeaseUntil + 1, DateTimeKind.Utc);
        await Execute(RecoveryRequest(buy, "delivering", KabanAction.RetryDiscord), Reviewer, afterCrash);
        var second = (await ClaimRole("first-retry", afterCrash))!;
        Assert.That(second.Status, Is.EqualTo("reconciling"));
        Assert.That(await RecordRole(second, false, "", afterCrash), Is.True);
        var later = new DateTime(second.LeaseUntil + 1, DateTimeKind.Utc);
        await Execute(RecoveryRequest(buy, "reconciling", KabanAction.RetryDiscord), Reviewer, later);
        var third = (await ClaimRole("second-retry", later))!;
        Assert.That(await RecordRole(third, false, "", later), Is.False);
        Assert.That(await FailRole(third, true, later), Is.True);
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "review"), Reviewer, later));
        await AssertUserLedger(700, 1);
    }

    [Test]
    public async Task LegacyDiscordLeaseWithoutCreateEvidenceNeverAuthorizesANewPost()
    {
        var buy = await PurchaseRole();
        await using var db = Open();
        await db.Set<KabanDiscordRole>().ExecuteUpdateAsync(s => s
            .SetProperty(r => r.Lease, "old-worker")
            .SetProperty(r => r.LeaseUntil, Now.Ticks - 1));
        Assert.ThrowsAsync<KabanDenied>(() => Execute(RecoveryRequest(buy, "approved"), Reviewer));
        var attempt = (await ClaimRole("legacy-recovery"))!;
        Assert.That(attempt.Status, Is.EqualTo("reconciling"));
        Assert.That(await RecordRole(attempt, false, ""), Is.False);
        Assert.That(await db.Set<KabanAudit>().AnyAsync(a => a.Action == "DiscordCreateIntent"), Is.False);
        await AssertUserLedger(700, 1);
    }
}
