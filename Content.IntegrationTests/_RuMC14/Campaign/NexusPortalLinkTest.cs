// RuCM changes: run the private StatusHost endpoints against an isolated game database.
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Content.Server.Administration;
using Content.Server.Database;
using Content.Shared.Administration;
using Microsoft.Extensions.Primitives;
using Moq;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusPortalLinkTest
{
    [Test]
    public async Task OnlyTheSessionCanClaimAFreshLobbyCodeAndStaffLookupStillNeedsPermissions()
    {
        await using var pair = await PoolManager.GetServerClient(new() { Connected = false, Fresh = true, Destructive = true });
        var db = pair.Server.ResolveDependency<IServerDbManager>();
        var api = pair.Server.ResolveDependency<ServerApi>();
        const ulong actor = 900001234571;
        const ulong other = 900001234572;
        const string self = "/nexus/ops/link";
        const string staff = "/nexus/ops/staff?discord=900001234572";
        var key = "Bearer " + Guid.NewGuid().ToString("N");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var player = new NetUserId(Guid.NewGuid());
        var second = new NetUserId(Guid.NewGuid());
        var code = Guid.NewGuid();
        await db.UpdatePlayerRecordAsync(player, "LinkOwner", IPAddress.Loopback, null);
        await db.UpdatePlayerRecordAsync(second, "LinkOther", IPAddress.Loopback, null);
        await db.SetLinkingCode(player.UserId, code);

        JsonElement response = default;
        async Task<HttpStatusCode> Send(HttpMethod method, string path = self, string body = "",
            ulong discord = actor, bool authorized = true, IPAddress? peer = null, bool forwarded = false)
        {
            response = default;
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(body));
            var headers = new Dictionary<string, StringValues>
            {
                ["Authorization"] = authorized ? key : "Bearer invalid",
                ["X-Nexus-Discord-User"] = discord.ToString(CultureInfo.InvariantCulture),
            };
            var result = default(HttpStatusCode);
            var context = new Mock<IStatusHandlerContext>(MockBehavior.Strict);
            if (forwarded)
                headers["X-Forwarded-For"] = "127.0.0.1";
            context.SetupGet(c => c.RemoteEndPoint).Returns(new IPEndPoint(peer ?? IPAddress.Loopback, 31000));
            context.SetupGet(c => c.Url).Returns(new Uri("http://127.0.0.1" + path));
            context.SetupGet(c => c.RequestMethod).Returns(method);
            context.SetupGet(c => c.RequestBody).Returns(stream);
            context.SetupGet(c => c.RequestHeaders).Returns(headers);
            context.SetupGet(c => c.ResponseHeaders).Returns(new Dictionary<string, string>());
            context.Setup(c => c.RespondJsonAsync(It.IsAny<object>(), It.IsAny<HttpStatusCode>()))
                .Callback<object, HttpStatusCode>((data, status) =>
                {
                    response = JsonSerializer.SerializeToElement(data);
                    result = status;
                }).Returns(Task.CompletedTask);
            context.Setup(c => c.RespondErrorAsync(It.IsAny<HttpStatusCode>()))
                .Callback<HttpStatusCode>(status => result = status).Returns(Task.CompletedTask);
            var handled = api.HandlePortalRequest(context.Object, digest);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!handled.IsCompleted)
            {
                timeout.Token.ThrowIfCancellationRequested();
                await pair.RunTicksSync(1);
            }
            Assert.That(await handled, Is.True);
            Assert.That(context.Object.ResponseHeaders["Cache-Control"], Is.EqualTo("no-store"));
            if (result != HttpStatusCode.OK)
                Assert.That(response.ValueKind, Is.EqualTo(JsonValueKind.Undefined));
            return result;
        }

        var payload = JsonSerializer.Serialize(new { code });
        Assert.That(await Send(HttpMethod.Get, peer: IPAddress.Parse("192.0.2.4")), Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await Send(HttpMethod.Get, forwarded: true), Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await Send(HttpMethod.Post, body: payload, authorized: false), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await Send(HttpMethod.Put, body: payload), Is.EqualTo(HttpStatusCode.MethodNotAllowed));
        Assert.That(await Send(HttpMethod.Get, self + "?discord=1"), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(HttpMethod.Get), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("account").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(response.GetProperty("name").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(response.GetProperty("flags").GetArrayLength(), Is.Zero);
        Assert.That(await Send(HttpMethod.Get, "/nexus/ops/state"), Is.EqualTo(HttpStatusCode.Forbidden));
        foreach (var invalid in new[]
                 {
                     "{}", "{", payload + new string(' ', 129), JsonSerializer.Serialize(new { code = Guid.Empty }),
                     JsonSerializer.Serialize(new { code, discord = other }), JsonSerializer.Serialize(new { code, account = second.UserId }),
                     JsonSerializer.Serialize(new { code = Guid.NewGuid() }), payload[..^1] + "," + payload[1..],
                 })
            Assert.That(await Send(HttpMethod.Post, body: invalid), Is.EqualTo(HttpStatusCode.BadRequest));

        Assert.That(await Send(HttpMethod.Post, body: payload), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[] { "account", "name", "flags" }));
        Assert.That(response.GetProperty("account").GetGuid(), Is.EqualTo(player.UserId));
        Assert.That(response.GetProperty("name").GetString(), Is.EqualTo("LinkOwner"));
        Assert.That(response.GetProperty("flags").GetArrayLength(), Is.Zero);
        Assert.That(await db.GetLinkingCode(player.UserId), Is.Null);
        Assert.That(await Send(HttpMethod.Post, body: payload), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(HttpMethod.Get), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("account").GetGuid(), Is.EqualTo(player.UserId));
        Assert.That(await Send(HttpMethod.Get, "/nexus/ops/state"), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(HttpMethod.Get, staff), Is.EqualTo(HttpStatusCode.Forbidden));

        var secondCode = Guid.NewGuid();
        var secondBody = JsonSerializer.Serialize(new { code = secondCode });
        await db.SetLinkingCode(second.UserId, secondCode);
        Assert.That(await Send(HttpMethod.Post, body: secondBody), Is.EqualTo(HttpStatusCode.Conflict));
        var newCode = Guid.NewGuid();
        var newBody = JsonSerializer.Serialize(new { code = newCode });
        await db.SetLinkingCode(player.UserId, newCode);
        Assert.That(await Send(HttpMethod.Post, body: newBody, discord: other), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That((await db.GetNexusIdentityByDiscord(actor))?.PlayerId, Is.EqualTo(player.UserId));
        Assert.That(await db.GetNexusIdentityByDiscord(other), Is.Null);
        Assert.That(await Send(HttpMethod.Post, body: newBody), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await db.GetLinkingCode(player.UserId), Is.Null);

        var admin = new Admin { UserId = player.UserId, Flags = new() };
        await db.AddAdminAsync(admin);
        Assert.That(await Send(HttpMethod.Get, staff), Is.EqualTo(HttpStatusCode.Forbidden));
        var permission = AdminFlagsHelper.FlagsToNames(AdminFlags.Permissions).Single();
        admin.Flags.Add(new AdminFlag { Flag = permission });
        await db.UpdateAdminAsync(admin);
        Assert.That(await Send(HttpMethod.Get), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo(permission));
        Assert.That(await Send(HttpMethod.Get, staff), Is.EqualTo(HttpStatusCode.NotFound));
        Assert.That(await Send(HttpMethod.Post, body: secondBody, discord: other), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await Send(HttpMethod.Get, staff), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("account").GetGuid(), Is.EqualTo(second.UserId));
        Assert.That(response.GetProperty("name").GetString(), Is.EqualTo("LinkOther"));
        Assert.That(response.GetProperty("flags").GetArrayLength(), Is.Zero);
        admin.Suspended = true;
        await db.UpdateAdminAsync(admin);
        Assert.That(await Send(HttpMethod.Get, staff), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(HttpMethod.Get), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("name").GetString(), Is.EqualTo("LinkOwner"));
        Assert.That(response.GetProperty("flags").GetArrayLength(), Is.Zero);
        await pair.CleanReturnAsync();
    }
}
