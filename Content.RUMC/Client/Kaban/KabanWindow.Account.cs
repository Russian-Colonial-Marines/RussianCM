using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Shared._RuMC14.Kaban;
using Content.Shared.Corvax.TTS;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.Client._RuMC14.Kaban;

public sealed partial class KabanWindow
{
    private readonly Dictionary<string, string> _accountDrafts = new();
    private readonly Dictionary<string, bool> _accountChecks = new();
    private KabanProductView? _settingsProduct;
    private string _historyFilter = "all";

    private static string Date(long ticks)
        => ticks == 0 ? L("permanent") : new DateTime(ticks, DateTimeKind.Utc).ToLocalTime().ToString("g");

    private string Account(Guid id) => _view.Accounts.GetValueOrDefault(id, id.ToString());

    private LineEdit DraftInput(BoxContainer box, string key, string caption, string initial = "")
    {
        Text(box, caption);
        var input = Input(box, caption);
        input.Text = _accountDrafts.GetValueOrDefault(key, initial);
        input.OnTextChanged += _ => _accountDrafts[key] = input.Text;
        return input;
    }

    private CheckBox DraftCheck(BoxContainer box, string key, string caption)
    {
        var check = new CheckBox
        {
            Text = caption,
            Pressed = _accountChecks.GetValueOrDefault(key),
            HorizontalExpand = true,
            MinHeight = 32,
            ToolTip = caption,
        };
        check.Label.HorizontalExpand = true;
        check.Label.ClipText = true;
        check.OnToggled += e => _accountChecks[key] = e.Pressed;
        box.AddChild(check);
        return check;
    }

    private LineEdit AccountInput(BoxContainer box, string scope)
    {
        Text(box, L("account-owner"));
        var accounts = _view.Accounts.OrderBy(a => a.Value).ToArray();
        var select = new OptionButton { HorizontalExpand = true, MinHeight = 34 };
        select.AddItem(L("select-account"), 0);
        for (var i = 0; i < accounts.Length; i++)
            select.AddItem(accounts[i].Value, i + 1);
        box.AddChild(select);
        var input = Input(box, L("account-id"));
        input.Text = _accountDrafts.GetValueOrDefault(scope + "/target", "");
        input.OnTextChanged += _ => _accountDrafts[scope + "/target"] = input.Text;
        select.OnItemSelected += e =>
        {
            select.SelectId(e.Id);
            input.SetText(e.Id == 0 ? "" : accounts[e.Id - 1].Key.ToString(), invokeEvent: true);
        };
        return input;
    }

    private string ItemText(KabanItemView item)
        => item.Kind != "token" ? item.Description : (item.Flexible ? L("flexible") + " " : "")
            + $"×{item.Multiplier}"
            + (item.Jobs is { Length: > 0 }
                ? " · " + string.Join(", ", item.Jobs.Select(j => _view.Jobs.GetValueOrDefault(j, j)))
                : "");

    private static string HistoryText(string reason)
    {
        if (reason.StartsWith("manager-adjustment:", StringComparison.Ordinal))
        {
            var note = reason["manager-adjustment:".Length..];
            return L("history-manager-adjustment") + (note.Length > 0 ? ": " + note : "");
        }
        if (reason is "voice-special-grant" or "force-refund" or "privilege-refund" or "token-refund")
            return L("history-" + reason);
        if (reason.StartsWith("purchase:", StringComparison.Ordinal))
            return L("product-" + reason[9..]);
        if (reason.StartsWith("award:", StringComparison.Ordinal))
        {
            var parts = reason.Split(':', 3);
            if (parts.Length == 3)
                return L("category-" + parts[1]) + ": " + parts[2];
        }
        return reason;
    }

