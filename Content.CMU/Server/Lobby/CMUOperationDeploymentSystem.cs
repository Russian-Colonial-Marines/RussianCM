using System.Numerics;
using Content.Server.Chat.Managers;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.Lobby;

[RegisterComponent]
public sealed partial class CMUReplacePlatoonLanguagesComponent : Component;

public sealed partial class CMUOperationDeploymentSystem : EntitySystem
{
    [Dependency] private IChatManager _chat = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private TurfSystem _turf = default!;

    // Apply after the job, origin and platoon have finished their normal language setup.
    public void ApplyLanguages(EntityUid mob, string? jobId)
    {
        if (EntityManager.System<CMUEventAccessSystem>().GetOperationRole(jobId) is not { Languages.Length: > 0 } role)
            return;
        var system = EntityManager.System<Content.Server._RMC14.Language.Systems.LanguageSystem>();
        var languages = role.Languages.Split(',');
        if (role.OnlyLanguages)
        {
            EnsureComp<CMUReplacePlatoonLanguagesComponent>(mob);
            system.SetExclusiveLanguage(mob, languages[0]);
        }
        foreach (var id in languages)
            system.AddLanguage(mob, id);
    }

    // Planet coordinates are world positions. Carrier coordinates move with the loaded grid.
    public EntityCoordinates Resolve(CMUOperationRole role, EntityCoordinates fallback)
    {
        if (role.Destination == CMUDeployment.Default)
            return fallback;

        var position = new Vector2(role.X, role.Y);
        if (role.Destination == CMUDeployment.Planet)
        {
            if (_maps.MapExists(_ticker.DefaultMap))
            {
                var point = new EntityCoordinates(_maps.GetMap(_ticker.DefaultMap), position);
                if (Valid(point))
                    return point;
            }
        }
        else
        {
            var govfor = role.Destination == CMUDeployment.GovforShip;
            var preset = _ticker.CurrentPreset ?? _ticker.Preset;
            var ship = govfor ? _round.ResolveGovforShip(preset) : _round.ResolveOpforShip(preset);
            if (!string.IsNullOrEmpty(ship) &&
                _round.TryGetLoadedShipGrids(ship, govfor ? "govfor" : "opfor", out var grids))
            {
                foreach (var grid in grids)
                {
                    var point = new EntityCoordinates(grid, position);
                    if (Exists(grid) && Valid(point))
                        return point;
                }
            }
        }

        _chat.SendAdminAlert(Loc.GetString("cmu-operation-fallback", ("job", role.Job)));
        return fallback;
    }

    public bool Valid(EntityCoordinates point) =>
        _turf.TryGetTileRef(point, out var tile) && !_turf.IsSpace(tile.Value) &&
        !_turf.IsTileBlocked(tile.Value, CollisionGroup.Impassable);
}
