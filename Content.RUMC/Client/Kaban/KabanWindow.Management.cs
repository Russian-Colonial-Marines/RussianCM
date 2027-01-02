using System;
using System.Linq;
using Content.Shared._RuMC14.Kaban;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.IoC;
using Robust.Shared.Localization;

namespace Content.Client._RuMC14.Kaban;

// CMU14: manager controls operate on server-provided snapshots and capabilities.
public sealed partial class KabanWindow
{
    private string _adminTab = "balance";
    private readonly ILocalizationManager _managementLoc = IoCManager.Resolve<ILocalizationManager>();

    private static StoreButton SmallButton(BoxContainer parent, string name, string label, Action click,
        bool disabled = false, int width = 0)
    {
        var button = (StoreButton)Button(parent, label, click, disabled);
        button.Name = name;
        button.Label.FontOverride = UiFont(11);
        button.MinHeight = 32;
        if (width > 0)
        {
            button.HorizontalExpand = false;
            button.MinWidth = button.MaxWidth = width;
        }
        return button;
    }

    private void Admin()
    {
        if (!_view.Manager)
            return;
        if (!_view.Senior && _adminTab == "settings")
            _adminTab = "balance";

        var tabs = Row();
        tabs.SeparationOverride = 4;
        _page.AddChild(tabs);
        foreach (var tab in new[] { "balance", "requests", "wallets", "audit", "settings" })
        {
            if (tab == "settings" && !_view.Senior)
                continue;
            var button = SmallButton(tabs, "Admin-" + tab, L("manage-" + tab), () =>
            {
                _adminTab = tab;
                _feedbackPanel.Visible = false;
                Render();
                _scroll.SetScrollValue(default);
            });
            button.Selected = tab == _adminTab;
        }

        Text(_page, Loc.GetString("cmu-kaban-manage-summary",
            ("open", _view.OpenCount), ("attention", _view.AttentionCount),
            ("wallets", _view.WalletCount), ("coins", _view.Circulation)),
            _view.AttentionCount > 0 ? Gold : Muted, 14);

        switch (_adminTab)
        {
            case "balance":
                AdjustBalance();
                Text(_page, L("admin-rules"), Muted, 14);
                break;
            case "requests":
                ManagementQueue();
                break;
            case "wallets":
            case "audit":
                ManagementSearch();
                break;
            case "settings":
                ProductSettings();
                GrantVoice();
                break;
        }
    }

    private void LoadCases(string filter, string term, int offset)
    {
        Submit(new KabanRequest
        {
            Action = KabanAction.Refresh, Product = "cases",
            Category = filter, Text = term.Trim(), Amount = offset,
        });
        _scroll.SetScrollValue(default);
    }

    private void ManagementQueue()
    {
        var filters = Row();
        filters.SeparationOverride = 4;
        _page.AddChild(filters);
        var query = Row();
        _page.AddChild(query);
        var search = Input(query, L("manage-case-search"));
        search.Name = "CasesSearch";
        search.IsValid = term => term.Length <= 64 && !term.Any(char.IsControl);
        search.Text = _view.CaseSearch;
        void Apply() => LoadCases(_view.CaseFilter, search.Text, 0);
        search.OnTextEntered += _ => Apply();
        SmallButton(query, "CasesApply", L("manage-find"), Apply, width: 82);
        SmallButton(query, "CasesClear", L("manage-reset"), () => LoadCases("", "", 0), width: 82);

        foreach (var filter in new[] { "", "attention", "voice", "discord", "force", "tokens" })
        {
            var key = filter == "" ? "open" : filter;
            var tab = SmallButton(filters, "Cases-" + key, L("manage-filter-" + key),
                () => LoadCases(filter, search.Text, 0));
            tab.Label.FontOverride = UiFont(10);
            tab.Selected = _view.CaseFilter == filter;
        }
        if (!_view.DiscordReady)
            Text(_page, L("manage-discord-offline"), Warning, 14);
        if (_view.CaseFilter == "tokens")
            Text(_page, L("manage-unused"), Muted, 14);
        if (_view.Cases.Count == 0)
        {
            Text(Card(_page), L("manage-empty"));
            return;
        }

        var pager = Row();
        _page.AddChild(pager);
        var offset = _view.CaseOffset;
        const int size = KabanState.CasePageSize;
        Text(pager, Loc.GetString("cmu-kaban-manage-range", ("from", offset + 1),
            ("to", offset + _view.Cases.Count), ("total", _view.CaseCount)), Muted, 14);
        if (_view.CaseCount > size)
        {
            SmallButton(pager, "CasesPrevious", L("manage-previous"),
                () => LoadCases(_view.CaseFilter, _view.CaseSearch, offset - size), offset == 0, 94);
            SmallButton(pager, "CasesNext", L("manage-next"),
                () => LoadCases(_view.CaseFilter, _view.CaseSearch, offset + size), offset + size >= _view.CaseCount, 94);
        }

        BoxContainer? active = null;
        void Select(BoxContainer? panel)
        {
            if (active != null)
            {
                active.RemoveAllChildren();
                active.Visible = false;
            }
            active = panel;
            if (panel != null)
                panel.Visible = true;
        }

        foreach (var item in _view.Cases)
            ManagementCase(item, Select);
    }

