using System.Linq;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Shared.Network;
using Robust.Shared.ContentPack;
using Robust.Shared.Utility;
using Robust.Shared.Enums;
using Robust.Shared.Player;

namespace Content.Server.Administration.Managers;

public sealed partial class AdminManager
{
    private const AdminFlags Required = AdminFlags.Admin | AdminFlags.Round | AdminFlags.Spawn;
    private const AdminFlags OperationTools = Required | AdminFlags.Fun | AdminFlags.Mapping |
        AdminFlags.AdminGhost | AdminFlags.GhostSenses | AdminFlags.FreeZoom | AdminFlags.PlayerList;

    // Keep the exact registration, so revocation can never restore stale database permissions after a reload.
    private readonly Dictionary<ICommonSession, (AdminData Temporary, AdminData? Original)> _gameMasters = new();

    public bool IsGameMaster(ICommonSession session) =>
        _gameMasters.TryGetValue(session, out var entry) && GetAdminData(session) == entry.Temporary;

    public bool CanAppoint(ICommonSession session) =>
        GetAdminData(session)?.HasFlag(Required) == true && !IsGameMaster(session);

    private readonly Dictionary<NetUserId, (string Name, AdminFlags Flags)> _persistentGms = new();
    private static readonly ResPath GmFolder = new("/CMUPveGameMasters");

    public bool IsStandingGm(NetUserId id) => _persistentGms.ContainsKey(id);
    public IEnumerable<(NetUserId Id, string Name)> StandingGms =>
        _persistentGms.Select(p => (p.Key, p.Value.Name));

    private void LoadStandingGms()
    {
        // Minimal IoC graphs can inject the manager before game CVars are registered.
        if (!_cfg.IsCVarRegistered(CCVars.CMUPveLobby.Name) || !_cfg.GetCVar(CCVars.CMUPveLobby))
            return;
        var data = _res.UserData;
        data.CreateDir(GmFolder);
        foreach (var file in data.DirectoryEntries(GmFolder))
        {
            if (!Guid.TryParse(file, out var id) || !data.TryReadAllText(GmFolder / file, out var contents))
                continue;
            var lines = contents.Split('\n');
            if (lines.Length != 2 || !Enum.TryParse<AdminFlags>(lines[1], out var flags) || (flags & Required) != Required)
                continue;
            _persistentGms[new NetUserId(id)] = (lines[0], flags & OperationTools);
        }
    }

    private async void RestoreStandingGm(ICommonSession player)
    {
        if (!IsStandingGm(player.UserId))
            return;
        // A suspended account is returned as a non-admin by the usual admin lookup.
        try
        {
            var db = await _dbManager.GetAdminDataForAsync(player.UserId);
            if (db is { Suspended: true } or { Deadminned: true })
                return;
        }
        catch (Exception)
        {
            return;
        }

        if (player.Status != SessionStatus.InGame ||
            !_cfg.GetCVar(CCVars.CMUPveLobby) || !_persistentGms.TryGetValue(player.UserId, out var saved) ||
            IsGameMaster(player) || GetAdminData(player, true) is { Active: false } || CMUIsIngameAdmin(player))
            return;
        GrantGameMaster(player, saved.Flags);
    }

    public bool RevokeStandingGm(ICommonSession actor, NetUserId player)
    {
        if (!CanAppoint(actor) || !IsStandingGm(player))
            return false;
        try
        {
            _res.UserData.Delete(GmFolder / player.ToString());
        }
        catch (Exception)
        {
            return false;
        }
        _persistentGms.Remove(player);
        if (_playerManager.TryGetSessionById(player, out var target))
            RevokeGameMaster(target);
        return true;
    }

    public bool SetGameMaster(ICommonSession actor, ICommonSession target, bool appoint, bool standing = false)
    {
        if (!CanAppoint(actor) || actor == target || target.Status != SessionStatus.InGame)
            return false;

        if (!appoint)
            return IsStandingGm(target.UserId) ? RevokeStandingGm(actor, target.UserId) : RevokeGameMaster(target);

        if (IsGameMaster(target) && !standing || IsStandingGm(target.UserId) ||
            GetAdminData(target, true) is { Active: false } || CMUIsIngameAdmin(target))
            return false;
        var flags = GetAdminData(actor)!.Flags & OperationTools;
        if (standing)
        {
            if (!_cfg.GetCVar(CCVars.CMUPveLobby))
                return false;
            try
            {
                var files = _res.UserData;
                files.CreateDir(GmFolder);
                files.WriteAllText(GmFolder / target.UserId.ToString(), $"{target.Name}\n{flags}");
            }
            catch (Exception)
            {
                return false;
            }
            _persistentGms[target.UserId] = (target.Name, flags);
        }
        GrantGameMaster(target, flags);
        return true;
    }

    private void GrantGameMaster(ICommonSession target, AdminFlags flags)
    {
        var original = IsGameMaster(target) ? _gameMasters[target].Original : GetAdminData(target, true);
        var data = new AdminData
        {
            Active = true,
            Title = Loc.GetString("cmu-operation-gm"),
            Flags = (original?.Flags ?? AdminFlags.None) | (flags & OperationTools),
            Stealth = original?.Stealth ?? false,
        };
        _gameMasters[target] = (data, original);
        if (_admins.TryGetValue(target, out var existing))
            existing.Data = data;
        else
            _admins.Add(target, new AdminReg(target, data));

        SendPermsChangedEvent(target);
        UpdateAdminStatus(target);
        _chat.DispatchServerMessage(target, Loc.GetString(IsStandingGm(target.UserId)
            ? "cmu-pve-standing-granted" : "cmu-operation-appointed"));
    }

    public void ClearGameMasters()
    {
        foreach (var session in _gameMasters.Keys.ToArray())
            if (!IsStandingGm(session.UserId) || !_cfg.GetCVar(CCVars.CMUPveLobby))
                RevokeGameMaster(session);
    }

    private bool RevokeGameMaster(ICommonSession session)
    {
        if (!_gameMasters.Remove(session, out var entry) ||
            !_admins.TryGetValue(session, out var current) || current.Data != entry.Temporary)
            return false;

        if (entry.Original == null)
            _admins.Remove(session);
        else
            current.Data = entry.Original;

        _cmuIngameAdmins.Remove(session.UserId);
        SendPermsChangedEvent(session);
        UpdateAdminStatus(session);
        _chat.DispatchServerMessage(session, Loc.GetString("cmu-operation-revoked"));
        return true;
    }
}