    private void RenderAccount()
    {
        if (_section is not ("priorities" or "admin")) Heading(_page, L(_section));
        switch (_section)
        {
            case "wallet":
                var totals = Row();
                _page.AddChild(totals);
                var wallet = Card(totals, accent: Gold);
                Text(wallet, L("account-current-balance"), Gold, 15, true);
                wallet.AddChild(Currency(_view.Balance, 24));
                var earned = Card(totals);
                Text(earned, L("account-earned"), Muted, 15, true);
                earned.AddChild(Currency(_view.Earned, 24, Ink));
                Text(_page, L("wallet-rules"));
                var walletActions = Row();
                _page.AddChild(walletActions);
                Button(walletActions, L("shop"), () => Navigate("shop"), primary: true);
                Button(walletActions, L("wallet-all"), () => { _historyFilter = "all"; Navigate("history"); });
                if (_view.Manager)
                    Button(walletActions, L("adjust-title"), () => Navigate("admin"));
                _page.AddChild(Divider());
                Heading(_page, L("wallet-latest"));
                RenderTransactions(_view.History.Take(3));
                break;
            case "inventory":
                var owned = _view.Items.Where(i => i.Kind == "token"
                    || i.Kind is "voice" or "discord" && i.Id == _view.Viewer).ToArray();
                if (owned.Length == 0)
                {
                    Text(Card(_page), L("account-empty-inventory"));
                    Button(_page, L("shop"), () => { _section = "shop"; Render(); }, primary: true);
                }
                foreach (var item in owned)
                {
                    var card = Card(_page, L("kind-" + item.Kind));
                    var line = Row();
                    line.AddChild(Icon(item.Kind));
                    Text(line, ItemText(item));
                    card.AddChild(line);
                    Text(card, L("status-" + item.Status));
                    Text(card, item.Expires == 0 ? L("permanent")
                        : Loc.GetString("cmu-kaban-account-token-expires", ("date", Date(item.Expires))));
                    if (item.Kind == "token")
                        Button(card, L("manage-token"), () => { _token = item.Id; _section = "priorities"; Render(); });
                }
                break;
            case "priorities":
                Priorities();
                break;
            case "forcing":
                RenderForcing();
                break;
            case "history":
                Text(_page, L("recent-history"));
                var filters = Row();
                _page.AddChild(filters);
                foreach (var filter in new[] { "all", "credit", "debit" })
                {
                    var caption = filter == "all" ? L("store-category-all") : L("history-" + filter);
                    var tab = (StoreButton)Button(filters, caption, () =>
                    {
                        _historyFilter = filter;
                        Navigate("history");
                    });
                    tab.Selected = _historyFilter == filter;
                    tab.Name = "History-" + filter;
                }
                RenderTransactions(_view.History.Where(entry => _historyFilter switch
                {
                    "credit" => entry.Amount > 0,
                    "debit" => entry.Amount < 0,
                    _ => true,
                }));
                break;
            case "admin":
                Admin();
                break;
        }
    }

    // Measure the price and action first so a long comment wraps before either can be pushed off screen.
    private sealed class ReceiptRow : BoxContainer
    {
        private const int Gap = 10;
        public readonly BoxContainer Summary = Row();
        public readonly BoxContainer Amount = Row();

        public ReceiptRow()
        {
            HorizontalExpand = true;
            SeparationOverride = Gap;
            Amount.HorizontalExpand = false;
            AddChild(Summary);
            AddChild(Amount);
        }

        protected override Vector2 MeasureOverride(Vector2 availableSize)
        {
            Amount.Measure(availableSize);
            var reserved = Amount.DesiredSize.X + Gap;
            Summary.Measure(new Vector2(Math.Max(0, availableSize.X - reserved), availableSize.Y));
            return new Vector2(Summary.DesiredSize.X + reserved, Math.Max(Summary.DesiredSize.Y, Amount.DesiredSize.Y));
        }
    }

    private void RenderTransactions(IEnumerable<KabanHistoryView> entries)
    {
        var any = false;
        foreach (var entry in entries)
        {
            any = true;
            var card = Card(_page);
            card.SeparationOverride = 4;
            var line = new ReceiptRow { Name = "Transaction-" + entry.Id };
            card.AddChild(line);
            var tone = entry.Amount > 0 ? Positive : entry.Amount < 0 ? Warning : Muted;
            line.Summary.AddChild(Icon(entry.Amount > 0 ? "credit" : entry.Amount < 0 ? "debit" : "history", 22, tone));
            var description = Column();
            description.SeparationOverride = 1;
            Text(description, HistoryText(entry.Description), Ink, 16, true);
            var details = Date(entry.At);
            if (entry.BalanceAfter >= 0)
                details += "   ·   " + Loc.GetString("cmu-kaban-history-after", ("balance", entry.BalanceAfter));
            Text(description, details, Muted, 14);
            line.Summary.AddChild(description);
            line.Amount.AddChild(new Label
            {
                Text = entry.Amount.ToString("+#,0;-#,0;0") + " " + L("currency"),
                FontColorOverride = tone, FontOverride = UiFont(15, true), VerticalAlignment = VAlignment.Center,
            });
            if (_section != "history")
                continue;

            var reference = Text(card, L("history-reference") + "  " + entry.Id, Muted, 13);
            reference.Visible = false;
            var expand = Button(line.Amount, L("store-details"), () => reference.Visible = !reference.Visible);
            expand.HorizontalExpand = false;
            expand.MinSize = new(112, 30);
            expand.Label.FontOverride = UiFont(12);
            expand.Name = "Receipt-" + entry.Id;
        }
        if (!any)
            Text(Card(_page), L(_view.History.Count == 0 ? "account-empty-history" : "history-filter-empty"));
    }

