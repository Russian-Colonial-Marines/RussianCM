using Content.Client.Lobby;
using Content.Shared.CCVar;
using Robust.Shared.Audio.Components;

namespace Content.Client.Audio;

public sealed partial class ContentAudioSystem
{
    private float _welcomeOffset;

    // Keep the current playlist position and respect volume changes during the film.
    internal void SetWelcomePlaying(bool playing)
    {
        var offset = playing ? -40f : 0f;
        if (_welcomeOffset == offset)
            return;

        var delta = offset - _welcomeOffset;
        _welcomeOffset = offset;
        if (_lobbySoundtrackInfo is { MusicStreamEntityUid: var uid } && TryComp<AudioComponent>(uid, out var track))
            _audio.SetVolume(uid, track.Params.Volume + delta, track);
    }

    public bool CanStepLobbyTrack =>
        _state.CurrentState is LobbyState && _lobbySoundtrackInfo != null && _lobbyPlaylist is { Length: > 1 };

    /// <summary>Use only the active server playlist. A stopped stream must stay stopped.</summary>
    public void StepLobbyTrack(int direction)
    {
        if (!CanStepLobbyTrack || _lobbyPlaylist is not { } tracks || _lobbySoundtrackInfo == null ||
            !_configManager.GetCVar(CCVars.LobbyMusicEnabled))
            return;

        var current = Array.IndexOf(tracks, _lobbySoundtrackInfo.Filename);
        if (current < 0)
            return;

        var next = (current + Math.Sign(direction) + tracks.Length) % tracks.Length;
        EndLobbyMusic();
        PlaySoundtrack(tracks[next]);
    }
}