    private string DeliveryError(string error)
        => _managementLoc.TryGetString("cmu-kaban-manage-error-" + error, out var message)
            ? message : L("manage-error-unknown");

    private void ManagementCase(KabanCaseView item, Action<BoxContainer?> select)
    {
        var tone = item.Attention ? Warning : Accent(item.Product);
        var card = Card(_page, accent: item.Attention ? Warning : Edge);
        card.Name = "Case-" + item.Id;
        card.SeparationOverride = 5;
        var line = new ReceiptRow();
        card.AddChild(line);
        line.Summary.AddChild(Icon(item.Product, 24, tone));
        var title = Column();
        title.SeparationOverride = 2;
        line.Summary.AddChild(title);
        Text(title, Account(item.UserId) + "   ·   " + L("product-" + item.Product), Ink, 16, true);
        Text(title, L("status-" + item.Status) + "   ·   " + Date(item.At), tone, 14);
        line.Amount.AddChild(Currency(item.Price, 15));
        if (item.Description.Length > 0)
            Text(card, item.Description, Ink, 15);
        if (item.Detail.Length > 0)
            Text(card, L("manage-consent") + "   " + item.Detail, Muted, 14);
        if (item.Error.Length > 0)
            Text(card, DeliveryError(item.Error), Warning, 14);
        var tracking = L("manage-order") + "  " + item.Id;
        if (item.Attempts > 0)
            tracking += "   ·   " + Loc.GetString("cmu-kaban-manage-attempts", ("count", item.Attempts));
        Text(card, tracking, Muted, 13);
        if (item.LeaseUntil > 0)
            Text(card, Loc.GetString("cmu-kaban-manage-lease", ("date", Date(item.LeaseUntil))), Muted, 14);
        if (item.Status is "review" or "reconciling" or "retry"
            || item.Status == "delivering" && item.Attention)
            Text(card, L("manage-uncertain"), Warning, 14);
        if (!item.CanApprove && !item.CanRetry && !item.CanRefund)
        {
            Text(card, L("manage-read-only"), Muted, 14);
            return;
        }

        var actions = Row();
        card.AddChild(actions);
        var decision = Column();
        decision.Visible = false;
        card.AddChild(decision);
        void ActionButton(KabanAction action, string label)
        {
            SmallButton(actions, action + "-" + item.Id, label, () =>
            {
                select(decision);
                CaseDecision(decision, item, action, label, () => select(null));
            });
        }

        if (item.CanApprove)
        {
            if (item.Product == "voice")
                ActionButton(KabanAction.ApproveVoice, L("manage-approve-voice"));
            else
                ActionButton(KabanAction.ApproveDiscord, L("manage-approve-discord"));
        }
        if (item.CanRetry)
            ActionButton(KabanAction.RetryDiscord, L("manage-retry"));
        if (item.CanRefund)
            ActionButton(KabanAction.RefundPurchase, item.Price == 0 ? L("manage-reject")
                : Loc.GetString("cmu-kaban-manage-refund", ("amount", item.Price)));
    }

    private void CaseDecision(BoxContainer box, KabanCaseView item, KabanAction action, string label, Action cancel)
    {
        box.SeparationOverride = 5;
        box.AddChild(Divider());
        Text(box, label + "   ·   " + Account(item.UserId), Gold, 15, true);
        var needsReason = action is KabanAction.RefundPurchase or KabanAction.RetryDiscord;
        LineEdit? reason = null;
        if (needsReason)
        {
            if (action == KabanAction.RetryDiscord)
                Text(box, L("manage-retry-note"), Muted, 14);
            else if (item.Price > 0)
                Text(box, L("manage-refund-note"), Muted, 14);
            reason = Input(box, L("manage-reason"));
            reason.Name = "CaseReason";
            reason.IsValid = text => text.Length <= 300 && !text.Any(char.IsControl);
        }
        var consent = AdminConfirmation(box, "CaseConfirm",
            L(action == KabanAction.ApproveVoice ? "manage-voice-consent" : "confirm-admin"));
        var row = Row();
        box.AddChild(row);
        SmallButton(row, "CaseCancel", L("cancel"), cancel);
        var submit = Button(row, L("confirm"), () =>
        {
            if (!consent.Pressed || consent.Disabled)
                return;
            var request = new KabanRequest
            {
                Action = action, Target = item.UserId, Item = item.Id, Confirmed = true,
            };
            if (reason != null)
            {
                request.Product = item.Product;
                request.Amount = item.Price;
                request.Category = item.Status;
                request.Text = reason.Text.Trim();
            }
            else if (action == KabanAction.ApproveVoice)
                request.Text = item.Description;
            Submit(request);
        }, primary: true);
        submit.Name = "CaseSubmit";
        void Reset()
        {
            consent.Pressed = false;
            consent.Disabled = reason != null && reason.Text.Trim().Length < 3
                || action == KabanAction.ApproveVoice && item.Detail.Trim().Length < 20;
            submit.Disabled = true;
        }
        if (reason != null)
            reason.OnTextChanged += _ => Reset();
        consent.OnToggled += e => submit.Disabled = !e.Pressed || consent.Disabled;
        Reset();
    }

