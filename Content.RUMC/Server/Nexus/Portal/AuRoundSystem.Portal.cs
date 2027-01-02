using System.Linq;
using Content.Server.GameTicking.Presets;

namespace Content.Server.CMU14.Round;

public sealed partial class AuRoundSystem
{
    // A native vote/restart invalidates this generation. Never start the new preset with the old map.
    private int? _portalWaitingGeneration;
    internal bool PortalNeedsPlanet => _portalWaitingGeneration == _voteSequenceId && _selectedPlanet == null;

    // The generation stays running after all its votes have finished.
    internal bool PortalVotePending => _voteSequenceRunning && (_selectedPreset == null || _voteManager.ActiveVotes.Any());

    // A forced choice invalidates all callbacks and dependent platoon/ship votes.
    internal void SelectPortalPreset(GamePresetPrototype preset, string? planet)
    {
        StopVoteSequence();
        _state.Reset();
        SelectedPlanetMap = null;
        EntityManager.System<PlatoonSpawnRuleSystem>().ClearLobbyPlatoons();
        _gameTicker.SetGamePreset(preset, resetDelay: 1);
        _portalWaitingGeneration = planet == null ? _voteSequenceId : null;
        if (planet == null)
            return;

        if (!SetPlanet(planet))
            throw new InvalidOperationException("Validated planet is no longer registered");

        _voteSequenceRunning = true;
        StartPlatoonVotes(_voteSequenceId);
    }
}
