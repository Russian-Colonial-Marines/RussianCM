using System.Net;
using System.Text.Json;
using Content.DiscordBot.Modules;
using NUnit.Framework;

namespace Nexus.Ui.Tests;

[TestFixture]
public sealed class AHelpIncidentTests
{
    private static readonly Guid Server = Guid.NewGuid();
    private static readonly Guid Player = Guid.NewGuid();
    private static readonly NexusAccess Staff = new(true, true, true, true, true, true);
    private static readonly NexusAccess Personal = new(false, false, false, false, false, false);

    private static JsonElement Detail() => JsonSerializer.SerializeToElement(new
    {
        instance = Server, actorKey = "actor", round = 17, total = 0, history = Array.Empty<object>(),
        ticket = new
        {
            id = 3, player = Player, playerName = "Sokol", revision = 77, version = "v7", claimedByMe = true,
            status = "Claimed", waitingForPlayer = true, incidentId = 2, incidentMembers = new[] { 3, 5 },
            handoff = "OnlyStaff", canCloseIncident = true, context = new { character = "PrivateCharacter" },
        },
    });

    [Test]
    public async Task LinkBindsBothTicketsBeforeConfirmation()
    {
        var desk = NexusWorkspace.Render(new("tickets/history", "Обращение"), Detail(), Staff, "");
        var link = desk.Options.Values.Single(s => s.Action == "link");
        Assert.Throws<NexusNotice>(() => NexusForms.Read(link, "3"));
        var request = NexusForms.Read(link, "№4");
        var flow = new NexusWorkflow((_, path, body) =>
        {
            Assert.That(body, Is.Null);
            Assert.That(path, Is.EqualTo("tickets/history?ticket=4"));
            return Task.FromResult((HttpStatusCode.OK, JsonSerializer.Serialize(new
            {
                instance = Server, actorKey = "actor", round = 17,
                ticket = new { id = 4, playerName = "Other", revision = 93, status = "Open",
                    incidentId = 3, incidentMembers = new[] { 4, 8 } },
            })));
        });
        var preview = (await flow.Run(3, request, "")).Panel;
        Assert.That(preview.Card.Description, Does.Contain("Other").And.Contain("№3, №5").And.Contain("№4, №8"));
        var action = preview.Options.Values.Single(s => s.Confirm);
        var body = JsonSerializer.SerializeToElement(NexusWorkflow.Mutation(action).Body);
        Assert.That(body.GetProperty("OtherId").GetInt32(), Is.EqualTo(4));
        Assert.That(body.GetProperty("Revision").GetInt32(), Is.EqualTo(77));
        Assert.That(body.GetProperty("OtherRevision").GetInt32(), Is.EqualTo(93));
    }

