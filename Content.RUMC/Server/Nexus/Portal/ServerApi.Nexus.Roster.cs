using System.Linq;
using Content.Server._RMC14.Mentor;
using Content.Server.GameTicking;
using Content.Shared._RuMC14.Kaban;
using Content.Shared.Administration;
using Content.Shared.Roles;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private MentorManager _portalMentors = default!;

    internal static (bool Admin, bool Mentor) PortalRosterFlags(AdminData viewer, AdminData? subject, bool mentor)
    {
        if (!viewer.HasFlag(AdminFlags.AdminWho) || subject is { Stealth: true } or { Active: false })
            return (false, false);

        return (subject?.HasFlag(AdminFlags.Admin) == true, mentor);
    }

    // Called on the simulation thread. Return only detached values, never live session objects.
    private object PortalRoster(NexusStaffAccess viewer)
    {
        var departments = _prototypeManager.EnumeratePrototypes<DepartmentPrototype>()
            .Where(d => d.Primary && d.IsCM && !d.Hidden && !d.EditorHidden)
            .SelectMany(d => d.Roles.Select(role => (role.Id, Department: d)))
            .ToLookup(pair => pair.Id, pair => pair.Department);
        var mentors = _portalMentors.GetActiveMentors().ToHashSet();
        var players = _playerManager.Sessions.OrderBy(p => p.UserId.UserId).Select(session =>
        {
            var flags = PortalRosterFlags(viewer.Data, _adminManager.GetAdminData(session, includeDeAdmin: true),
                mentors.Contains(session));
            var details = NexusLiveProfile(viewer, session.UserId, out var job);
            string? character = null;
            string? role = null;
            string? team = null;
            if (job != null)
            {
                // Team is the public faction of a selectable job. Do not query hidden allegiances.
                var factions = departments[job.ID].Where(d => KabanJobCatalog.Presets(d, job).Any())
                    .Select(d => d.Faction).Distinct().Take(2).ToArray();
                if (factions.Length != 0)
                {
                    character = details.Character;
                    role = details.Role;
                    if (factions.Length == 1 && !string.IsNullOrWhiteSpace(factions[0]))
                        team = factions[0];
                }
            }

            return new
            {
                id = session.UserId.UserId,
                account = session.Name,
                character,
                role,
                team,
                admin = flags.Admin,
                mentor = flags.Mentor,
            };
        }).ToArray();

        return new { round = _entityManager.System<GameTicker>().RoundId, players };
    }
}
