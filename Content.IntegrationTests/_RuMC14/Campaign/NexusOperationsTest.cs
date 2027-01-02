// RuCM changes: integration of the private operations portal with Nexus.
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Content.Server._RuMC14.Nexus;
using Content.Server.Administration;
using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Shared._RMC14.CCVar;
using Content.Shared._RuCM.Qualifications;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Microsoft.Extensions.Primitives;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.IntegrationTests._RuMC14.Campaign;

[TestFixture]
public sealed class NexusOperationsTest
{
    [Test]
    public void HeaderAuthRequiresTheDedicatedKeyAndOneNumericActor()
    {
        var key = "Bearer " + Guid.NewGuid().ToString("N");
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        var headers = new Dictionary<string, StringValues> { ["Authorization"] = key };
        HttpStatusCode Check() => ServerApi.AuthorizeNexusRequest("/nexus/ops/execute", HttpMethod.Post,
            headers, digest, null, out _, out _);
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.BadRequest));
        headers["X-Nexus-Discord-User"] = new StringValues(new[] { "42", "43" });
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.BadRequest));
        headers["X-Nexus-Discord-User"] = "0";
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.BadRequest));
        headers["X-Nexus-Discord-User"] = "42";
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.OK));
        headers["Authorization"] = new StringValues(new[] { key, key });
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Unauthorized));
        headers["Authorization"] = "Bearer " + Guid.NewGuid().ToString("N");
        Assert.That(Check(), Is.EqualTo(HttpStatusCode.Unauthorized));
    }

    [Test]
    public void PortalHostRequiresTheMainInstanceAndAnUnambiguousKey()
    {
        const string main = "/home/ss14/Watchdog/publish/instances/rumc";
        Assert.That(PortalHost.IsMain(main), Is.True);
        Assert.That(PortalHost.IsMain(main + "-pve"), Is.False);
        Assert.That(PortalHost.IsMain(main + "/bin"), Is.False);
        Assert.That(PortalHost.IsMain(main.ToUpperInvariant()), Is.False);
        var key = Guid.NewGuid().ToString("N");
        foreach (var suffix in new[] { "", "\n", "\r\n" })
            Assert.That(PortalHost.ParseKey(Encoding.UTF8.GetBytes(key + suffix)), Is.EqualTo(key));
        foreach (var malformed in new[] { key[..31], key + " ", key + "\n\n", key + "\nextra", key + "ñ", new string('a', 201) })
            Assert.That(PortalHost.ParseKey(Encoding.UTF8.GetBytes(malformed)), Is.Null);
    }

    [Test]
    public void PortalAcceptsOnlyAnUnforwardedLoopbackPeer()
    {
        foreach (var local in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback, IPAddress.Loopback.MapToIPv6() })
        {
            var peer = new IPEndPoint(local, 31000);
            Assert.That(PortalHost.LocalRequest(peer, ["Authorization", "X-Nexus-Discord-User"]), Is.True);
            foreach (var header in new[] { "Forwarded", "x-forwarded-FOR", "X-Forwarded-Proto", "X-Real-IP" })
                Assert.That(PortalHost.LocalRequest(peer, [header]), Is.False);
        }
        Assert.That(PortalHost.LocalRequest(null, []), Is.False);
        foreach (var ip in new[] { "192.0.2.3", "::ffff:192.0.2.3", "2001:db8::1" })
            Assert.That(PortalHost.LocalRequest(new IPEndPoint(IPAddress.Parse(ip), 32000), []), Is.False);
    }

    [Test]
    public void PortalSecretIsIndependentAndUnknownActionsNeverResolve()
    {
        var key = Guid.NewGuid().ToString("N");
        Assert.That(ServerApi.PortalTokenValid(key, null, null), Is.True);
        Assert.That(ServerApi.PortalTokenValid(key, key, null), Is.False);
        Assert.That(ServerApi.PortalTokenValid(key, null, key), Is.False);
        Assert.That(ServerApi.PortalTokenValid(key[..31], null, null), Is.False);
        Assert.That(ServerApi.PortalTokenValid(key + "\n", null, null), Is.False);
        Assert.That(ServerApi.RequiredPortalFlags("command"), Is.Null);
        Assert.That(ServerApi.RequiredPortalFlags("round.start"), Is.EqualTo(AdminFlags.Round));
        Assert.That(ServerApi.RequiredPortalFlags("cvar.set"), Is.EqualTo(AdminFlags.Server | AdminFlags.VarEdit));
        Assert.That(NexusPortalVariable.Allowed(CVar.SERVER | CVar.CONFIDENTIAL), Is.False);
        Assert.That(NexusPortalVariable.Allowed(CVar.CLIENTONLY), Is.False);
    }

    [TestCase("[bold]Сбор[/bold] [italic]через минуту[/italic]", true)]
    [TestCase("[bold]текст[/italic]", false)]
    [TestCase("[cmdlink=restart]запуск[/cmdlink]", false)]
    [TestCase("[bold]текст", false)]
    [TestCase("[color=#ffffff]другое[/color]", false)]
    [TestCase("[italic]\\[/italic]", false)]
    [TestCase("Текст\nсо строкой", true)]
    public void ServerMessagesOnlyAcceptBalancedStyleTags(string text, bool ok)
    {
        var message = new ServerApi.PortalMessage("server", "", text, "", "#cedcee", "none");
        Assert.That(ServerApi.ValidPortalMessage(message), Is.EqualTo(ok));
        Assert.That(ServerApi.ValidPortalMessage(message with { Sound = "/Audio/custom.ogg" }), Is.False);
        Assert.That(ServerApi.ValidPortalMessage(message with { Color = "#xyzxyz" }), Is.False);
    }

    [Test]
    public async Task OverrideFileNeverOverwritesExternalChanges()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "overrides.json");
            var values = new Dictionary<string, string> { [CCVars.GameLobbyDuration.Name] = "180" };
            using var draft = new NexusPortalOverrides(file, null, values);
            await draft.Prepare(default);
            Assert.That(draft.Commit(), Is.True);
            Assert.That(JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)), Is.EqualTo(values));

            using var stale = new NexusPortalOverrides(file, draft.Digest, []);
            await stale.Prepare(default);
            await File.WriteAllTextAsync(file, "{}");
            Assert.That(stale.Commit(), Is.False);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo("{}"));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static void InspectRegisteredVariables(IConfigurationManager config)
    {
        var registered = config.GetRegisteredCVars().ToArray();
        var reviewed = NexusPortalVariable.Create(config, []);
        var types = registered.GroupBy(k => config.GetCVarType(k).Name)
            .OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        var blocked = registered.Count(k => !NexusPortalVariable.Allowed(config.GetCVarFlags(k)));
        Assert.That(reviewed, Is.Not.Empty);
        Assert.That(reviewed.Keys.All(k => NexusPortalVariable.Allowed(config.GetCVarFlags(k))), Is.True);
        Assert.That(reviewed.Keys, Does.Contain(CCVars.LooseMagazineDespawnTime.Name));
        Assert.That(reviewed[QualificationCVars.Enabled.Name].Type, Is.EqualTo("boolean"));
        var slots = reviewed[GOVFORRecruitJob.Slots.Name];
        Assert.That(slots.Type, Is.EqualTo("integer"));
        Assert.That(slots.Min, Is.EqualTo(0));
        Assert.That(slots.Max, Is.EqualTo(64));
        Assert.That(reviewed.Keys, Does.Contain(CCVars.DeadChatEnabled.Name));
        Assert.That(reviewed.Keys, Does.Contain(RMCCVars.RMCQueenBuildingBoostSpeedMultiplier.Name));
        Assert.That(reviewed.Keys, Does.Not.Contain(CCVars.PanicBunkerDisableWithAdmins.Name));
        Assert.That(reviewed.Keys, Does.Not.Contain(CCVars.ForceOnForceUnidentifiedMarkerEnabled.Name));
        foreach (var (name, variable) in reviewed)
        {
            var value = variable.Definition.DefaultValue;
            Assert.That(variable.Parse(NexusPortalVariable.Format(value), []), Is.EqualTo(value), name);
            if (variable.Type is not ("integer" or "float"))
                continue;

            var min = variable.Min!.Value;
            var max = variable.Max!.Value;
            string Format(double number) => number.ToString(CultureInfo.InvariantCulture);
            Assert.That(variable.Parse(Format(min), []), Is.Not.Null, name);
            Assert.That(variable.Parse(Format(max), []), Is.Not.Null, name);
            Assert.That(variable.Parse(Format(min - 1), []), Is.Null, name);
            Assert.That(variable.Parse(Format(max + 1), []), Is.Null, name);
            Assert.That(variable.Parse("Infinity", []), Is.Null, name);
        }
        var report = new
        {
            registered = registered.Length,
            excludedByFlags = blocked,
            types,
            editable = reviewed.Count,
            catalog = reviewed.OrderBy(kv => kv.Key).Select(kv => new
            {
                name = kv.Key,
                type = kv.Value.Type,
                label = kv.Value.Label,
                group = kv.Value.Group,
                apply = kv.Value.Apply,
            }),
        };
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "nexus-cvar-audit.json"),
            JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    [Test]
    public async Task LobbyVoteAndAnnouncementCommandsRespectPhaseAndFlags()
    {
        // A running ballot, receipts and the forced countdown outlive an ordinary client reset.
        await using var pair = await PoolManager.GetServerClient(new() { InLobby = true, Fresh = true, Destructive = true });
        var server = pair.Server;
        var api = server.ResolveDependency<ServerApi>();
        var id = new NetUserId(Guid.NewGuid());
        var staff = new ServerApi.NexusStaffAccess(id, "PortalOperator",
            new AdminData { Active = true, Flags = AdminFlags.Round }, null);
        await server.WaitAssertion(() =>
        {
            var ticker = server.System<GameTicker>();
            var round = server.System<AuRoundSystem>();
            server.CfgMan.SetCVar(RMCCVars.RMCLobbyMinimumPlayers, 0);
            server.CfgMan.SetCVar(CCVars.VoteStartDelay, 0);
            ticker.RestartLobbyCountdown();
            ticker.PauseStart();
            round.StopVoteSequence();
            api.ConfigurePortalVariables(null);
            HttpStatusCode Execute(string action, string target = "", string phase = "lobby", object? data = null)
            {
                var command = new ServerApi.PortalCommand(Guid.NewGuid(), action, target, api.NexusInstance,
                    ticker.RoundId, phase, id.UserId, JsonSerializer.SerializeToElement(data));
                return api.ExecutePortal(staff, command, "test").Status;
            }

            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.PreRoundLobby));
            Assert.That(Execute("round.end"), Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(Execute("lobby.resume", phase: "round"), Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(Execute("lobby.resume"), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(ticker.Paused, Is.False);
            Assert.That(Execute("lobby.pause"), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(ticker.Paused, Is.True);
            Assert.That(Execute("vote.start"), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(round.PortalVotePending, Is.True);
            Assert.That(Execute("round.start"), Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(Execute("vote.cancel"), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(round.PortalVotePending, Is.False);
            Assert.That(Execute("round.map", "missing"), Is.EqualTo(HttpStatusCode.Forbidden));
            var message = new { kind = "motd", title = "", text = "Portal test", sender = "", color = "#abcdef", sound = "none" };
            Assert.That(Execute("announcement.send", data: message), Is.EqualTo(HttpStatusCode.Forbidden));
            staff.Data.Flags = AdminFlags.Moderator | AdminFlags.Server;
            Assert.That(Execute("announcement.send", data: message), Is.EqualTo(HttpStatusCode.OK));
            Assert.That(server.CfgMan.GetCVar(CCVars.MOTD), Is.EqualTo(message.text));
            Assert.That(Execute("server.restart"), Is.EqualTo(HttpStatusCode.Conflict));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ConfigUsesEffectivePermissionsVersionsAndAtMostOnceExecution()
    {
        var (server, _) = await PoolManager.GenerateServer(new PoolSettings(), TestContext.Out);
        using var lifetime = server;
        var api = server.ResolveDependency<ServerApi>();
        var config = server.ResolveDependency<IConfigurationManager>();
        var account = new NetUserId(Guid.NewGuid());
        var staff = new ServerApi.NexusStaffAccess(account, "PortalOperator",
            new AdminData { Active = true, Flags = AdminFlags.Server | AdminFlags.VarEdit }, null);

        await server.WaitAssertion(() =>
        {
            InspectRegisteredVariables(config);
            var lobby = CCVars.GameLobbyDuration;
            var initial = config.GetCVar(lobby);
            const int original = 180;
            const int next = 200;
            var dir = Directory.CreateTempSubdirectory();
            try
            {
                var file = Path.Combine(dir.FullName, "overrides.json");
                File.WriteAllText(file, JsonSerializer.Serialize(new Dictionary<string, string> { [lobby.Name] = "180" }));
                config.SetCVar(lobby, 271);
                api.ConfigurePortalVariables(file);
                config.OnCVarValueChanged += api.PortalValueChanged;
                JsonElement State() => JsonSerializer.SerializeToElement(api.PortalState(staff));
                JsonElement Lobby() => State().GetProperty("cvars").EnumerateArray()
                    .Single(v => v.GetProperty("name").GetString() == lobby.Name);
                var state = State();
                var catalog = state.GetProperty("cvars").EnumerateArray().ToArray();
                var names = catalog.Select(v => v.GetProperty("name").GetString()).ToArray();
                Assert.That(catalog.All(v => v.GetProperty("startupValue").ValueKind == JsonValueKind.String), Is.True);
                var row = Lobby();
                Assert.That(row.GetProperty("value").GetString(), Is.EqualTo("180"));
                Assert.That(row.GetProperty("saved").GetString(), Is.EqualTo("180"));
                Assert.That(row.GetProperty("startupValue").GetString(), Is.EqualTo("271"));
                Assert.That(row.GetProperty("defaultValue").GetString(), Is.EqualTo(NexusPortalVariable.Format(lobby.DefaultValue)));
                Assert.That(names, Does.Contain(lobby.Name));
                Assert.That(names, Does.Not.Contain(CCVars.AdminApiToken.Name));
                Assert.That(names, Does.Not.Contain(CCVars.DiscordRoundUpdateWebhook.Name));
                Assert.That(state.GetProperty("adminsVisible").GetBoolean(), Is.False);
                var version = api.PortalVersion(lobby.Name);
                JsonElement Data(string name, string value, string v) => JsonSerializer.SerializeToElement(new
                {
                    changes = new[] { new { name, value, version = v } },
                    persist = false,
                });
                var first = new ServerApi.PortalCommand(Guid.NewGuid(), "cvar.set", "", api.NexusInstance,
                    state.GetProperty("round").GetInt32(), state.GetProperty("phase").GetString()!,
                    account.UserId, Data(lobby.Name, next.ToString(), version));

                HttpStatusCode Execute(ServerApi.PortalCommand command, string digest = "a") =>
                    api.ExecutePortal(staff, command, digest).Status;
                staff.Data.Flags = AdminFlags.Server;
                Assert.That(Execute(first), Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(State().GetProperty("cvars").GetArrayLength(), Is.Zero);
                staff.Data.Flags |= AdminFlags.VarEdit;
                var lockName = CCVars.GamemodeLockRounds.Name;
                var restricted = first with { Id = Guid.NewGuid(), Data = Data(lockName, "2", api.PortalVersion(lockName)) };
                staff.Data.Flags |= AdminFlags.Round;
                Assert.That(Execute(restricted), Is.EqualTo(HttpStatusCode.Forbidden));
                staff.Data.Flags &= ~AdminFlags.Round;
                Assert.That(Execute(first with { Account = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Forbidden));
                Assert.That(Execute(first with { Instance = Guid.NewGuid() }), Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(Execute(first with { Id = Guid.NewGuid(), Round = first.Round + 1 }), Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(Execute(first with { Id = Guid.NewGuid(), Phase = "stale" }), Is.EqualTo(HttpStatusCode.Conflict));
                foreach (var bad in new[]
                         {
                             Data(CCVars.AdminApiToken.Name, "invalid", "0"),
                             Data(lobby.Name, "90000", version),
                             Data(CCVars.VoteRestartRequiredRatio.Name, "NaN", "0"),
                             Data(CCVars.GamemodeLockPreset.Name, "missing,invalid", "0"),
                         })
                    Assert.That(Execute(first with { Id = Guid.NewGuid(), Data = bad }), Is.EqualTo(HttpStatusCode.BadRequest));

                var invalidBatch = JsonSerializer.SerializeToElement(new
                {
                    changes = new[]
                    {
                        new { name = lobby.Name, value = next.ToString(), version },
                        new { name = CCVars.SoftMaxPlayers.Name, value = "120", version = "outdated" },
                    },
                    persist = false,
                });
                Assert.That(Execute(first with { Id = Guid.NewGuid(), Data = invalidBatch }), Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(config.GetCVar(lobby), Is.EqualTo(original));

                var enabled = QualificationCVars.Enabled;
                var slots = GOVFORRecruitJob.Slots;
                var originalEnabled = config.GetCVar(enabled);
                var originalSlots = config.GetCVar(slots);
                var targetSlots = originalSlots == 0 ? 64 : 0;
                var qualifications = JsonSerializer.SerializeToElement(new
                {
                    changes = new[]
                    {
                        new { name = enabled.Name, value = NexusPortalVariable.Format(!originalEnabled), version = api.PortalVersion(enabled.Name) },
                        new { name = slots.Name, value = NexusPortalVariable.Format(targetSlots), version = api.PortalVersion(slots.Name) },
                    },
                    persist = false,
                });
                Assert.That(Execute(first with { Id = Guid.NewGuid(), Data = qualifications }), Is.EqualTo(HttpStatusCode.OK));
                Assert.That(config.GetCVar(enabled), Is.EqualTo(!originalEnabled));
                Assert.That(config.GetCVar(slots), Is.EqualTo(targetSlots));
                config.SetCVar(enabled, originalEnabled);
                config.SetCVar(slots, originalSlots);

                var result = api.ExecutePortal(staff, first, "a");
                Assert.That(result.Status, Is.EqualTo(HttpStatusCode.OK));
                Assert.That(config.GetCVar(lobby), Is.EqualTo(next));
                api.ConfigurePortalVariables(file);
                var changed = Lobby();
                Assert.That(changed.GetProperty("value").GetString(), Is.EqualTo("200"));
                Assert.That(changed.GetProperty("saved").GetString(), Is.EqualTo("180"));
                Assert.That(changed.GetProperty("startupValue").GetString(), Is.EqualTo("271"));
                var applied = result.Versions![lobby.Name];
                Assert.That(applied, Is.Not.EqualTo(version));
                Assert.That(Execute(first), Is.EqualTo(HttpStatusCode.OK));
                Assert.That(api.PortalVersion(lobby.Name), Is.EqualTo(applied));
                Assert.That(Execute(first, "different"), Is.EqualTo(HttpStatusCode.Conflict));

                config.SetCVar(lobby, next + 1);
                config.SetCVar(lobby, next);
                var restore = first with { Id = Guid.NewGuid(), Data = Data(lobby.Name, "150", applied) };
                Assert.That(Execute(restore), Is.EqualTo(HttpStatusCode.Conflict));
                Assert.That(config.GetCVar(lobby), Is.EqualTo(next));
            }
            finally
            {
                config.OnCVarValueChanged -= api.PortalValueChanged;
                config.SetCVar(lobby, initial);
                dir.Delete(true);
            }
        });
    }
}