    private void ManagementSearch()
    {
        var wallets = _adminTab == "wallets";
        var search = Input(_page, L(wallets ? "manage-search" : "manage-audit-search"));
        search.Name = "ManagerSearch";
        Text(_page, L(wallets ? "manage-wallet-limit" : "manage-audit-limit"), Muted, 14);
        var results = Column();
        _page.AddChild(results);
        void Filter()
        {
            results.RemoveAllChildren();
            var term = search.Text.Trim();
            if (wallets)
            {
                foreach (var wallet in _view.Wallets)
                {
                    var player = Account(wallet.UserId);
                    if (!(player + " " + wallet.UserId).Contains(term, StringComparison.OrdinalIgnoreCase))
                        continue;
                    var line = new ReceiptRow();
                    Card(results).AddChild(line);
                    var summary = Column();
                    summary.SeparationOverride = 2;
                    line.Summary.AddChild(summary);
                    Text(summary, player, Ink, 16, true);
                    Text(summary, Loc.GetString("cmu-kaban-balance", ("balance", wallet.Balance),
                        ("earned", wallet.Earned)), Muted, 14);
                    SmallButton(line.Amount, "Adjust-" + wallet.UserId, L("manage-edit"), () =>
                    {
                        ClearAdminDraft(KabanAction.CorrectBalance);
                        _accountDrafts["adjust/ckey"] = player;
                        Navigate("admin");
                    }, !_view.Accounts.ContainsKey(wallet.UserId), 100);
                }
            }
            else
            {
                foreach (var entry in _view.Audit)
                    AuditEntry(results, entry, term);
            }
            if (results.ChildCount == 0)
                Text(Card(results), L("manage-empty"));
        }
        search.OnTextChanged += _ => Filter();
        Filter();
    }

    private void AuditEntry(BoxContainer results, KabanHistoryView entry, string term)
    {
        var action = _managementLoc.TryGetString("cmu-kaban-event-" + entry.Action.ToLowerInvariant(), out var caption)
            ? caption : entry.Action;
        var title = entry.Actor == Guid.Empty ? L("manage-system") : Account(entry.Actor);
        if (entry.Target != Guid.Empty && entry.Actor != entry.Target)
            title += " → " + Account(entry.Target);
        if (entry.Product.Length > 0)
            title += "   ·   " + (_managementLoc.TryGetString("cmu-kaban-product-" + entry.Product, out var product)
                ? product : entry.Product);
        var description = entry.Action == "DiscordFailed" ? DeliveryError(entry.Description) : entry.Description;
        var keys = $"{title} {action} {entry.Action} {entry.Id} {entry.Actor} {entry.Target} {entry.Purchase} {description}";
        if (!keys.Contains(term, StringComparison.OrdinalIgnoreCase))
            return;

        var card = Card(results);
        card.Name = "Audit-" + entry.Id;
        card.SeparationOverride = 3;
        var line = new ReceiptRow();
        card.AddChild(line);
        Text(line.Summary, action + "   ·   " + Date(entry.At), Ink, 15, true);
        if (entry.Amount != 0)
            line.Amount.AddChild(new Label
            {
                Text = entry.Amount.ToString("+#,0;-#,0;0") + " " + L("currency"),
                FontOverride = UiFont(13, true), FontColorOverride = entry.Amount > 0 ? Positive : Warning,
            });
        Text(card, title, Muted, 15);
        if (description.Length > 0)
            Text(card, description, Muted, 14);
        Text(card, L("history-reference") + "  " + entry.Id, Muted, 13);
        if (entry.Purchase != Guid.Empty && entry.Id != entry.Purchase)
            Text(card, L("manage-order") + "  " + entry.Purchase, Muted, 13);
    }
}
