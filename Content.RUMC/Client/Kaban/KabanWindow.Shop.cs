using System;
using System.Linq;
using Content.Shared._RuMC14.Kaban;
using Content.Shared.Corvax.TTS;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.Client._RuMC14.Kaban;

public sealed partial class KabanWindow
{
    private string _category = "all";
    private string _search = "";
    private bool _affordable;
    private KabanCardGrid? _grid;
    private KabanProductView? _checkout;
    private string _purchaseText = "";
    private string _purchaseCategory = "";
    private bool _purchaseConfirmed;

    private static string Category(string id) => id switch
    {
        "voice" or "discord" or "rename" => "personal",
        "mode" or "map" or "govfor" or "opfor" or "full" => "round",
        _ => "priorities",
    };

    private static Color Accent(string id) => Category(id) switch
    {
        "personal" => Color.FromHex("#B6A5EC"),
        "round" => Color.FromHex("#85C9C9"),
        _ => Color.FromHex("#91B9F0"),
    };

    private static string Badge(string id) => id switch
    {
        "priority3" or "priority5" => L("store-single"),
        "flex3" or "flex5" => L("flexible"),
        "pack3" or "pack5" => L("store-pack"),
        "voice" or "discord" => L("permanent"),
        "rename" => L("store-customization"),
        _ => L("store-round"),
    };

    private void ResizeCatalog()
    {
        if (_grid != null)
            _grid.InvalidateMeasure();
    }

    private void RenderShop()
    {
        var tabs = Row();
        tabs.SeparationOverride = 6;
        foreach (var category in new[] { "all", "priorities", "personal", "round" })
        {
            var button = (StoreButton) Button(tabs, L("store-category-" + category), () =>
            {
                _category = category;
                Render();
                _scroll.SetScrollValue(default);
            });
            button.Selected = category == _category;
            button.Label.FontOverride = UiFont(12);
            button.Name = "StoreCategory-" + category;
        }
        _page.AddChild(tabs);
        var filters = Row();
        _page.AddChild(filters);
        var search = Input(filters, L("store-search"));
        search.Name = "ShopSearch";
        search.Text = _search;
        var affordable = new CheckBox
        {
            Name = "ShopAffordable", Text = L("store-affordable"), Pressed = _affordable,
            ToolTip = L("store-affordable-help"), VerticalAlignment = VAlignment.Center,
        };
        affordable.Label.FontOverride = UiFont(12);
        filters.AddChild(affordable);
        var count = new Label { FontOverride = UiFont(12), FontColorOverride = Muted, VerticalAlignment = VAlignment.Center };
        filters.AddChild(count);
        var results = Column();
        _page.AddChild(results);
        search.OnTextChanged += _ => { _search = search.Text; RenderCatalog(results, count); };
        affordable.OnToggled += e => { _affordable = e.Pressed; RenderCatalog(results, count); };
        RenderCatalog(results, count);
    }

