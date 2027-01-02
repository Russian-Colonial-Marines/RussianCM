using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client._RuMC14.Kaban;
using Content.IntegrationTests._RuCM.Qualifications;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RuMC14.Kaban;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests._RuMC14.Kaban;

// CMU14: drive real controls on one headless client, capturing requests before they reach the network.
[TestFixture, NonParallelizable]
public sealed class KabanWindowTests : GameTest
{
    [Test]
    public async Task StoreAndAdminFormsRequireCurrentConsentAndPreservePendingOperations()
    {
        await Client.WaitAssertion(() =>
        {
            CheckStore();
            CheckManager();
            CheckResolutions();
            CheckHistory();
        });
    }

    private static void CheckHistory()
    {
        using var window = new KabanWindow(_ => Assert.Fail("Filtering local receipts must not send requests."));
        var debit = Guid.NewGuid();
        var credit = Guid.NewGuid();
        window.Update(new KabanState
        {
            Products = [new("priority3", 60, true, "")],
            Balance = 0,
            History =
            [
                new(debit, DateTime.UtcNow.Ticks, "purchase:priority3", -60, 0),
                new(credit, DateTime.UtcNow.AddHours(-1).Ticks, "manager-adjustment:[test] " +
                    string.Join(" ", Enumerable.Repeat("Development", 16)), 60, 60),
            ],
        });
        Click(window, "Nav-history");
        Click(window, "History-debit");
        Assert.That(Descendants(window).Any(c => c.Name == "Receipt-" + credit), Is.False);
        Click(window, "Receipt-" + debit);
        Click(window, "History-credit");
        Assert.That(Descendants(window).Any(c => c.Name == "Receipt-" + debit), Is.False);
        Click(window, "Receipt-" + credit);
        var line = Find<Control>(window, "Transaction-" + credit);
        var expand = Find<Button>(window, "Receipt-" + credit);
        Assert.That(expand.GlobalPixelPosition.X + expand.PixelSize.X,
            Is.LessThanOrEqualTo(line.GlobalPixelPosition.X + line.PixelSize.X + 1));
        Assert.That(expand.PixelSize.X, Is.GreaterThan(80));
    }

