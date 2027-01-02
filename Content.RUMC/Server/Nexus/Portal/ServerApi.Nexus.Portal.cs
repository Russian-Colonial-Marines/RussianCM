using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus;
using Content.Server.Administration.Managers;
using Content.Server.Chat.Managers;
using Content.Server.ServerUpdates;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private IAdminManager _portalAdmins = default!;
    [Dependency] private IChatManager _portalChat = default!;
    [Dependency] private ServerUpdateManager _portalUpdates = default!;

    internal sealed record PortalCommand(Guid Id, string Action, string Target, Guid Instance, int Round,
        string Phase, Guid Account, JsonElement Data);
    internal sealed record PortalResponse(HttpStatusCode Status, Dictionary<string, string>? Versions = null,
        string? RoleVersion = null);

    private static readonly JsonSerializerOptions PortalJson = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 8,
        PropertyNameCaseInsensitive = false,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
    };

    private readonly SemaphoreSlim _portalRequests = new(4);
    private readonly SemaphoreSlim _portalWrites = new(1);
    private readonly Dictionary<Guid, (string Digest, PortalResponse Result)> _portalOperations = [];
    private bool _portalAllowRestart;

    internal static bool PortalTokenValid(string? token, string? botToken, string? adminToken) =>
        token is { Length: >= 32 and <= 200 } && token.All(c => c is >= '!' and <= '~')
        && token != botToken && token != adminToken;

    internal bool RegisterPortal()
    {
        var production = OperatingSystem.IsLinux() && PortalHost.IsMain(Directory.GetCurrentDirectory());
        var token = production ? PortalHost.ReadKey() : Environment.GetEnvironmentVariable("RUCM_PORTAL_TOKEN");
        if (!PortalTokenValid(token, Environment.GetEnvironmentVariable("RUCM_NEXUS_API_TOKEN"),
                _config.GetCVar(CCVars.AdminApiToken)))
            return false;

        ConfigurePortalVariables(production ? PortalHost.Overrides() : Environment.GetEnvironmentVariable("RUCM_PORTAL_OVERRIDES"));
        if (production)
            ConfigurePortalRoleSource(PortalHost.ReadRolePairs);
        else
            ConfigurePortalRoles(Environment.GetEnvironmentVariable("RUCM_PORTAL_ROLE_PAIRS"));
        _portalAllowRestart = !production && Environment.GetEnvironmentVariable("RUCM_PORTAL_ALLOW_RESTART") == "1";
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("Bearer " + token));
        _statusHost.AddHandler(context => HandlePortalRequest(context, digest));
        return true;
    }

    internal async Task<bool> HandlePortalRequest(IStatusHandlerContext context, byte[] digest)
    {
        var path = context.Url.AbsolutePath;
        if (path is not ("/nexus/ops/state" or "/nexus/ops/execute" or "/nexus/ops/staff" or "/nexus/ops/link"
            or "/nexus/ops/roles" or "/nexus/ops/roster"))
            return false;

        context.ResponseHeaders["Cache-Control"] = "no-store";
        context.ResponseHeaders["X-Content-Type-Options"] = "nosniff";
        // Only the private listener on the same host may forward operations.
        if (!PortalHost.LocalRequest(context.RemoteEndPoint, context.RequestHeaders.Keys))
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return true;
        }

        var auth = AuthorizeNexusRequest(path, context.RequestMethod, context.RequestHeaders,
            digest, null, out _, out var discord);
        if (auth != HttpStatusCode.OK)
        {
            await context.RespondErrorAsync(auth);
            return true;
        }

        var write = path is "/nexus/ops/execute" or "/nexus/ops/roles"
            || path == "/nexus/ops/link" && context.RequestMethod == HttpMethod.Post;
        if (context.RequestMethod != (write ? HttpMethod.Post : HttpMethod.Get))
        {
            await context.RespondErrorAsync(HttpStatusCode.MethodNotAllowed);
            return true;
        }

        var gate = write ? _portalWrites : _portalRequests;
        if (!await gate.WaitAsync(0))
        {
            await context.RespondErrorAsync(HttpStatusCode.TooManyRequests);
            return true;
        }

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            await PortalDispatch(context, path, discord, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            await context.RespondErrorAsync(HttpStatusCode.ServiceUnavailable);
        }
        catch (JsonException)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
        }
        catch (Exception e)
        {
            _sawmill.Error($"Portal request failed ({e.GetType().Name})");
            await context.RespondErrorAsync(HttpStatusCode.InternalServerError);
        }
        finally
        {
            gate.Release();
        }
        return true;
    }

    private async Task PortalDispatch(IStatusHandlerContext context, string path, ulong discord, CancellationToken cancel)
    {
        if (path == "/nexus/ops/link")
        {
            await PortalSelfLink(context, discord, cancel);
            return;
        }

        var identity = await _db.GetNexusIdentityByDiscord(discord, cancel);
        var required = path switch
        {
            "/nexus/ops/staff" or "/nexus/ops/roles" => AdminFlags.Permissions,
            "/nexus/ops/roster" => AdminFlags.PlayerList | AdminFlags.ViewNotes,
            _ => AdminFlags.None,
        };
        if (identity == null || await NexusStaffAsync(identity, required, cancel) is not {} staff)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        if (path == "/nexus/ops/roles")
        {
            await PortalRoles(context, identity, cancel);
            return;
        }

        if (path == "/nexus/ops/staff")
        {
            var query = System.Web.HttpUtility.ParseQueryString(context.Url.Query);
            if (!ulong.TryParse(query["discord"], NumberStyles.None, CultureInfo.InvariantCulture, out var target)
                || target == 0)
            {
                await context.RespondErrorAsync(HttpStatusCode.BadRequest);
                return;
            }

            var link = await _db.GetNexusIdentityByDiscord(target, cancel);
            if (link == null)
            {
                await context.RespondErrorAsync(HttpStatusCode.NotFound);
                return;
            }

            await RespondPortalAccount(context, link, cancel, await PortalGrantable(identity, staff, link, cancel));
            return;
        }

        if (path == "/nexus/ops/roster")
        {
            await context.RespondJsonAsync(await RunOnMainThread(() => PortalRoster(staff)));
            return;
        }

        if (path == "/nexus/ops/state")
        {
            await context.RespondJsonAsync(await RunOnMainThread(() => PortalState(staff)));
            return;
        }

        var bytes = new byte[32_769];
        var length = 0;
        while (length < bytes.Length)
        {
            var count = await context.RequestBody.ReadAsync(bytes.AsMemory(length), cancel);
            if (count == 0)
                break;
            length += count;
        }

        if (length == bytes.Length
            || JsonSerializer.Deserialize<PortalCommand>(bytes.AsSpan(0, length), PortalJson) is not {} request
            || request.Id == Guid.Empty || request.Action == null || request.Target == null
            || request.Data.ValueKind != JsonValueKind.Object)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var fingerprint = Convert.ToHexString(SHA256.HashData(bytes.AsSpan(0, length)));
        if (RequiredPortalFlags(request.Action) is not {} flagsNeeded
            || !staff.Data.HasFlag(flagsNeeded) || identity.PlayerId != request.Account)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        using var prepared = await PreparePortalOverrides(request, cancel);
        // Recheck the link and stored permissions after the upload and any filesystem I/O.
        if (await NexusStaffAsync(identity, flagsNeeded, cancel) is not {} current)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        var result = await RunOnMainThread(() =>
        {
            cancel.ThrowIfCancellationRequested();
            return ExecutePortal(current, request, fingerprint, prepared);
        });
        await context.RespondJsonAsync(new { versions = result.Versions }, result.Status);
    }

    internal PortalResponse ExecutePortal(NexusStaffAccess staff, PortalCommand request, string fingerprint,
        NexusPortalOverrides? prepared = null)
    {
        if (RequiredPortalFlags(request.Action) is not {} required || !staff.Data.HasFlag(required)
            || request.Account != staff.UserId.UserId
            || _playerManager.TryGetSessionById(new NetUserId(request.Account), out var session)
                && _adminManager.GetAdminData(session)?.HasFlag(required) != true)
            return new(HttpStatusCode.Forbidden);

        if (request.Id == Guid.Empty || request.Instance != _nexusInstance)
            return new(HttpStatusCode.Conflict);

        if (_portalOperations.TryGetValue(request.Id, out var prior))
            return prior.Digest == fingerprint ? prior.Result : new(HttpStatusCode.Conflict);

        // A timeout or exception cannot turn a replay into a second broadcast. Never evict on round change.
        if (_portalOperations.Count >= 32768)
            return new(HttpStatusCode.TooManyRequests);

        _portalOperations.Add(request.Id, (fingerprint, new(HttpStatusCode.InternalServerError)));
        var result = ApplyPortalCommand(staff.Data, request, prepared);
        _portalOperations[request.Id] = (fingerprint, result);
        _sawmill.Info($"Portal {request.Id:N} actor={staff.UserId.UserId:N} action={request.Action} status={(int) result.Status}");
        return result;
    }
}
