using System.Numerics;
using Content.Client.Audio;
using Content.Client.Lobby.UI;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Systems.Info;
using Content.Shared.CCVar;
using Content.Shared.CMU14.CCVar;
using Robust.Client.Audio;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Configuration;

namespace Content.Client.CMU14.Lobby;

internal sealed partial class CMUWelcomeCinematic : Control
{
    internal const string Soundtrack = "/Audio/CMU14/Lobby/Welcome/frontier.ogg";

    [Dependency] private IAudioManager _audio = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IInputManager _input = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly Action _stop;
    private readonly ContentAudioSystem _music;
    private readonly BoxContainer _actions;
    private readonly WrapContainer _controls;
    private readonly Button _role;
    private readonly Button _pause;
    private readonly Button _sound;
    private readonly Button _skip;
    private IAudioSource? _source;
    private float _gain = -1;
    private float _lastCursor;
    private Vector2 _lastMouse;
    private float _lastInput;
    private float _chrome = 1;
    private bool _started;
    private bool _running;
    private bool _closing;
    private bool _muted;

    internal float PositionSeconds { get; private set; }
    internal bool Paused { get; private set; }

    public CMUWelcomeCinematic(Action stop)
    {
        IoCManager.InjectDependencies(this);
        _music = IoCManager.Resolve<IEntityManager>().System<ContentAudioSystem>();
        _stop = stop;
        MouseFilter = MouseFilterMode.Stop;
        RectClipContent = true;
        _muted = !_cfg.GetCVar(CMUWelcomeCVars.Sound);
        LoadFilm();

        _actions = new BoxContainer
        {
            VerticalAlignment = VAlignment.Top,
            HorizontalAlignment = HAlignment.Right,
            Margin = new Thickness(12),
            SeparationOverride = 10,
        };
        AddChild(_actions);
        _role = MakeButton("cmu-welcome-roles", () =>
        {
            if (Parent is not LobbyGui lobby || !lobby.CanChooseWelcomeRole)
                return;

            _stop();
            lobby.ChooseWelcomeRole();
        });
        _role.Visible = false;
        _actions.AddChild(_role);
        _skip = MakeButton("cmu-welcome-skip", _stop);
        _actions.AddChild(_skip);

        _controls = new WrapContainer
        {
            VerticalAlignment = VAlignment.Bottom,
            Justification = WrapContainer.ItemJustification.Center,
            Margin = new Thickness(10, 10, 10, 14),
            SeparationOverride = 10,
            CrossSeparationOverride = 4,
        };
        AddChild(_controls);
        _pause = MakeButton("cmu-welcome-pause", TogglePause);
        _sound = MakeButton(SoundLabel, ToggleSound);
        _controls.AddChild(_pause);
        _controls.AddChild(_sound);
        _controls.AddChild(MakeButton("server-info-rules-button",
            () => UserInterfaceManager.GetUIController<InfoUIController>().OpenWindow()));
        var autoplay = new CheckBox
        {
            Text = Loc.GetString("cmu-welcome-autoplay"),
            Pressed = _cfg.GetCVar(CMUWelcomeCVars.Autoplay),
            VerticalAlignment = VAlignment.Center,
        };
        autoplay.OnToggled += args =>
        {
            _cfg.SetCVar(CMUWelcomeCVars.Autoplay, args.Pressed);
            _cfg.SaveToFile();
        };
        _controls.AddChild(autoplay);
    }

    private static Button MakeButton(string key, Action press)
    {
        var button = new Button
        {
            Text = Loc.GetString(key),
            MinHeight = 34,
            MinWidth = 105,
            StyleClasses = { StyleNano.StyleClassCrtCommandCell },
        };
        button.OnPressed += _ => press();
        return button;
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        _input.FirstChanceOnKeyEvent += OnKey;
    }

    protected override void ExitedTree()
    {
        _input.FirstChanceOnKeyEvent -= OnKey;
        _source?.Dispose();
        _source = null;
        _music.SetWelcomePlaying(false);
        base.ExitedTree();
    }

