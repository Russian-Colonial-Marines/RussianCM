// RuCM changes: prove the portal role boundary against disposable SQLite and a real game session.
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using Content.Server._RuMC14.Nexus;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Microsoft.Extensions.Primitives;
using Moq;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using DbRank = Content.Server.Database.AdminRank;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusPortalRolesTest
{
    private const string Actor = "100000000000000001";
    private const string Subject = "100000000000000002";
    private const string Pairs = Actor + ":" + Subject;
    private sealed record Change(Guid Id, Guid Instance, string Subject, Guid Account,
        string[] Expected, string[] Add, string[] Remove,
        bool ChangeRank = false, int? RankId = null, string? RankVersion = null);

    [Test]
    public void RankSnapshotBindsIdentitiesTitlesPersonalExceptionsAndEntireCatalog()
    {
        var actor = new NexusIdentity(Guid.NewGuid(), ulong.Parse(Actor));
        var subject = new NexusIdentity(Guid.NewGuid(), ulong.Parse(Subject));
        var first = new DbRank { Id = 1, Name = "Ментор", Flags = [new AdminRankFlag { Id = 7, Flag = "MENTORHELP" }] };
        var second = new DbRank { Id = 2, Name = "Старший", Flags = [new AdminRankFlag { Id = 8, Flag = "HOST" }] };
        var target = new Admin
        {
            UserId = subject.PlayerId, AdminRankId = first.Id, AdminRank = first, Title = "Custom",
            Flags = [new AdminFlag { Id = 1, Flag = "ADMINWHO" }, new AdminFlag { Id = 2, Flag = "HOST", Negative = true }],
        };
        string Version() => PortalRolePolicy.Version(actor, subject, target, [first, second]);
        var original = Version();
        target.Flags.Reverse();
        Assert.That(PortalRolePolicy.Version(actor, subject, target, [second, first]), Is.EqualTo(original));
        Assert.That(PortalRolePolicy.Version(actor, subject, null, [first, second]), Is.Not.EqualTo(original));
        Assert.That(PortalRolePolicy.Version(subject, actor, target, [first, second]), Is.Not.EqualTo(original));
        target.Title = "Changed";
        Assert.That(Version(), Is.Not.EqualTo(original));
        target.Title = "Custom";
        target.Flags[0].Negative = false;
        Assert.That(Version(), Is.Not.EqualTo(original));
        target.Flags[0].Negative = true;
        Assert.That(Version(), Is.EqualTo(original));
        second.Flags.Single().Flag = "ADMINCHAT";
        Assert.That(Version(), Is.Not.EqualTo(original));
        second.Flags.Single().Flag = "HOST";
        first.Name = "Стажёр";
        Assert.That(Version(), Is.Not.EqualTo(original));
    }

    [Test]
    public void RankChangesRequireWholeRankAndExistingPrivilegesEvenWhenDeniedIndividually()
    {
        var host = new DbRank { Id = 1, Name = "Host", Flags = [new AdminRankFlag { Flag = "HOST" }] };
        var target = new Admin
        {
            AdminRankId = 1, AdminRank = host, Title = "Custom",
            Flags = [new AdminFlag { Flag = "HOST", Negative = true }, new AdminFlag { Flag = "ADMINWHO" }],
        };
        Assert.That(PortalRolePolicy.Effective(target), Is.EqualTo(AdminFlags.AdminWho));
        Assert.That(PortalRolePolicy.RankAccess(target, null, out var required), Is.True);
        Assert.That(required, Is.EqualTo(AdminFlags.Host | AdminFlags.AdminWho));
        Assert.That(PortalRolePolicy.MaySetRank(AdminFlags.Permissions | AdminFlags.AdminWho, required), Is.False);
        Assert.That(PortalRolePolicy.MaySetRank(required, required), Is.False);
        Assert.That(PortalRolePolicy.MaySetRank(AdminFlagsHelper.Everything, required), Is.True);
        Assert.That(PortalRolePolicy.MaySetRank(AdminFlags.Host | AdminFlags.Permissions, AdminFlags.Clans), Is.True);
        target.Suspended = true;
        Assert.That(PortalRolePolicy.RankAccess(target, null, out _), Is.False);
        target.Suspended = false;
        target.Deadminned = true;
        Assert.That(PortalRolePolicy.RankAccess(target, null, out _), Is.False);
        target.Deadminned = false;
        host.Flags.Add(new AdminRankFlag { Flag = "UNKNOWN" });
        Assert.That(PortalRolePolicy.RankAccess(target, null, out _), Is.False);
    }

    [Test]
    public void RoleFileNeedsRootOwnershipExactModeAndOneLink()
    {
        const ushort regular = 0x81a0; // regular file, 0640
        Assert.That(PortalHost.SafeRolePolicy(0, 1001, 1001, regular, 1, 33), Is.True);
        Assert.That(PortalHost.SafeRolePolicy(1001, 1001, 1001, regular, 1, 33), Is.False);
        Assert.That(PortalHost.SafeRolePolicy(0, 1002, 1001, regular, 1, 33), Is.False);
        Assert.That(PortalHost.SafeRolePolicy(0, 0, 0, regular, 1, 33), Is.False);
        Assert.That(PortalHost.SafeRolePolicy(0, 1001, 1001, regular, 2, 33), Is.False);
        Assert.That(PortalHost.SafeRolePolicy(0, 1001, 1001, regular, 1, 4099), Is.False);
        foreach (var mode in new ushort[] { 0x81a4, 0x81b0, 0xa1a0, 0x41a0 })
            Assert.That(PortalHost.SafeRolePolicy(0, 1001, 1001, mode, 1, 33), Is.False);
    }

    [Test]
    public void OnlyWholeValidRoleListsAuthorizeAnExactPair()
    {
        var actor = ulong.Parse(Actor);
        var subject = ulong.Parse(Subject);
        var other = subject + 1;
        var list = $"{Pairs},{Actor}:{other}";
        foreach (var end in new[] { "", "\n", "\r\n" })
        {
            var data = PortalHost.ParseRolePairs(Encoding.ASCII.GetBytes(list + end));
            Assert.That(ServerApi.PortalPairAllowed(data, actor, subject), Is.True);
            Assert.That(ServerApi.PortalPairAllowed(data, actor, other), Is.True);
            Assert.That(ServerApi.PortalPairAllowed(data, subject, actor), Is.False);
            Assert.That(ServerApi.PortalPairAllowed(data, actor, other + 1), Is.False);
        }

        foreach (var malformed in new[] { "", Pairs + ",", Pairs + ",*", Pairs + "," + Pairs, Pairs + "\0",
                     Pairs + "\n\n", Pairs + " ", Pairs + ",bad", Pairs + "," + Actor + ":" + Actor,
                     Pairs + ",0" + Actor + ":" + other, Pairs + ",18446744073709551616:" + other,
                     Pairs + "," + new string('1', 4096) })
        {
            var data = PortalHost.ParseRolePairs(Encoding.ASCII.GetBytes(malformed));
            Assert.That(ServerApi.PortalPairAllowed(data, actor, subject), Is.False);
        }
        Assert.That(ServerApi.PortalPairAllowed(null, actor, subject), Is.False);
    }

    [Test]
    public void OnlyDirectPositiveFlagsMayBeManaged()
    {
        var target = new Admin { Flags = [new AdminFlag { Flag = "MENTORHELP" }] };
        Assert.That(PortalRolePolicy.Direct(target, out var flags), Is.True);
        Assert.That(flags, Is.EqualTo(AdminFlags.MentorHelp));
        foreach (var denied in new Admin[]
                 {
                     new() { AdminRankId = 1, Flags = [] },
                     new() { Title = "Mentor", Flags = [] },
                     new() { Suspended = true, Flags = [] },
                     new() { Deadminned = true, Flags = [] },
                     new() { Flags = [new AdminFlag { Flag = "ADMINWHO", Negative = true }] },
                     new() { Flags = [new AdminFlag { Flag = "STEALTH" }] },
                     new() { Flags = [new AdminFlag { Flag = "UNRECOGNIZED" }] },
                     new() { Flags = [new AdminFlag { Flag = "ADMINWHO" }, new AdminFlag { Flag = "ADMINWHO" }] }
                 })
            Assert.That(PortalRolePolicy.Direct(denied, out _), Is.False);
        Assert.That(PortalRolePolicy.MayChange(AdminFlags.Permissions, flags, AdminFlags.None), Is.False);
        Assert.That(PortalRolePolicy.MayChange(AdminFlags.MentorHelp, AdminFlags.None, flags), Is.False);
        Assert.That(PortalRolePolicy.MayChange(AdminFlagsHelper.Everything, AdminFlags.None, AdminFlags.Host), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CompareAndSwapUsesLinksPolicyAndLiveSession(bool online)
    {
        // Pair recycling resets the round, but preserves linked accounts and portal write receipts.
        await using var pair = await PoolManager.GetServerClient(new() { Connected = online, Fresh = true, Destructive = true });
        var server = pair.Server;
        var db = server.ResolveDependency<IServerDbManager>();
        var admins = server.ResolveDependency<IAdminManager>();
        var api = server.ResolveDependency<ServerApi>();
        var actor = new NetUserId(Guid.NewGuid());
        var target = online ? pair.Player!.UserId : new NetUserId(Guid.NewGuid());
        var key = "Bearer " + Guid.NewGuid().ToString("N");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var response = default(JsonElement);
        async Task<HttpStatusCode> Send(object? change, string who = Actor, bool authorized = true)
        {
            response = default;
            using var stream = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(change, json));
            var path = change == null ? "/nexus/ops/staff?discord=" + Subject : "/nexus/ops/roles";
            var context = new Mock<IStatusHandlerContext>(MockBehavior.Strict);
            context.SetupGet(c => c.RemoteEndPoint).Returns(new IPEndPoint(IPAddress.Loopback, 31000));
            context.SetupGet(c => c.Url).Returns(new Uri("http://127.0.0.1" + path));
            context.SetupGet(c => c.RequestMethod).Returns(change == null ? HttpMethod.Get : HttpMethod.Post);
            context.SetupGet(c => c.RequestBody).Returns(stream);
            context.SetupGet(c => c.RequestHeaders).Returns(new Dictionary<string, StringValues>
            {
                ["Authorization"] = authorized ? key : "Bearer invalid",
                ["X-Nexus-Discord-User"] = who
            });
            context.SetupGet(c => c.ResponseHeaders).Returns(new Dictionary<string, string>());
            var result = default(HttpStatusCode);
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
            if (result != HttpStatusCode.OK)
                Assert.That(response.ValueKind, Is.EqualTo(JsonValueKind.Undefined));
            return result;
        }

        async Task Link(NetUserId user, ulong discord)
        {
            var code = Guid.NewGuid();
            await db.SetLinkingCode(user.UserId, code);
            var result = await db.CompleteDiscordLink(code, discord, DateTime.UtcNow);
            Assert.That(result.Status, Is.EqualTo(RMCDiscordLinkStatus.Success));
        }

        await db.UpdatePlayerRecordAsync(actor, "PortalOperator", IPAddress.Loopback, null);
        if (await db.GetPlayerRecordByUserId(target) == null)
            await db.UpdatePlayerRecordAsync(target, "PortalSubject", IPAddress.Loopback, null);
        await Link(actor, ulong.Parse(Actor));
        await Link(target, ulong.Parse(Subject));
        var admin = new Admin
        {
            UserId = actor.UserId,
            Flags = [new AdminFlag { Flag = "PERMISSIONS" }, new AdminFlag { Flag = "ADMINWHO" },
                new AdminFlag { Flag = "MENTORHELP" }]
        };
        await db.AddAdminAsync(admin);
        var change = new Change(Guid.NewGuid(), api.NexusInstance, Subject, target.UserId, [], ["ADMINWHO"], []);
        Assert.That(await Send(change, authorized: false), Is.EqualTo(HttpStatusCode.Unauthorized));
        Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.Forbidden));
        foreach (var invalid in new[] { Pairs + ",*", Pairs + "," + Pairs, Actor + ":" + Actor, Subject + ":" + Actor })
        {
            api.ConfigurePortalRoles(invalid);
            Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.Forbidden));
        }
        string? policy = Pairs;
        api.ConfigurePortalRoleSource(() => policy);
        if (online)
        {
            // The test client normally gets local HOST access. Never overwrite this implicit higher privilege.
            await server.WaitPost(() => server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, false));
            await server.WaitPost(() => admins.ReloadAdmin(pair.Player!));
            await pair.RunTicksSync(10);
            await server.WaitAssertion(() => Assert.That(admins.GetAdminData(pair.Player!), Is.Null));
        }
        Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("instance").GetGuid(), Is.EqualTo(change.Instance));
        Assert.That(response.GetProperty("account").GetGuid(), Is.EqualTo(target.UserId));
        Assert.That(response.GetProperty("grantable").EnumerateArray().Select(v => v.GetString()),
            Is.EquivalentTo(new[] { "MENTORHELP", "ADMINWHO" }));
        Assert.That(await Send(change with { Subject = Actor, Account = actor.UserId }), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(change with { Account = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await Send(change with { Instance = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await Send(change with { Add = ["ADMINCHAT"] }), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(change with { Add = ["HOST"] }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(change with { Add = ["ADMINWHO", "ADMINWHO"] }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(change with { Remove = ["ADMINWHO"] }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(change with { Add = [] }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(change, Subject), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);

        // Simulate file replacement between the HTTP check and commit. The whole write must roll back.
        var reads = 0;
        api.ConfigurePortalRoleSource(() => Interlocked.Increment(ref reads) == 1 ? Pairs : null);
        Assert.That(await Send(change with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(reads, Is.GreaterThanOrEqualTo(2));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);
        api.ConfigurePortalRoleSource(() => policy);
        foreach (var withdrawn in new[] { null, Pairs + ",*", Subject + ":" + Actor })
        {
            policy = withdrawn;
            Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.GetProperty("grantable").GetArrayLength(), Is.Zero);
            Assert.That(response.GetProperty("ranks").GetArrayLength(), Is.Zero);
            Assert.That(response.GetProperty("rankVersion").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.Forbidden));
        }
        policy = Pairs;
        Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("id").GetGuid(), Is.EqualTo(change.Id));
        Assert.That(response.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo("ADMINWHO"));
        var oldId = (await db.GetAdminDataForAsync(target))!.Flags.Single().Id;
        policy = null;
        Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That((await db.GetAdminDataForAsync(target))!.Flags.Single().Id, Is.EqualTo(oldId));
        policy = Pairs;
        Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await db.GetAdminDataForAsync(target))!.Flags.Single().Id, Is.EqualTo(oldId));
        Assert.That(await Send(change with { Add = ["MENTORHELP"] }), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await Send(change with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Conflict));
        var swap = change with { Id = Guid.NewGuid(), Expected = ["ADMINWHO"], Add = ["MENTORHELP"], Remove = ["ADMINWHO"] };
        Assert.That(await Send(swap), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo("MENTORHELP"));
        if (online)
            await server.WaitAssertion(() =>
                Assert.That(admins.GetAdminData(pair.Player!)?.Flags, Is.EqualTo(AdminFlags.MentorHelp)));
        var revoke = change with { Id = Guid.NewGuid(), Expected = ["MENTORHELP"], Add = [], Remove = ["MENTORHELP"] };
        Assert.That(await Send(revoke), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);
        Assert.That(await Send(change), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);

        async Task<Change> PrepareRank(int? id)
        {
            Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
            var version = response.GetProperty("rankVersion").GetString();
            Assert.That(version, Does.Match("^[a-f0-9]{64}$"));
            return new Change(Guid.NewGuid(), change.Instance, Subject, target.UserId,
                response.GetProperty("flags").EnumerateArray().Select(v => v.GetString()!).ToArray(),
                [], [], true, id, version);
        }

        var mentor = new DbRank { Name = "Ментор", Flags = [new AdminRankFlag { Flag = "MENTORHELP" }] };
        var senior = new DbRank { Name = "Старший администратор", Flags = [new AdminRankFlag { Flag = "HOST" }] };
        await db.AddAdminRankAsync(mentor);
        var assign = await PrepareRank(mentor.Id);
        Assert.That(response.GetProperty("canClearRank").GetBoolean(), Is.False);
        var option = response.GetProperty("ranks").EnumerateArray().Single(r => r.GetProperty("id").GetInt32() == mentor.Id);
        Assert.That(option.GetProperty("name").GetString(), Is.EqualTo(mentor.Name));
        Assert.That(option.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo("MENTORHELP"));
        Assert.That(await Send(assign with { RankVersion = null }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(assign with { ChangeRank = false }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(assign with { Add = ["ADMINWHO"] }), Is.EqualTo(HttpStatusCode.BadRequest));
        Assert.That(await Send(assign with { RankId = 0 }), Is.EqualTo(HttpStatusCode.BadRequest));
        await db.AddAdminRankAsync(senior);
        Assert.That(await Send(assign), Is.EqualTo(HttpStatusCode.Conflict));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);
        assign = await PrepareRank(mentor.Id);
        Assert.That(response.GetProperty("ranks").EnumerateArray().Any(r => r.GetProperty("id").GetInt32() == senior.Id), Is.False);
        Assert.That(await Send(assign with { RankId = senior.Id }), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(assign with { RankId = int.MaxValue }), Is.EqualTo(HttpStatusCode.Conflict));
        policy = null;
        Assert.That(await Send(assign), Is.EqualTo(HttpStatusCode.Forbidden));
        policy = Pairs;
        Assert.That(await Send(assign), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(response.GetProperty("rankId").GetInt32(), Is.EqualTo(mentor.Id));
        Assert.That(await Send(assign), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await Send(assign with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Conflict));
        var clear = await PrepareRank(null);
        Assert.That(response.GetProperty("canClearRank").GetBoolean(), Is.True);
        Assert.That(response.GetProperty("rank").GetString(), Is.EqualTo(mentor.Name));
        Assert.That(response.GetProperty("manualReview").GetBoolean(), Is.False);
        Assert.That(clear.Expected, Is.EquivalentTo(new[] { "MENTORHELP" }));
        Assert.That(await Send(revoke with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
        Assert.That(await Send(clear), Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await db.GetAdminDataForAsync(target), Is.Null);
        Assert.That(await Send(assign), Is.EqualTo(HttpStatusCode.Conflict));
        if (online)
        {
            await server.WaitAssertion(() => Assert.That(admins.GetAdminData(pair.Player!, true), Is.Null));
            await server.WaitPost(() => server.CfgMan.SetCVar(CCVars.ConsoleLoginLocal, CCVars.ConsoleLoginLocal.DefaultValue));
        }
        else
        {
            var hidden = new Admin { UserId = target.UserId, Flags = [new AdminFlag { Flag = "MENTORHELP", Negative = true }] };
            await db.AddAdminAsync(hidden);
            Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.GetProperty("grantable").GetArrayLength(), Is.Zero);
            Assert.That(await Send(change with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await db.GetAdminDataForAsync(target))!.Flags.Single().Negative, Is.True);
            await db.RemoveAdminAsync(target);
            var stale = await PrepareRank(mentor.Id);
            var personal = new Admin
            {
                UserId = target.UserId, Title = "Custom",
                Flags = [new AdminFlag { Flag = "MENTORHELP", Negative = true }, new AdminFlag { Flag = "ADMINWHO" }],
            };
            await db.AddAdminAsync(personal);
            Assert.That(await Send(stale with { Expected = ["ADMINWHO"] }), Is.EqualTo(HttpStatusCode.Conflict));
            var withExceptions = await PrepareRank(mentor.Id);
            Assert.That(response.GetProperty("manualReview").GetBoolean(), Is.True);
            Assert.That(await Send(withExceptions), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo("ADMINWHO"));
            await db.UpdateAdminAsync(new Admin
            {
                UserId = actor.UserId,
                Flags = [new AdminFlag { Flag = "PERMISSIONS" }, new AdminFlag { Flag = "ADMINWHO" },
                    new AdminFlag { Flag = "MENTORHELP" }, new AdminFlag { Flag = "HOST" }],
            });
            var promote = await PrepareRank(senior.Id);
            Assert.That(await Send(promote), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.GetProperty("rank").GetString(), Is.EqualTo(senior.Name));
            Assert.That(response.GetProperty("flags").EnumerateArray().Select(v => v.GetString()),
                Is.EquivalentTo(new[] { "HOST", "ADMINWHO" }));
            Assert.That(await Send(await PrepareRank(null)), Is.EqualTo(HttpStatusCode.OK));
            var preserved = (await db.GetAdminDataForAsync(target))!;
            Assert.That(preserved.AdminRankId, Is.Null);
            Assert.That(preserved.Title, Is.EqualTo(personal.Title));
            Assert.That(preserved.Flags.Select(f => (f.Id, f.Flag, f.Negative)),
                Is.EquivalentTo(personal.Flags.Select(f => (f.Id, f.Flag, f.Negative))));
            await db.RemoveAdminAsync(target);
            var rank = new Content.Server.Database.AdminRank
            {
                Name = "Portal test rank",
                Flags = [new AdminRankFlag { Flag = "MENTORHELP" }]
            };
            await db.AddAdminRankAsync(rank);
            await db.AddAdminAsync(new Admin { UserId = target.UserId, AdminRankId = rank.Id, Flags = [] });
            Assert.That(await Send(null), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(response.GetProperty("grantable").GetArrayLength(), Is.Zero);
            Assert.That(response.GetProperty("flags").EnumerateArray().Single().GetString(), Is.EqualTo("MENTORHELP"));
            Assert.That(await Send(revoke with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
            Assert.That((await db.GetAdminDataForAsync(target))!.AdminRankId, Is.EqualTo(rank.Id));
            await db.RemoveAdminAsync(target);
            await db.UpdateAdminDeadminnedAsync(actor, true);
            Assert.That(await Send(change with { Id = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
        }
        await pair.CleanReturnAsync();
    }
}
