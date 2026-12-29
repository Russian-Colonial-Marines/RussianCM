using System.Linq;
using Content.Client.CMU14.Lobby;
using Content.Client.CMU14.UserInterface.Options;
using Content.Client.Gameplay;
using Content.Client.Info;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.IntegrationTests.Fixtures;
using Content.Server.GameTicking;
using Content.Shared.Audio.Events;
using Content.Shared.CCVar;
using Content.Shared.CMU14.CCVar;
using Robust.Client.Input;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CMUWelcomeCinematicTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Fresh = true, Dirty = true };

    [Test]
    public async Task WelcomeWaitsForSetupAndRulesAndOnlyPlaysOncePerConnection()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var states = Client.ResolveDependency<IStateManager>();
        var config = Client.ResolveDependency<IConfigurationManager>();
        var controller = ui.GetUIController<CMUWelcomeUIController>();
        var net = Client.ResolveDependency<IClientNetManager>();
        var user = Pair.Player!.Name;
        CMUWelcomeCinematic film = null!;
        Button skip = null!;
        Button replay = null!;

        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Not.Null);
            film = controller.Film!;
            controller.FrameUpdate(new FrameEventArgs(4));
            Assert.That(film.VisibleInTree, Is.False);
            Assert.That(film.PositionSeconds, Is.Zero);
            ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().Single().Close();

            controller.FrameUpdate(new FrameEventArgs(0));
            Assert.That(film.VisibleInTree, Is.True);
            controller.FrameUpdate(new FrameEventArgs(2));
            Assert.That(film.PositionSeconds, Is.EqualTo(2));
            controller.Play();
            Assert.That(controller.Film, Is.SameAs(film));

            var rules = new RulesPopup { Timer = 10 };
            ui.WindowRoot.AddChild(rules);
            controller.FrameUpdate(new FrameEventArgs(20));
            Assert.That(film.VisibleInTree, Is.False);
            Assert.That(film.PositionSeconds, Is.EqualTo(2));
            Assert.That(rules.VisibleInTree, Is.True);
            rules.Orphan();
            controller.FrameUpdate(new FrameEventArgs(0));
            Assert.That(film.VisibleInTree, Is.True);

            ui.ReleaseKeyboardFocus();
            PressKey(Keyboard.Key.Space);
            controller.FrameUpdate(new FrameEventArgs(CMUWelcomeTimeline.Duration));
            Assert.That(film.PositionSeconds, Is.EqualTo(2));
            PressKey(Keyboard.Key.Space);
            controller.FrameUpdate(new FrameEventArgs(0));
            var bar = film.Children.OfType<WrapContainer>().Single();
            ui.SetHovered(bar.Children.OfType<Button>().First());
            controller.FrameUpdate(new FrameEventArgs(6));
            Assert.That(bar.VisibleInTree, Is.True);
            ui.SetHovered(null);
            controller.FrameUpdate(new FrameEventArgs(9));
            Assert.That(bar.VisibleInTree, Is.False);
            Assert.That(Descendants(film).OfType<Button>().Single(b => b.Text == Loc.GetString("cmu-welcome-skip")).VisibleInTree,
                Is.True);
            PressKey(Keyboard.Key.Space);
            controller.FrameUpdate(new FrameEventArgs(0));
            Assert.That(bar.VisibleInTree, Is.True);
            PressKey(Keyboard.Key.Space);
            controller.FrameUpdate(new FrameEventArgs(0));
            controller.FrameUpdate(new FrameEventArgs(CMUWelcomeTimeline.Duration));
            Assert.That(controller.Film, Is.Null);
            Assert.That(film.IsInsideTree, Is.False);
            replay = Descendants(ui.ActiveScreen!).OfType<Button>().Single(b => b.Text == Loc.GetString("cmu-welcome-replay"));
        });

        await Click(replay);
        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Not.Null.And.Not.SameAs(film));
            film = controller.Film!;
            skip = Descendants(film).OfType<Button>().Single(b => b.Text == Loc.GetString("cmu-welcome-skip"));
        });
        await Click(skip);
        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Null);
            Assert.That(film.IsInsideTree, Is.False);
            Assert.That(states.CurrentState, Is.TypeOf<LobbyState>());
            controller.Play();
            film = controller.Film!;
            states.RequestStateChange<GameplayState>();
            Assert.That(controller.Film, Is.Null);
            Assert.That(film.IsInsideTree, Is.False);
            states.RequestStateChange<LobbyState>();
            Assert.That(controller.Film, Is.Null, "Returning at round end must not replay the film.");
        });

        await Reconnect();
        CheckBox autoplay = null!;
        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Not.Null, "A new connection must be eligible again.");
            ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().SingleOrDefault()?.Close();
            controller.FrameUpdate(new FrameEventArgs(0));
            autoplay = Descendants(controller.Film!).OfType<CheckBox>().Single();
        });
        try
        {
            await Click(autoplay);
            await Client.WaitAssertion(() => Assert.That(config.GetCVar(CMUWelcomeCVars.Autoplay), Is.False));
            await Reconnect();
            await Client.WaitAssertion(() =>
            {
                Assert.That(states.CurrentState, Is.TypeOf<LobbyState>());
                Assert.That(controller.Film, Is.Null);
                ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().SingleOrDefault()?.Close();
                controller.Play();
                Assert.That(controller.Film, Is.Not.Null, "Opting out still permits manual replay.");
                ui.ReleaseKeyboardFocus();
                PressKey(Keyboard.Key.Escape);
                Assert.That(controller.Film, Is.Null);
            });
        }
        finally
        {
            await Client.WaitPost(() => config.SetCVar(CMUWelcomeCVars.Autoplay, true));
        }

        async Task Reconnect()
        {
            await Client.WaitPost(() => net.ClientDisconnect("Welcome film test"));
            await Pair.RunTicksSync(20);
            await Client.WaitAssertion(() => Assert.That(controller.Film, Is.Null));
            Client.SetConnectTarget(Server);
            await Client.WaitPost(() => net.ClientConnect(null!, 0, user));
            await Pair.RunTicksSync(20);
        }
    }

    [Test]
    public async Task WelcomeControlsOpenRulesAndLeadToRolePreferences()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var config = Client.ResolveDependency<IConfigurationManager>();
        var controller = ui.GetUIController<CMUWelcomeUIController>();
        CMUWelcomeCinematic film = null!;
        Button roles = null!;
        AudioComponent track = null!;
        var normalVolume = 0f;

        // A known long clip as the background track keeps the test independent of the random playlist.
        await Server.WaitPost(() => Server.EntMan.EntityNetManager.SendSystemNetworkMessage(
            new LobbyPlaylistChangedEvent([CMUWelcomeCinematic.Soundtrack])));
        await Pair.RunTicksSync(5);

        await Client.WaitAssertion(() =>
        {
            track = Client.EntMan.EntityQuery<AudioComponent>()
                .Single(audio => audio.FileName == CMUWelcomeCinematic.Soundtrack);
            normalVolume = track.Params.Volume;
            ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().Single().Close();
            controller.FrameUpdate(new FrameEventArgs(0));
            film = controller.Film!;
            Assert.That(track.Params.Volume, Is.LessThan(normalVolume));
            roles = Find("cmu-welcome-roles");
            Assert.That(roles.VisibleInTree, Is.False);
        });

        await Press("cmu-welcome-pause");
        await Press("server-info-rules-button");
        await Client.WaitAssertion(() =>
        {
            controller.FrameUpdate(new FrameEventArgs(1));
            Assert.That(film.VisibleInTree, Is.False);
            Assert.That(track.Params.Volume, Is.EqualTo(normalVolume).Within(0.01f));
            ui.WindowRoot.Children.OfType<RulesAndInfoWindow>().Single().Close();
            controller.FrameUpdate(new FrameEventArgs(1));
            Assert.That(film.VisibleInTree, Is.True);
            Assert.That(film.Paused, Is.True);
        });

        await Press("cmu-welcome-sound-on");
        await Client.WaitAssertion(() => Assert.That(config.GetCVar(CMUWelcomeCVars.Sound), Is.False));
        await Press("cmu-welcome-sound-off");
        await Client.WaitAssertion(() => Assert.That(config.GetCVar(CMUWelcomeCVars.Sound), Is.True));
        await Press("cmu-welcome-resume");
        await Client.WaitAssertion(() =>
        {
            controller.FrameUpdate(new FrameEventArgs(0));
            controller.FrameUpdate(new FrameEventArgs(CMUWelcomeTimeline.RoleChoice - film.PositionSeconds - 0.5f));
            Assert.That(roles.VisibleInTree, Is.False);
            controller.FrameUpdate(new FrameEventArgs(0.51f));
            Assert.That(roles.VisibleInTree, Is.True);
            Assert.That(track.Params.Volume, Is.LessThan(normalVolume));
        });
        await Click(roles);
        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Null);
            Assert.That(ui.ActiveScreen, Is.TypeOf<LobbyGui>());
            Assert.That(((LobbyGui) ui.ActiveScreen!).CharacterSetupState.VisibleInTree, Is.True);
            Assert.That(track.Params.Volume, Is.EqualTo(normalVolume).Within(0.01f));
        });

        Button Find(string key) => Descendants(film).OfType<Button>().Single(b => b.Text == Loc.GetString(key));

        async Task Press(string key)
        {
            Button button = null!;
            await Client.WaitAssertion(() => button = Find(key));
            await Click(button);
        }
    }

    [Test]
    public async Task WelcomeRoleButtonFollowsLateJoinAvailabilityWithoutJoining()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var controller = ui.GetUIController<CMUWelcomeUIController>();
        Button roles = null!;
        await Client.WaitAssertion(() =>
        {
            ui.WindowRoot.Children.OfType<CmuUiSetupWindow>().Single().Close();
            controller.FrameUpdate(new FrameEventArgs(0));
            controller.FrameUpdate(new FrameEventArgs(CMUWelcomeTimeline.RoleChoice));
            roles = Descendants(controller.Film!).OfType<Button>()
                .Single(b => b.Text == Loc.GetString("cmu-welcome-roles"));
        });

        await Server.WaitPost(() => Server.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(10);
        await SetClosed(true);
        await SetClosed(false);
        await Click(roles);
        JoinRoundWindow picker = null!;
        await Client.WaitAssertion(() =>
        {
            Assert.That(controller.Film, Is.Null);
            Assert.That(ui.ActiveScreen, Is.TypeOf<LobbyGui>());
            picker = ui.WindowRoot.Children.OfType<JoinRoundWindow>().Single();
            Assert.That(picker.VisibleInTree, Is.True);
        });

        // Leave with the picker open, while the client is tearing down the round systems.
        var net = Client.ResolveDependency<IClientNetManager>();
        await Client.WaitPost(() => net.ClientDisconnect("Disconnect from welcome role picker"));
        await Pair.RunTicksSync(20);
        await Client.WaitAssertion(() =>
        {
            Assert.That(net.IsConnected, Is.False);
            Assert.That(picker.IsInsideTree, Is.False);
            Assert.That(controller.Film, Is.Null);
        });

        async Task SetClosed(bool closed)
        {
            await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.GameDisallowLateJoins, closed));
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() =>
            {
                controller.FrameUpdate(new FrameEventArgs(0));
                Assert.That(roles.VisibleInTree, Is.EqualTo(!closed));
            });
        }
    }

    [Test]
    public async Task WelcomeAssetsAndSubtitleBoundariesMatchTheMix()
    {
        await Client.WaitAssertion(() =>
        {
            var cache = Client.ResolveDependency<IResourceCache>();
            var mix = cache.GetResource<AudioResource>(CMUWelcomeCinematic.Soundtrack, false);
            Assert.That(mix.AudioStream.Length.TotalSeconds, Is.EqualTo(CMUWelcomeTimeline.Duration).Within(0.1));
            var shots = CMUWelcomeTimeline.Shots;
            var captions = CMUWelcomeTimeline.Subtitles;
            Assert.That(shots[0].Start, Is.Zero);
            Assert.That(CMUWelcomeTimeline.SubtitleAt(0), Is.EqualTo(-1));
            Assert.That(CMUWelcomeTimeline.SubtitleAt(CMUWelcomeTimeline.EndCard), Is.EqualTo(-1));
            Assert.That(CMUWelcomeTimeline.EndCard, Is.InRange(CMUWelcomeTimeline.RoleChoice, CMUWelcomeTimeline.Duration));
            Assert.That(shots.Any(shot => shot.Start == CMUWelcomeTimeline.RoleChoice), Is.True);
            foreach (var label in new[] { "title", "frontier", "time", "perspective", "community", "choices", "welcome", "before", "after" })
            {
                var key = "cmu-welcome-" + label;
                Assert.That(Loc.GetString(key), Is.Not.Empty.And.Not.EqualTo(key));
            }

            for (var i = 0; i < shots.Length; i++)
            {
                var shot = shots[i];
                var end = CMUWelcomeTimeline.EndOf(i);
                Assert.That(end, Is.GreaterThan(shot.Start));
                Assert.That(CMUWelcomeTimeline.ShotAt(shot.Start), Is.EqualTo(i));
                Assert.That(CMUWelcomeTimeline.ShotAt(end - 0.01f), Is.EqualTo(i));
                Assert.That(shot.X, Is.InRange(0f, 1f));
                Assert.That(shot.Y, Is.InRange(0f, 1f));
                Assert.That(shot.Dissolve, Is.InRange(0f, end - shot.Start));
                Assert.That(cache.TryGetResource<TextureResource>(CMUWelcomeCinematic.Art + shot.Image + ".webp", out _), Is.True);
            }

            Assert.That(cache.TryGetResource<TextureResource>(CMUWelcomeCinematic.Art + "shuttle.webp", out _), Is.True);
            for (var i = 0; i < captions.Length; i++)
            {
                var cue = captions[i];
                Assert.That(CMUWelcomeTimeline.SubtitleAt(cue.Start), Is.EqualTo(i));
                Assert.That(cue.End, Is.GreaterThan(cue.Start));
                var next = i + 1 < captions.Length ? captions[i + 1].Start : CMUWelcomeTimeline.EndCard;
                Assert.That(cue.End, Is.LessThanOrEqualTo(next));
                Assert.That(CMUWelcomeTimeline.SubtitleAt(cue.End - 0.001f), Is.EqualTo(i));
                Assert.That(CMUWelcomeTimeline.SubtitleAt(cue.End), Is.Not.EqualTo(i));
                if (next > cue.End)
                    Assert.That(CMUWelcomeTimeline.SubtitleAt((cue.End + next) / 2), Is.EqualTo(-1));
                Assert.That(Loc.GetString(cue.Key), Is.Not.Empty.And.Not.EqualTo(cue.Key));
            }
        });
    }

    private void PressKey(Keyboard.Key key)
    {
        var input = Client.ResolveDependency<IInputManager>();
        var down = new KeyEventArgs(key, false, false, false, false, false, 0);
        input.KeyDown(down);
        input.KeyUp(new KeyEventArgs(key, false, false, false, false, false, 0));
        Assert.That(down.Handled, Is.True);
    }

    private async Task Click(Control control)
    {
        var point = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                key, point, true, default, default));
        await Pair.RunTicksSync(2);
    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }
}
