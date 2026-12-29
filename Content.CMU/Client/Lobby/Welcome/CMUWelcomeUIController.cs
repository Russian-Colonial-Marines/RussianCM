using Content.Client.Gameplay;
using Content.Client.Info;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Shared.CMU14.CCVar;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CMUWelcomeUIController : UIController,
    IOnStateEntered<LobbyState>, IOnStateExited<LobbyState>, IOnStateEntered<GameplayState>
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IClientNetManager _net = default!;

    private bool _arriving;
    internal CMUWelcomeCinematic? Film { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        _net.Connected += (_, _) => _arriving = true;
    }

    public void OnStateEntered(LobbyState state)
    {
        if (_arriving && _cfg.GetCVar(CMUWelcomeCVars.Autoplay))
            Play();

        _arriving = false;
    }

    // A reconnect straight into a body consumes the arrival too.
    public void OnStateEntered(GameplayState state) => _arriving = false;

    public void OnStateExited(LobbyState state) => Stop();

    internal void Play()
    {
        if (Film != null || UIManager.ActiveScreen is not LobbyGui lobby)
            return;

        Film = new CMUWelcomeCinematic(Stop) { Visible = !Covered() };
        LayoutContainer.SetAnchorPreset(Film, LayoutContainer.LayoutPreset.Wide);
        lobby.AddChild(Film);
    }

    private void Stop()
    {
        Film?.Orphan();
        Film = null;
    }

    public override void FrameUpdate(FrameEventArgs args)
    {
        if (Film is not { } film)
            return;

        // Rules can arrive after lobby startup. Leave both their timer and the setup dialog alone.
        film.Visible = !Covered();
        if (film.Advance(args.DeltaSeconds))
            Stop();
    }

    private bool Covered()
    {
        foreach (var window in UIManager.WindowRoot.Children)
        {
            if (window is (BaseWindow or RulesPopup) && window.VisibleInTree)
                return true;
        }

        foreach (var popup in UIManager.ModalRoot.Children)
        {
            if (popup.VisibleInTree)
                return true;
        }

        return false;
    }
}