    // CMU14 Begin: confirmations belong to the displayed values, never to the saved drafts.
    private void ClearAdminDraft(KabanAction action)
    {
        if (action == KabanAction.CorrectBalance)
        {
            _accountDrafts.Remove("adjust/ckey");
            _accountDrafts.Remove("adjust/delta");
            _accountDrafts.Remove("adjust/reason");
        }
        else if (action == KabanAction.SetProduct)
        {
            _accountDrafts.Remove("settings/price");
            _accountChecks.Remove("settings/disabled");
        }
        else if (action == KabanAction.GrantVoice)
        {
            _accountDrafts.Remove("grant/target");
            _accountDrafts.Remove("grant/speaker");
            _accountDrafts.Remove("grant/consent");
        }
    }

    private static CheckBox AdminConfirmation(BoxContainer form, string name, string caption)
    {
        var check = new CheckBox { Name = name, Text = caption, MinHeight = 32, HorizontalExpand = true };
        form.AddChild(check);
        return check;
    }

    private bool PreviewBalanceAdjustment(BoxContainer preview, string player, int amount)
    {
        Text(preview, Loc.GetString(amount > 0 ? "cmu-kaban-adjust-credit" : "cmu-kaban-adjust-debit",
            ("player", player), ("amount", Math.Abs((long)amount))), amount > 0 ? Gold : Warning);

        var matches = _view.Accounts.Where(a => string.Equals(a.Value, player, StringComparison.OrdinalIgnoreCase))
            .Select(a => a.Key).Take(2).ToArray();
        if (matches.Length > 1)
        {
            Text(preview, L("ambiguous-account"), Warning);
            return false;
        }

        // The server sends only a limited set of wallets. A missing row does not imply zero.
        long? balance = matches.Length == 0 ? null
            : matches[0] == _view.Viewer ? _view.Balance
            : _view.Wallets.Find(w => w.UserId == matches[0])?.Balance;
        if (balance == null)
        {
            Text(preview, L("adjust-unknown-balance"), Warning);
            return true;
        }

        if (amount > 0 && balance.Value > long.MaxValue - amount)
        {
            Text(preview, L("adjust-overflow"), Warning);
            return false;
        }

        var after = balance.Value + amount;
        Text(preview, Loc.GetString("cmu-kaban-adjust-projection",
            ("before", balance.Value), ("after", after)), after < 0 ? Warning : Ink);
        if (after < 0)
            Text(preview, L("insufficient"), Warning);
        return after >= 0;
    }

    private void AdjustBalance()
    {
        var form = Card(_page, L("adjust-title"));
        form.SeparationOverride = 6;
        Text(form, L("adjust-ckey"));
        var recipient = Row();
        form.AddChild(recipient);
        var target = Input(recipient, L("adjust-ckey"));
        target.Text = _accountDrafts.GetValueOrDefault("adjust/ckey", "");
        target.OnTextChanged += _ => _accountDrafts["adjust/ckey"] = target.Text;
        target.Name = "AdjustBalanceTarget";
        var accounts = _view.Accounts.Values.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(name => name).ToArray();
        var select = new OptionButton
        {
            Name = "AdjustBalanceAccount", HorizontalExpand = true, MinHeight = 34,
            MaxWidth = 225, Filterable = true, RectClipContent = true,
        };
        select.AddItem(L("select-account"), 0);
        for (var i = 0; i < accounts.Length; i++) select.AddItem(accounts[i], i + 1);
        select.OnItemSelected += e => target.SetText(e.Id == 0 ? "" : accounts[e.Id - 1], invokeEvent: true);
        recipient.AddChild(select);
        var delta = DraftInput(form, "adjust/delta", L("adjust-amount"));
        delta.Name = "AdjustBalanceDelta";
        var reason = DraftInput(form, "adjust/reason", L("adjust-reason"));
        reason.Name = "AdjustBalanceReason";
        var preview = Column();
        preview.Name = "AdjustBalancePreview";
        preview.SeparationOverride = 4;
        form.AddChild(preview);
        var confirm = AdminConfirmation(form, "AdjustBalanceConfirm", L("adjust-confirm"));
        var apply = Button(form, L("adjust-apply"), () =>
        {
            if (confirm.Pressed && !confirm.Disabled && int.TryParse(delta.Text, out var value))
                Submit(new KabanRequest
                {
                    Action = KabanAction.CorrectBalance, TargetName = target.Text.Trim(), Amount = value,
                    Text = reason.Text, Confirmed = true,
                });
        }, primary: true);
        apply.Name = "AdjustBalanceSubmit";

        void RefreshPreview()
        {
            var player = target.Text.Trim();
            var index = Array.FindIndex(accounts, a => string.Equals(a, player, StringComparison.OrdinalIgnoreCase));
            select.SelectId(index + 1);
            preview.RemoveAllChildren();
            confirm.Pressed = false;
            apply.Disabled = true;
            confirm.Disabled = player.Length is 0 or > 64 || reason.Text.Length > 2000
                || !int.TryParse(delta.Text, out var value) || value == 0
                || !PreviewBalanceAdjustment(preview, player, value);
            preview.Visible = preview.ChildCount > 0;
        }

        target.OnTextChanged += _ => RefreshPreview();
        delta.OnTextChanged += _ => RefreshPreview();
        reason.OnTextChanged += _ => RefreshPreview();
        confirm.OnToggled += e => apply.Disabled = !e.Pressed || confirm.Disabled;
        RefreshPreview();
    }

