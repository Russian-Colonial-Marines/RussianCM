using System.Linq;
using Content.Shared._RMC14.Language.Prototypes;
using Content.Shared.CMU14.Lobby;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUOperationEui
{
    private readonly Dictionary<string, CheckBox> _languages = new();
    private DefaultWindow? _ghostWindow;

    private void SetupDeploymentTools()
    {
        _ui.PickSpawn.OnPressed += _ => OpenSpawnMap();
        _ui.GhostOffers.OnPressed += _ => OpenGhostOffers();
        foreach (var language in _prototypes.EnumeratePrototypes<LanguagePrototype>()
                     .Where(l => !l.IsInvisibleLanguage).OrderBy(l => l.Name))
        {
            var label = _localization.TryGetString(language.Name, out var name) ? name : language.Name;
            var box = new CheckBox { Text = label, ToolTip = language.ID };
            _languages.Add(language.ID, box);
            _ui.Languages.AddChild(box);
        }
        _ui.LanguageSearch.OnTextChanged += _ =>
        {
            var text = _ui.LanguageSearch.Text.Trim();
            foreach (var (id, box) in _languages)
                box.Visible = id.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                    box.Text?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
        };
        _ui.SpawnPoints.OnItemSelected += e =>
        {
            if (e.Id <= 0 || e.Id > _state.Points.Count)
                return;
            SetSpawnPoint(_state.Points[e.Id - 1]);
        };
    }

    private void SetSpawnPoint(CMUDraftPoint point)
    {
        _ui.Destination.SelectId((int) point.Destination);
        _ui.PosX.Text = point.X.ToString(Invariant);
        _ui.PosY.Text = point.Y.ToString(Invariant);
        UpdateDestination();
    }

    private void SetLanguages(CMUOperationRole role)
    {
        _ui.OnlyLanguages.Pressed = role.OnlyLanguages;
        _ui.LanguageSearch.SetText("", invokeEvent: true);
        var ids = role.Languages.Split(',');
        foreach (var (id, box) in _languages)
            box.Pressed = ids.Contains(id);
    }

    private string Languages() => string.Join(",", _languages.Where(pair => pair.Value.Pressed).Select(pair => pair.Key));

    private void UpdateSpawnPoints()
    {
        _ui.SpawnPoints.Clear();
        _ui.SpawnPoints.Visible = _state.Pve;
        _ui.SpawnPoints.Disabled = _state.Points.Count == 0;
        _ui.SpawnPoints.AddItem(Loc.GetString(_state.Points.Count == 0 ? "cmu-pve-no-points" : "cmu-pve-pick-point"), 0);
        _ui.SpawnPoints.SelectId(0);
        for (var i = 0; i < _state.Points.Count; i++)
        {
            var point = _state.Points[i];
            var where = Loc.GetString($"cmu-operation-place-{(int) point.Destination}");
            _ui.SpawnPoints.AddItem($"{where}  /  {point.Name}", i + 1);
        }
    }

    private void OpenGhostOffers()
    {
        if (_ghostWindow != null)
        {
            _ghostWindow.MoveToFront();
            return;
        }
        var window = _ghostWindow = new DefaultWindow { Title = Loc.GetString("cmu-pve-ghost-offers"), MinSize = new(495, 400) };
        window.OnClose += () => _ghostWindow = null;
        var list = new ItemList { VerticalExpand = true };
        var picker = new OptionButton { HorizontalExpand = true, MaxWidth = 235 };
        var players = _state.Players;
        for (var i = 0; i < players.Count; i++)
            picker.AddItem(players[i].Name, i);
        if (players.Count > 0)
            picker.SelectId(0);
        picker.OnItemSelected += args => picker.SelectId(args.Id);
        var reserve = new CMUActionButton { Text = Loc.GetString("cmu-pve-reserve"), Disabled = true, Primary = true };
        var release = new CMUActionButton { Text = Loc.GetString("cmu-pve-release"), Disabled = true };
        foreach (var offer in _state.GhostOffers)
        {
            var who = offer.Reserved == null ? "" : "  ·  " + (players.FirstOrDefault(p => p.Id == offer.Reserved)?.Name ??
                Loc.GetString("cmu-pve-offline"));
            list.AddItem($"#{offer.Id}  {Short(offer.Label, 30)}{who}", metadata: offer).TooltipText = offer.Label;
        }
        CMUGhostOffer? selected = null;
        list.OnItemSelected += e =>
        {
            selected = list[e.ItemIndex].Metadata as CMUGhostOffer;
            reserve.Disabled = selected == null || players.Count == 0;
            release.Disabled = selected?.Reserved == null;
        };
        void Set(bool assign)
        {
            if (selected == null)
                return;
            SendMessage(new CMUOperationMessage(CMUOperationAction.ReserveGhost)
            {
                GhostRole = selected.Id, Player = assign ? players[picker.SelectedId].Id : null,
            });
            window.Close();
        }
        reserve.OnPressed += _ => Set(true);
        release.OnPressed += _ => Set(false);
        var column = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, Margin = new Thickness(12), SeparationOverride = 8 };
        window.Contents.AddChild(column);
        column.AddChild(new RichTextLabel { Text = Loc.GetString(_state.GhostOffers.Count == 0 ?
            "cmu-pve-ghost-empty" : "cmu-pve-ghost-help"), MaxWidth = 450 });
        column.AddChild(list);
        column.AddChild(new BoxContainer { SeparationOverride = 5, Children = { picker, reserve, release } });
        window.OpenCentered();
    }
}