    private void RenderCatalog(BoxContainer results, Label count)
    {
        results.RemoveAllChildren();
        var term = _search.Trim();
        var products = _view.Products.Where(p => (_category == "all" || Category(p.Id) == _category)
            && (!_affordable || p.Available && _view.Balance >= p.Price)
            && (L("product-" + p.Id).Contains(term, StringComparison.OrdinalIgnoreCase)
                || L("description-" + p.Id).Contains(term, StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(p => p.Available)
            .ThenBy(p => Category(p.Id) switch { "priorities" => 0, "round" => 1, _ => 2 })
            .ThenBy(p => p.Price)
            .ToArray();
        count.Text = Loc.GetString("cmu-kaban-store-results", ("count", products.Length));
        _grid = new KabanCardGrid
        {
            HorizontalExpand = true,
            Name = "ProductGrid",
        };
        results.AddChild(_grid);
        ResizeCatalog();
        if (products.Length == 0)
        {
            var empty = Card(results, L("store-no-results"), L("store-search-help"));
            Button(empty, L("store-reset"), () =>
            {
                _category = "all";
                _search = "";
                _affordable = false;
                Navigate("shop");
            });
            return;
        }
        foreach (var product in products)
            ProductCard(product);
    }

    private void ProductCard(KabanProductView product)
    {
        var accent = product.Available ? Accent(product.Id) : Muted;
        var panel = Panel(product.Available ? Surface : Background, Edge);
        panel.RectClipContent = true;
        panel.MinHeight = 178;
        panel.Name = "Card-" + product.Id;
        var card = Column();
        card.SeparationOverride = 6;
        panel.AddChild(card);
        _grid!.AddChild(panel);
        card.AddChild(Divider(accent, 2));
        var top = Row();
        top.AddChild(Icon(product.Id, 34, product.Id == "voice" ? null : accent));
        var titles = Column();
        titles.SeparationOverride = 0;
        Text(titles, Badge(product.Id), accent, 13);
        Text(titles, L("product-" + product.Id), Ink, 17, true);
        top.AddChild(titles);
        card.AddChild(top);
        Text(card, L("store-summary-" + product.Id), Muted, 15);
        card.AddChild(new Control { VerticalExpand = true });
        if (!product.Available)
            Text(card, product.Blocker.Length == 0 ? L("store-unavailable") : Loc.GetString(product.Blocker), Warning, 14);
        else if (_view.Balance < product.Price)
            Text(card, Loc.GetString("cmu-kaban-store-missing", ("amount", product.Price - _view.Balance)), Warning, 14);
        var bottom = Row();
        bottom.AddChild(Currency(product.Price, 17, product.Available ? Gold : Muted));
        var button = Button(bottom, L("store-details"), () => ConfirmPurchase(product));
        button.Label.FontOverride = UiFont(12, true);
        button.MinHeight = 34;
        button.Name = "Product-" + product.Id;
        card.AddChild(bottom);
        if (product.Blocker.Length > 0)
            button.ToolTip = Loc.GetString(product.Blocker);
    }

    private void ConfirmPurchase(KabanProductView product)
    {
        _checkout = product;
        _purchaseText = "";
        _purchaseCategory = "";
        _purchaseConfirmed = false;
        _forceDraft = new();
        Render();
        _scroll.SetScrollValue(default);
    }

    private bool ValidPurchaseFields(string id)
    {
        if (Category(id) == "round")
            return _forceDraft.ValidFor(id) && _view.ForceOptions.Any(_forceDraft.Matches);
        if (id == "voice")
            return CustomTTSVoice.IsValidSpeakerName(_purchaseCategory) && _purchaseText.Trim().Length >= 20;
        if (id is "discord" or "rename")
        {
            var name = _purchaseText.Trim();
            return name.Length is >= 2 and <= 32
                && name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_')
                && _purchaseCategory.Length == 6 && _purchaseCategory.All(Uri.IsHexDigit);
        }
        return true;
    }

    private void RenderCheckout()
    {
        var product = _checkout!;
        Button(_page, L("store-back"), () => Navigate("shop")).Name = "CheckoutBack";
        var details = Card(_page);
        var header = Row();
        var icon = Panel(Accent(product.Id).WithAlpha(0.12f));
        icon.HorizontalExpand = false;
        icon.AddChild(Icon(product.Id, 48, product.Id == "voice" ? null : Accent(product.Id)));
        header.AddChild(icon);
        var titles = Column();
        Text(titles, L("store-category-" + Category(product.Id)), Accent(product.Id));
        Heading(titles, L("product-" + product.Id));
        header.AddChild(titles);
        details.AddChild(header);
        Text(details, L("description-" + product.Id), Ink);
        if (Category(product.Id) == "priorities")
            Text(Card(_page, L("store-conditions")), L("priority-rules"));
        if (product.Blocker.Length > 0)
            Text(Card(_page, L("store-unavailable"), accent: Warning), Loc.GetString(product.Blocker), Warning);
        if (_view.Balance < product.Price)
            Text(Card(_page), Loc.GetString("cmu-kaban-store-shortfall", ("amount", product.Price - _view.Balance)), Warning);

        if (Category(product.Id) == "round")
            RenderForceFields(product.Id);

        // Drafts survive authoritative refresh; the server still validates every field and the quoted price.
        Button? confirm = null;
        var check = new CheckBox { Pressed = _purchaseConfirmed, Name = "PurchaseConfirm", ToolTip = L("confirm-purchase") };
        void RefreshConfirm()
        {
            if (confirm != null)
                confirm.Disabled = !_purchaseConfirmed || !product.Available || _view.Balance < product.Price || !ValidPurchaseFields(product.Id);
        }
        void ChangeDraft()
        {
            check.Pressed = false;
            _purchaseConfirmed = false;
            RefreshConfirm();
        }
        if (product.Id is "voice" or "discord" or "rename")
        {
            var form = Card(_page, L("store-customization"));
            var textKey = product.Id == "voice" ? "consent" : "role-name";
            var categoryKey = product.Id == "voice" ? "speaker-id" : "role-color";
            Text(form, L(categoryKey), Ink);
            var category = Input(form, L(categoryKey));
            category.Name = "PurchaseCategory";
            category.Text = _purchaseCategory;
            category.OnTextChanged += _ => { _purchaseCategory = category.Text; ChangeDraft(); };
            Text(form, L(textKey), Ink);
            var text = Input(form, L(textKey));
            text.Name = "PurchaseText";
            text.Text = _purchaseText;
            text.OnTextChanged += _ => { _purchaseText = text.Text; ChangeDraft(); };
        }

        // The consequential action stays below the scrolling details, at both supported window sizes.
        var footer = Card(_actions);
        footer.SeparationOverride = 6;
        var total = Row();
        Text(total, _view.Balance >= product.Price ? L("store-remaining") : L("store-needed"), Muted, 15);
        total.AddChild(Currency(Math.Abs(_view.Balance - product.Price), 16, _view.Balance >= product.Price ? Ink : Warning));
        footer.AddChild(total);
        check.Label.Visible = false;
        check.HorizontalExpand = true;
        Text((BoxContainer) check.Label.Parent!, L("confirm-purchase"), Ink, 15).MouseFilter = Control.MouseFilterMode.Ignore;
        footer.AddChild(check);
        check.Disabled = !product.Available || _view.Balance < product.Price;
        confirm = Button(footer, Loc.GetString("cmu-kaban-store-purchase", ("price", product.Price)), () => Submit(new KabanRequest
        {
            Action = KabanAction.Purchase, Product = product.Id, Amount = product.Price,
            Text = _purchaseText, Category = _purchaseCategory, Confirmed = _purchaseConfirmed,
        }), primary: true);
        confirm.Name = "PurchaseSubmit";
        check.OnToggled += e => { _purchaseConfirmed = e.Pressed; RefreshConfirm(); };
        RefreshConfirm();
    }
}