    [TestCase("close")]
    [TestCase("incident-close")]
    public void ClosureRequiresASelectedOutcome(string action)
    {
        var desk = NexusWorkspace.Render(new("tickets/history", "Обращение"), Detail(), Staff, "");
        var close = desk.Options.Values.Single(s => s.Action == action);
        Assert.Throws<NexusNotice>(() => NexusForms.Read(close, "Итог"));
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(close with { Text = "Итог", Confirm = true }));
        Assert.That(NexusForms.Read(close, "Итог", ticketOption: "1").Outcome, Is.EqualTo("Resolved"));
    }

    [Test]
    public void IncidentRequiresExplicitConfirmationAndShowsRecipients()
    {
        var desk = NexusWorkspace.Render(new("tickets/history", "Обращение"), Detail(), Staff, "");
        Assert.That(desk.Card.Description, Does.Contain("Инцидент №2").And.Contain("Ждём игрока"));
        Assert.That(desk.Card.Fields.Any(f => f.Value.Contains("PrivateCharacter")), Is.True);
        Assert.That(desk.Options.Values.Any(s => s.Action == "ask"), Is.True);
        var close = desk.Options.Values.Single(s => s.Action == "incident-close");
        Assert.That(NexusForms.Create(close, "nx:panel:0").Title, Does.Contain("инцидент"));
        Assert.Throws<NexusNotice>(() => NexusForms.Read(close, "Общий итог", ticketOption: "8"));
        var parsed = NexusForms.Read(close, "Общий итог", ticketOption: "6");
        Assert.Throws<NexusNotice>(() => NexusWorkflow.Mutation(parsed));
        var preview = NexusForms.Preview(parsed);
        Assert.That(preview.Card.Description, Does.Contain("№3, №5").And.Contain("Дубликат"));
        var body = NexusWorkflow.Mutation(preview.Options.Values.Single(s => s.Confirm)).Body;
        Assert.That(JsonSerializer.SerializeToElement(body).GetProperty("Outcome").GetString(), Is.EqualTo("Duplicate"));
        var personal = NexusCards.Build("tickets/self", "Мой ахелп", Detail(), 1);
        var visible = personal.Description + string.Join("", personal.Fields.Select(f => f.Value));
        Assert.That(visible, Does.Contain("ждёт твоего ответа").And.Not.Contain("OnlyStaff")
            .And.Not.Contain("PrivateCharacter").And.Not.Contain("Инцидент"));
    }

    [Test]
    public void PersonalArchiveIsReadOnlyAndPreservesOnlyPublicBodies()
    {
        var panel = NexusWorkspace.Render(new("tickets/self", "Мой ахелп"), JsonSerializer.SerializeToElement(new
        {
            instance = Server, actorKey = "actor", round = 18, canWrite = true, archiveAvailable = true,
            ticket = new { id = 10, status = "Closed", version = "a", canSupplement = true },
            history = Array.Empty<object>(),
        }), Personal, "");
        var supplement = NexusForms.Read(panel.Options.Values.Single(s => s.Action == "player-supplement"), "Детали");
        var body = NexusWorkflow.Mutation(supplement with { Confirm = true }).Body;
        Assert.That(JsonSerializer.SerializeToElement(body).GetProperty("Supplement").GetBoolean(), Is.True);
        var view = NexusForms.Read(panel.Options.Values.Single(s => s.Action == "personal-archive"), "17").View;
        Assert.That(view.Path, Is.EqualTo("tickets/self/archive?round=17"));
        var archive = NexusWorkspace.Render(view, JsonSerializer.SerializeToElement(new
        {
            round = 17,
            history = new object[]
            {
                new { ticketId = 2, fromMe = true, text = "Question", authorName = "StaffName" },
                new { ticketId = 2, text = "Note", staffOnly = true },
                new { ticketId = 2, text = "PublicResult", closed = true },
            },
        }), Personal, "");
        Assert.That(archive.Card.Fields.Length, Is.EqualTo(2));
        Assert.That(archive.Card.Fields.Last().Name, Does.Contain("Итог").And.Contain("№2"));
        Assert.That(archive.Options.Values.Any(s => s.Writes || s.UsesForm), Is.False);
    }

    [Test]
    public void StaffSummaryIncludesFollowUpsOutcomesAndLoad()
    {
        var data = JsonSerializer.SerializeToElement(new
        {
            opened = 2, round = 17, followUpSample = 1, medianFollowUpSeconds = 41,
            outcomes = new { Technical = 1 }, hoursMsk = new[] { new { hour = 9, opened = 2 } },
            modes = new[] { new { mode = "ForceOnForce", opened = 2 } },
        });
        var card = NexusCards.Build("staff/ticket-metrics", "Сводка", data, 1);
        var visible = string.Join(" ", card.Fields.Select(f => f.Value));
        Assert.That(visible, Does.Contain("41 с").And.Contain("Техническая проблема").And.Contain("09 ч").And.Contain("ForceOnForce"));
        var archive = JsonSerializer.SerializeToElement(new { rounds = new[] { data } });
        var period = NexusCards.Build("staff/ticket-metrics", "Сводка", archive, 1);
        Assert.That(period.Description, Does.Contain("после уточнения 41 с").And.Contain("первый ответ —"));
    }
}
