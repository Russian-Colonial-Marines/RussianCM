using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusLabels;

namespace Content.DiscordBot.Modules;

internal static partial class NexusCards
{
    internal static readonly string[] Outcomes =
        ["Resolved", "NoViolation", "IC", "InsufficientEvidence", "Escalated", "Duplicate", "Technical"];

    internal static string OutcomeLabel(string? key) => key switch
    {
        "Resolved" => "Проблема решена",
        "NoViolation" => "Нарушение не установлено",
        "IC" => "Игровая ситуация",
        "InsufficientEvidence" => "Недостаточно информации",
        "Escalated" => "Передано на рассмотрение",
        "Duplicate" => "Дубликат",
        "Technical" => "Техническая проблема",
        _ => "Без категории",
    };

    private static void ContextField(EmbedBuilder card, JsonElement context)
    {
        var fields = new List<string>();
        foreach (var key in new[] { "character", "job", "faction", "squad", "location", "condition" })
        {
            if (Text(context, key) is { Length: > 0 } value)
                fields.Add(value);
        }

        var lines = new List<string>();
        if (fields.Count > 0)
            lines.Add(string.Join(" · ", fields));
        if (Text(context, "incidentTime") is {} time)
            lines.Add($"Момент события в раунде · {time.Split('.')[0]}");
        foreach (var damage in Items(context, "damage").Where(d => d.ValueKind == JsonValueKind.String).Take(3))
            lines.Add(damage.GetString()!);
        if (lines.Count > 0)
            card.AddField("На момент обращения", SafeText(string.Join('\n', lines), 650, multiline: true));
    }

    private static void Breakdown(EmbedBuilder card, JsonElement[] rounds)
    {
        var outcomes = rounds.Select(r => Property(r, "outcomes")).Where(o => o.ValueKind == JsonValueKind.Object)
            .SelectMany(o => o.EnumerateObject()).Where(p => p.Value.ValueKind == JsonValueKind.Number)
            .GroupBy(p => OutcomeLabel(p.Name)).Select(g => $"{g.Key} · {g.Sum(p => p.Value.GetInt32())}").ToArray();
        if (outcomes.Length > 0)
            card.AddField("Итоги закрытых обращений", string.Join('\n', outcomes));

        var modes = rounds.SelectMany(r => Items(r, "modes")).GroupBy(m => Text(m, "mode"))
            .Select(g => $"{(g.Key is null or "Unknown" ? "Неизвестно" : g.Key)} · {g.Sum(m => Number(m, "opened"))}")
            .ToArray();
        if (modes.Length > 0)
            card.AddField("Обращения по режимам", SafeText(string.Join(", ", modes), 500));

        var hours = rounds.SelectMany(r => Items(r, "hoursMsk")).GroupBy(h => Number(h, "hour")).OrderBy(g => g.Key)
            .Select(g => $"{g.Key:00} ч — {g.Sum(h => Number(h, "opened"))}").ToArray();
        if (hours.Length > 0)
            card.AddField("Нагрузка по часам · МСК", string.Join(", ", hours));

        if (rounds.Any(r => Property(r, "followUpSample").ValueKind == JsonValueKind.Number))
            card.AddField("Уточнения", $"Ждём игрока · {rounds.Sum(r => Number(r, "waitingForPlayer"))}\n" +
                $"Снова ждут ответа · {rounds.Sum(r => Number(r, "pendingFollowUps"))}");
    }
}