    private static void CheckStore()
    {
        var sent = new List<KabanRequest>();
        using var window = new KabanWindow(sent.Add);
        var view = new KabanState
        {
            Viewer = Guid.NewGuid(),
            Balance = 300,
            Products =
            [
                new("discord", 300, true, ""),
                new("voice", 600, true, ""),
                new("priority3", 60, false, "cmu-kaban-priorities-disabled"),
            ],
        };

        window.Update(view);
        Click(window, "ShopAffordable");
        Assert.That(Descendants(window).Where(c => c.Name?.StartsWith("Card-", StringComparison.Ordinal) == true)
            .Select(c => c.Name), Is.EquivalentTo(new[] { "Card-discord" }));

        Click(window, "Product-discord");
        Edit(window, "PurchaseText", "Bravo");
        Edit(window, "PurchaseCategory", "AABBCC");
        Click(window, "PurchaseConfirm");
        Assert.That(Find<Button>(window, "PurchaseSubmit").Disabled, Is.False);

        // Both replacements are valid. Only stale consent can block submission.
        Edit(window, "PurchaseText", "Delta");
        Assert.That(Find<CheckBox>(window, "PurchaseConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "PurchaseSubmit").Disabled, Is.True);
        Click(window, "PurchaseConfirm");
        Edit(window, "PurchaseCategory", "112233");
        Assert.That(Find<CheckBox>(window, "PurchaseConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "PurchaseSubmit").Disabled, Is.True);
        Click(window, "PurchaseConfirm");
        Click(window, "PurchaseSubmit");
        var operation = sent.Single().Operation;
        Assert.That(operation, Is.Not.EqualTo(Guid.Empty));

        view.Response = operation;
        view.Result = "cmu-kaban-busy";
        window.Update(view);
        Click(window, "PurchaseRetry");
        Assert.That(sent, Has.Count.EqualTo(2));
        foreach (var request in sent)
        {
            Assert.That(request.Operation, Is.EqualTo(operation));
            Assert.That(request.Action, Is.EqualTo(KabanAction.Purchase));
            Assert.That(request.Product, Is.EqualTo("discord"));
            Assert.That(request.Amount, Is.EqualTo(300));
            Assert.That(request.Text, Is.EqualTo("Delta"));
            Assert.That(request.Category, Is.EqualTo("112233"));
            Assert.That(request.Confirmed, Is.True);
        }

        view.Result = "cmu-kaban-ok";
        view.Balance = 0;
        window.Update(view);
        Assert.That(Descendants(window).Any(c => c.Name == "PurchaseRetry"), Is.False);
        Assert.That(sent, Has.Count.EqualTo(2));
    }

    private static void CheckManager()
    {
        var sent = new List<KabanRequest>();
        using var window = new KabanWindow(sent.Add);
        var target = Guid.NewGuid();
        var view = new KabanState
        {
            Viewer = Guid.NewGuid(),
            Manager = true,
            Senior = true,
            Accounts = new() { [target] = "Bravo" },
            Wallets = [new(target, 100, 100)],
            Products = [new("priority3", 60, false, "cmu-kaban-product-unavailable"), new("voice", 600, true, "")],
        };

        window.Update(view);
        Click(window, "Nav-admin");
        Click(window, "Admin-settings");
        Assert.That(Find<LineEdit>(window, "ProductSettingsPrice").Text, Is.EqualTo("60"));
        Assert.That(Find<CheckBox>(window, "ProductSettingsDisabled").Pressed, Is.True);
        Edit(window, "ProductSettingsPrice", "75");
        Click(window, "ProductSettingsConfirm");
        view.Products.Reverse();
        window.Update(view);
        Assert.That(Find<OptionButton>(window, "ProductSettingsSelect").SelectedId, Is.EqualTo(1));
        Assert.That(Find<LineEdit>(window, "ProductSettingsPrice").Text, Is.EqualTo("75"));
        Assert.That(Find<CheckBox>(window, "ProductSettingsConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "ProductSettingsSave").Disabled, Is.True);

        Click(window, "Admin-wallets");
        Edit(window, "ManagerSearch", "missing");
        Assert.That(Descendants(window).Any(c => c.Name == "Adjust-" + target), Is.False);
        Edit(window, "ManagerSearch", "BRAVO");
        Click(window, "Adjust-" + target);
        Assert.That(Find<LineEdit>(window, "AdjustBalanceTarget").Text, Is.EqualTo("Bravo"));
        Edit(window, "AdjustBalanceDelta", "-101");
        Assert.That(Find<CheckBox>(window, "AdjustBalanceConfirm").Disabled, Is.True);
        Edit(window, "AdjustBalanceDelta", "-10");
        Click(window, "AdjustBalanceConfirm");
        Assert.That(Find<Button>(window, "AdjustBalanceSubmit").Disabled, Is.False);
        Edit(window, "AdjustBalanceDelta", "-20");
        Assert.That(Find<CheckBox>(window, "AdjustBalanceConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "AdjustBalanceSubmit").Disabled, Is.True);
        Click(window, "AdjustBalanceConfirm");
        Click(window, "AdjustBalanceSubmit");
        var adjustment = sent.Single();
        Assert.That(adjustment.Action, Is.EqualTo(KabanAction.CorrectBalance));
        Assert.That(adjustment.TargetName, Is.EqualTo("Bravo"));
        Assert.That(adjustment.Amount, Is.EqualTo(-20));
        Assert.That(adjustment.Confirmed, Is.True);

        view.Response = adjustment.Operation;
        view.Result = "cmu-kaban-insufficient";
        window.Update(view);
        Assert.That(Find<LineEdit>(window, "AdjustBalanceDelta").Text, Is.EqualTo("-20"));
        Assert.That(Find<CheckBox>(window, "AdjustBalanceConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "AdjustBalanceSubmit").Disabled, Is.True);
        Assert.That(sent, Has.Count.EqualTo(1));
    }

    private static void CheckResolutions()
    {
        var sent = new List<KabanRequest>();
        using var window = new KabanWindow(sent.Add);
        var user = Guid.NewGuid();
        var role = Guid.NewGuid();
        var voice = Guid.NewGuid();
        var locked = Guid.NewGuid();
        var now = DateTime.UtcNow.Ticks;
        var view = new KabanState
        {
            Viewer = Guid.NewGuid(),
            Manager = true,
            DiscordReady = true,
            Accounts = new() { [user] = "Bravo" },
            Products = [new("discord", 300, true, ""), new("voice", 600, true, "")],
            Cases =
            [
                new(role, user, "discord", 300, now, "failed", "Bravo #445566", "", true, true, true, false, 1, "name"),
                new(voice, user, "voice", 0, now, "pending", "pilot_01", "Permission was verified.", false, true, false, true),
                new(locked, user, "mode", 350, now, "applying", "FoF", "", false, false, false, false),
            ],
            CaseCount = 3,
            Audit = [new(role, now, "", -300, Actor: user, Target: user, Action: "Purchase", Product: "discord")],
        };
        void Reply(string result)
        {
            view.Response = sent.Last().Operation;
            view.Result = result;
            window.Update(view);
        }

        window.Update(view);
        Click(window, "Nav-admin");
        Assert.That(Descendants(window).Any(c => c.Name == "Admin-settings"), Is.False);
        Click(window, "Admin-audit");
        Edit(window, "ManagerSearch", "missing");
        Assert.That(Descendants(window).Any(c => c.Name == "Audit-" + role), Is.False);
        Edit(window, "ManagerSearch", role.ToString());
        Assert.That(Descendants(window).Any(c => c.Name == "Audit-" + role), Is.True);

        Click(window, "Admin-requests");
        Assert.That(Descendants(window).Any(c => c.Name == "RefundPurchase-" + locked), Is.False);
        Click(window, "RefundPurchase-" + role);
        Edit(window, "CaseReason", "Invalid\nreason");
        Assert.That(Find<LineEdit>(window, "CaseReason").Text, Is.Empty);
        Edit(window, "CaseReason", "ab");
        Assert.That(Find<CheckBox>(window, "CaseConfirm").Disabled, Is.True);
        Edit(window, "CaseReason", "Refund");
        Click(window, "CaseConfirm");
        Edit(window, "CaseReason", "  Duplicate name  ");
        Assert.That(Find<CheckBox>(window, "CaseConfirm").Pressed, Is.False);
        Assert.That(Find<Button>(window, "CaseSubmit").Disabled, Is.True);
        Click(window, "CaseConfirm");
        Click(window, "CaseSubmit");
        var refund = sent.Single();
        Assert.That(refund.Action, Is.EqualTo(KabanAction.RefundPurchase));
        Assert.That(refund.Target, Is.EqualTo(user));
        Assert.That(refund.Item, Is.EqualTo(role));
        Assert.That(refund.Amount, Is.EqualTo(300));
        Assert.That(refund.Category, Is.EqualTo("failed"));
        Assert.That(refund.Product, Is.EqualTo("discord"));
        Assert.That(refund.Text, Is.EqualTo("Duplicate name"));
        Assert.That(refund.Confirmed, Is.True);
        Reply("cmu-kaban-case-changed");

        Click(window, "RetryDiscord-" + role);
        Assert.That(Find<Button>(window, "CaseSubmit").Disabled, Is.True);
        Edit(window, "CaseReason", "Name released");
        Click(window, "CaseConfirm");
        Click(window, "CaseSubmit");
        Assert.That(sent.Last().Action, Is.EqualTo(KabanAction.RetryDiscord));
        Assert.That(sent.Last().Item, Is.EqualTo(role));
        Assert.That(sent.Last().Operation, Is.Not.EqualTo(refund.Operation));
        Reply("cmu-kaban-ok");

        Click(window, "ApproveVoice-" + voice);
        Assert.That(Find<Button>(window, "CaseSubmit").Disabled, Is.True);
        Click(window, "CaseConfirm");
        Click(window, "CaseSubmit");
        Assert.That(sent.Last().Action, Is.EqualTo(KabanAction.ApproveVoice));
        Assert.That(sent.Last().Item, Is.EqualTo(voice));
        Assert.That(sent.Last().Text, Is.EqualTo("pilot_01"));
        Reply("cmu-kaban-ok");

        Edit(window, "CasesSearch", " Bravo ");
        Click(window, "Cases-attention");
        Assert.That(sent.Last().Action, Is.EqualTo(KabanAction.Refresh));
        Assert.That(sent.Last().Product, Is.EqualTo("cases"));
        Assert.That(sent.Last().Category, Is.EqualTo("attention"));
        Assert.That(sent.Last().Text, Is.EqualTo("Bravo"));
        Assert.That(sent, Has.Count.EqualTo(4));
    }

    private static void Click(KabanWindow window, string name)
    {
        // The detached window cannot rely on the frame update to propagate nested layout changes.
        foreach (var control in Descendants(window).Prepend(window))
        {
            control.InvalidateMeasure();
            control.InvalidateArrange();
        }

        var size = new Vector2(820, 580);
        window.SetSize = size;
        window.Measure(size);
        window.Arrange(new UIBox2(Vector2.Zero, size));
        var button = Find<BaseButton>(window, name);
        Assert.That(button.Disabled, Is.False, name);
        QualificationUiTests.Click(button);
    }

    private static void Edit(KabanWindow window, string name, string text)
        => Find<LineEdit>(window, name).SetText(text, invokeEvent: true);

    private static T Find<T>(Control window, string name) where T : Control
        => Descendants(window).OfType<T>().Single(c => c.Name == name);

    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (var child in parent.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }
}