    private void GrantVoice()
    {
        var voice = Card(_page, L("kind-voice"), L("special-voice"));
        var voiceTarget = AccountInput(voice, "grant");
        var speaker = DraftInput(voice, "grant/speaker", L("speaker-id"));
        var consent = DraftInput(voice, "grant/consent", L("consent"));
        var grantConfirmed = AdminConfirmation(voice, "GrantVoiceConfirm", L("manage-voice-consent"));
        var grant = Button(voice, L("grant-voice"), () =>
        {
            if (grantConfirmed.Pressed && !grantConfirmed.Disabled && Guid.TryParse(voiceTarget.Text, out var id))
                Submit(new KabanRequest { Action = KabanAction.GrantVoice, Target = id,
                    Category = speaker.Text, Text = consent.Text, Confirmed = true });
        });
        void ResetGrant()
        {
            grantConfirmed.Pressed = false;
            grantConfirmed.Disabled = !Guid.TryParse(voiceTarget.Text, out var user) || user == Guid.Empty
                || user == _view.Viewer || !CustomTTSVoice.IsValidSpeakerName(speaker.Text)
                || consent.Text.Trim().Length < 20 || consent.Text.Length > 2000;
            grant.Disabled = true;
        }
        voiceTarget.OnTextChanged += _ => ResetGrant();
        speaker.OnTextChanged += _ => ResetGrant();
        consent.OnTextChanged += _ => ResetGrant();
        grantConfirmed.OnToggled += e => grant.Disabled = !e.Pressed || grantConfirmed.Disabled;
        ResetGrant();
    }

    private void ProductSettings()
    {
        var settings = Card(_page, L("product-settings"));
        if (_view.Products.Count == 0)
            return;

        var product = new OptionButton { Name = "ProductSettingsSelect", HorizontalExpand = true, MinHeight = 34 };
        for (var i = 0; i < _view.Products.Count; i++)
            product.AddItem(L("product-" + _view.Products[i].Id), i);
        settings.AddChild(product);
        var price = DraftInput(settings, "settings/price", L("settings-price"));
        price.Name = "ProductSettingsPrice";
        var disable = DraftCheck(settings, "settings/disabled", L("disable-product"));
        disable.Name = "ProductSettingsDisabled";
        var confirm = AdminConfirmation(settings, "ProductSettingsConfirm", L("confirm-admin"));
        bool ValidPrice(out int amount) => int.TryParse(price.Text, out amount) && amount is > 0 and <= 100000;
        var save = Button(settings, L("save"), () =>
        {
            if (confirm.Pressed && _settingsProduct is { } selected && ValidPrice(out var value))
                Submit(new KabanRequest { Action = KabanAction.SetProduct, Product = selected.Id,
                    Amount = value, Exceptional = disable.Pressed, Confirmed = true });
        });
        save.Name = "ProductSettingsSave";

        void ResetConfirmation()
        {
            confirm.Pressed = false;
            confirm.Disabled = !ValidPrice(out _);
            save.Disabled = true;
        }

        void SelectProduct(int index)
        {
            product.SelectId(index);
            var selected = _view.Products[index];
            // Products are sorted by price. Discard edits if the product or its server snapshot changed.
            if (_settingsProduct != selected)
                ClearAdminDraft(KabanAction.SetProduct);
            _settingsProduct = selected;
            price.Text = _accountDrafts.GetValueOrDefault("settings/price", selected.Price.ToString());
            disable.Pressed = _accountChecks.GetValueOrDefault("settings/disabled",
                selected.Blocker == "cmu-kaban-product-unavailable");
            ResetConfirmation();
        }

        product.OnItemSelected += e => SelectProduct(e.Id);
        price.OnTextChanged += _ => ResetConfirmation();
        disable.OnToggled += _ => ResetConfirmation();
        confirm.OnToggled += e => save.Disabled = !e.Pressed || confirm.Disabled;
        SelectProduct(Math.Max(0, _view.Products.FindIndex(p => p.Id == _settingsProduct?.Id)));
    }
    // CMU14 End
}