    private void OnKey(KeyEventArgs args, KeyEventType type)
    {
        if (args.Handled || type != KeyEventType.Down || !VisibleInTree || UserInterfaceManager.KeyboardFocused != null)
            return;

        switch (args.Key)
        {
            case Keyboard.Key.Escape:
                args.Handle();
                _stop();
                break;
            case Keyboard.Key.Space:
                args.Handle();
                TogglePause();
                break;
        }
    }

    private void TogglePause()
    {
        Paused = !Paused;
        _pause.Text = Loc.GetString(Paused ? "cmu-welcome-resume" : "cmu-welcome-pause");
    }

    private string SoundLabel => _muted ? "cmu-welcome-sound-off" : "cmu-welcome-sound-on";

    private void ToggleSound()
    {
        _muted = !_muted;
        _cfg.SetCVar(CMUWelcomeCVars.Sound, !_muted);
        _cfg.SaveToFile();
        _sound.Text = Loc.GetString(SoundLabel);
    }

    /// <summary>Only run the clock while the film is visible. A manual pause survives a dialog.</summary>
    internal bool Advance(float seconds)
    {
        var play = VisibleInTree && !Paused;
        if (play && _running)
            PositionSeconds += seconds;

        UpdateAudio(play);
        _running = play;

        if (PositionSeconds >= CMUWelcomeTimeline.Duration)
            return true;

        if (!_closing && PositionSeconds >= CMUWelcomeTimeline.RoleChoice)
        {
            _closing = true;
            _skip.Text = Loc.GetString("cmu-welcome-finish");
        }

        if (_closing)
            _role.Visible = Parent is LobbyGui { CanChooseWelcomeRole: true };

        if (VisibleInTree)
            UpdateControls();

        return false;
    }

    private void UpdateControls()
    {
        var mouse = _input.MouseScreenPosition.Position;
        if (_closing || Paused || _cfg.GetCVar(CCVars.ReducedMotion) || mouse != _lastMouse || HoveringControls())
            _lastInput = PositionSeconds;

        _lastMouse = mouse;
        _chrome = 1 - CmuTransitClock.Ease((PositionSeconds - _lastInput - 3.5f) / 0.6f);
        _controls.Visible = _chrome > 0;
        _controls.Modulate = Color.White.WithAlpha(_chrome);
        // Keep the skip button discoverable even when watching without the mouse.
        _actions.Modulate = Color.White.WithAlpha(0.55f + 0.45f * _chrome);
    }

    private bool HoveringControls()
    {
        // The origin of an unlaid-out panel can coincide with an absent pointer.
        for (var hovered = UserInterfaceManager.CurrentlyHovered; hovered != null; hovered = hovered.Parent)
        {
            if (hovered == _controls || hovered == _actions)
                return true;
        }

        return false;
    }

    private void UpdateAudio(bool play)
    {
        try
        {
            if (play && !_started)
            {
                _started = true;
                if (!_resources.TryGetResource<AudioResource>(Soundtrack, out var mix))
                    return;

                _source = _audio.CreateAudioSource(mix);
                if (_source == null)
                    return;

                _source.Global = true;
            }

            if (_source == null)
                return;

            // The first decode or a long frame can leave the captions ahead of the spoken line.
            // Smooth over normal device buffering and use the frame clock on silent backends.
            if (play && _running)
            {
                var cursor = _source.PlaybackPosition;
                if (cursor > _lastCursor && MathF.Abs(cursor - PositionSeconds) > 0.1f)
                    PositionSeconds = cursor;
                _lastCursor = cursor;
            }

            var gain = _muted ? 0 : Math.Clamp(_cfg.GetCVar(CCVars.InterfaceVolume), 0, 1);
            if (_gain != gain)
                _source.Gain = _gain = gain;
            if (play != _running)
            {
                if (play)
                    _source.StartPlaying();
                else
                    _source.Pause();
            }

            _music.SetWelcomePlaying(play && gain > 0);
        }
        catch (InvalidOperationException)
        {
            // Changing audio devices can invalidate local sources. The subtitled film still runs.
            _source?.Dispose();
            _source = null;
            _music.SetWelcomePlaying(false);
        }
    }
}
