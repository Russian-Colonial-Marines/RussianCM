using System.Threading.Tasks;
using Content.Server._RuMC14.Kaban;

namespace Content.Server.Database;

public partial interface IServerDbManager
{
    Task<KabanDiscordRole?> KabanClaimDiscord(string lease, long now);
    Task<bool> KabanRecordDiscord(Guid user, Guid delivery, string lease, string role, bool complete, long now);
    Task<bool> KabanFailDiscord(Guid user, Guid delivery, string lease, string error, bool uncertain, long now);
}

public sealed partial class ServerDbManager
{
    public Task<KabanDiscordRole?> KabanClaimDiscord(string lease, long now)
        => RunDbCommand(() => _db.KabanClaimDiscord(lease, now));
    public Task<bool> KabanRecordDiscord(Guid user, Guid delivery, string lease, string role, bool complete, long now)
        => RunDbCommand(() => _db.KabanRecordDiscord(user, delivery, lease, role, complete, now));
    public Task<bool> KabanFailDiscord(Guid user, Guid delivery, string lease, string error, bool uncertain, long now)
        => RunDbCommand(() => _db.KabanFailDiscord(user, delivery, lease, error, uncertain, now));
}

public abstract partial class ServerDbBase
{
    public async Task<KabanDiscordRole?> KabanClaimDiscord(string lease, long now)
    {
        await using var guard = await GetDb();
        return await KabanEconomy.ClaimDiscord(guard.DbContext, lease, now);
    }

    public async Task<bool> KabanRecordDiscord(Guid user, Guid delivery, string lease, string roleId,
        bool complete, long now)
    {
        await using var guard = await GetDb();
        return await KabanEconomy.RecordDiscord(guard.DbContext, user, delivery, lease, roleId, complete, now);
    }

    public async Task<bool> KabanFailDiscord(Guid user, Guid delivery, string lease, string error,
        bool uncertain, long now)
    {
        await using var guard = await GetDb();
        return await KabanEconomy.FailDiscord(guard.DbContext, user, delivery, lease, error, uncertain, now);
    }
}
