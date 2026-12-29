using System.Linq;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    // Opening the editor unsets readiness. Gun Game's join action spawns the player directly.
    internal bool CanChooseWelcomeRole => DefaultState.Visible && !Lineup.IsGunGame && _ticker != null &&
        (_ticker.IsGameStarted
            ? JoinRoundButton.Visible && !JoinRoundButton.Disabled && !_ticker.DisallowedLateJoin
            : ReadyButton.Visible && !_ticker.AreWeReady && !CharacterPreview.CharacterSetupButton.Disabled);

    internal void ChooseWelcomeRole()
    {
        if (!CanChooseWelcomeRole)
            return;

        if (_ticker!.IsGameStarted)
            RequestBriefJoin?.Invoke();
        else
            OpenDossier(false);
    }

    private void RevealFile()
    {
        CharacterSetupState.Children.OfType<CharacterSetupGui>().FirstOrDefault()?.ProfileEditor.ScanPortrait();
    }

    /// <summary>Route desktop shortcuts through the same setup screen as the character preview.</summary>
    public void OpenDossier(bool loadout)
    {
        if (!VisibleInTree)
            return;

        // Returning from chat must keep the current draft. Opening setup again would reload it.
        if (EditorHeader.Visible && !CharacterSetupState.Visible)
            ShowEditorChat(false);
        else if (!CharacterSetupState.Visible)
        {
            if (CharacterPreview.CharacterSetupButton.Disabled)
                return;

            OpenPersonnel?.Invoke();
        }

        if (!CharacterSetupState.VisibleInTree ||
            CharacterSetupState.Children.OfType<CharacterSetupGui>().FirstOrDefault() is not { } setup ||
            !setup.ProfileEditor.VisibleInTree)
            return;

        if (loadout)
            setup.ProfileEditor.OpenGlobalLoadout();
        else
            setup.ProfileEditor.SelectAssignmentTab(_ticker?.CurrentGamemodeTitle);
    }
}
