using System.Globalization;
using System.IO;
using System.Linq;
using EnumeratorCancellation = System.Runtime.CompilerServices.EnumeratorCancellationAttribute;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Events;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.GameTicking;
using Robust.Shared.ContentPack;

namespace Content.Server._RuMC14.Nexus;

public sealed record NexusTicketJournalLine(int Round, int TicketId, Guid Player, DateTime Timestamp,
    string? PlayerName, string? Status, string? ClaimedBy, Guid? Author, string? Text, bool StaffOnly,
    bool Acknowledgement = false, string? PublicText = null, string? Outcome = null,
    string? Mode = null, int? IncidentId = null, bool WaitingForPlayer = false);

public sealed partial class NexusTicketJournal : EntitySystem
{
    [Dependency] private IResourceManager _resources = default!;
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private ServerApi _api = default!;

    private const long MaxFileBytes = 24 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Channel<NexusTicketJournalLine> _channel =
        Channel.CreateBounded<NexusTicketJournalLine>(new BoundedChannelOptions(1024) { SingleReader = true });
    private string? _directory;
    private TimeSpan _retention;
    private Task? _writer;
    private NexusTicketForum? _forum;
    private int _backlogReported;

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ => ResetTickets());
        SubscribeLocalEvent<RoundStartingEvent>(ev => MoveForumLobbyTickets(ev.Id));
        if (!int.TryParse(Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_ARCHIVE_DAYS"), out var days) ||
            days is < 1 or > 365 || _resources.UserData.RootDir is not {} root)
        {
            if (_api.ForumAccess != null)
                Log.Warning("Nexus forum feed requires a persistent user data directory and archive retention of 1–365 days.");
            return;
        }

        _directory = Path.Combine(root, "Nexus", "AHelp");
        _retention = TimeSpan.FromDays(days);
        _writer = Task.Run(WriteLoopAsync);
        if (_api.ForumAccess is {} access)
            _api.ForumFeed = new NexusForumFeed(_directory, access, _retention, message => Log.Warning(message));
        else if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_FORUM_KEY")) &&
                 string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RUCM_NEXUS_AHELP_FORUM_ID")))
            _forum = NexusTicketForum.Create(Path.Combine(_directory, "DiscordForum"), _retention, message => Log.Warning(message));
        else
            Log.Warning("Nexus forum feed configuration is incomplete or invalid. Forum delivery is disabled.");
    }

    public override void Shutdown()
    {
        _channel.Writer.TryComplete();
        var feed = _api.ForumFeed;
        _api.ForumFeed = null;
        feed?.Dispose();
        _forum?.Dispose();
        if (_writer is { } writer && !writer.Wait(TimeSpan.FromSeconds(2)))
            Log.Warning("Nexus AHelp journal is still flushing.");
    }

    public void RecordStatus(CMUTicketInfo ticket, string? author = null, string? body = null, string? kind = "status")
    {
        var activity = GetActivity(ticket);
        Advance(activity);
        if (ticket.Status == CMUTicketStatus.Closed)
            activity.WaitingSince = null;
        var round = _ticker.RoundId;
        if (_api.ForumFeed is {} feed && kind != null)
            RecordForumEvent(feed, ticket, round, DateTime.UtcNow, kind, author, body);
        var line = new NexusTicketJournalLine(round, ticket.Id, ticket.Player.UserId, DateTime.UtcNow,
            ticket.PlayerName, ticket.Status.ToString(), ticket.ClaimedByName, null, ticket.CloseReason, true,
            PublicText: ticket.Status == CMUTicketStatus.Closed ? ticket.CloseReason : null,
            Outcome: ticket.Outcome?.ToString(), Mode: _ticker.CurrentPreset?.ID ?? _ticker.Preset?.ID,
            IncidentId: ticket.IncidentId, WaitingForPlayer: ticket.WaitingForPlayer);
        MeasureLine(_current, line, ticket.OpenedAt.ToUniversalTime());
        if (round <= 0 || _directory == null)
            return;

        Enqueue(line);
        _forum?.Queue(line);
    }

    public void RecordLine(CMUTicketInfo ticket, CMUTicketMessageEntry line, string? author = null, string? body = null)
    {
        var acknowledgement = TrackMessage(ticket, line);
        var round = _ticker.RoundId;
        if (_api.ForumFeed is {} feed && !acknowledgement)
            RecordForumMessage(feed, ticket, round, line, author, body);
        // The rendered admin line can contain staff identities and internal command links. Store
        // the original public message separately so the personal archive never needs a fallback.
        var entry = new NexusTicketJournalLine(round, ticket.Id, ticket.Player.UserId, line.SentAt.ToUniversalTime(),
            null, null, null, line.TrueSender.UserId, line.Text, line.AdminOnly, acknowledgement,
            PublicText: !line.AdminOnly && line.TrueSender != SharedBwoinkSystem.SystemUserId
                ? line.PlayerVisibleText : null, IncidentId: ticket.IncidentId);
        MeasureLine(_current, entry, ticket.OpenedAt.ToUniversalTime());
        if (round > 0 && _directory != null)
            Enqueue(entry);
    }

    private void Enqueue(NexusTicketJournalLine line)
    {
        if (_directory == null || _channel.Writer.TryWrite(line))
            return;
        if (Interlocked.Exchange(ref _backlogReported, 1) == 0)
            Log.Warning("Nexus AHelp journal queue is full. Gameplay AHelp remains available.");
    }

    private string RoundPath(int round) => Path.Combine(_directory!,
        round.ToString(CultureInfo.InvariantCulture) + ".jsonl");

    private async Task WriteLoopAsync()
    {
        var nextPrune = DateTime.UtcNow;
        await foreach (var line in _channel.Reader.ReadAllAsync())
        {
            try
            {
                Directory.CreateDirectory(_directory!);
                if (DateTime.UtcNow >= nextPrune)
                {
                    Prune(DateTime.UtcNow);
                    nextPrune = DateTime.UtcNow.AddHours(1);
                }

                var path = RoundPath(line.Round);
                var entry = JsonSerializer.Serialize(line, JsonOptions) + "\n";
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        var file = new FileInfo(path);
                        if (!file.Exists || file.Length < MaxFileBytes)
                            await File.AppendAllTextAsync(path, entry);
                        else if (Interlocked.Exchange(ref _backlogReported, 1) == 0)
                            Log.Warning("Nexus AHelp journal reached the per-round file limit.");
                        break;
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(250 * (attempt + 1)));
                    }
                }

                if (_channel.Reader.Count < 128)
                    Interlocked.Exchange(ref _backlogReported, 0);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Error($"Nexus AHelp journal write failed ({ex.GetType().Name}).");
            }
        }
    }

    private void Prune(DateTime now)
    {
        foreach (var path in Directory.EnumerateFiles(_directory!, "*.jsonl"))
        {
            if (int.TryParse(Path.GetFileNameWithoutExtension(path), out _) &&
                File.GetLastWriteTimeUtc(path) < now - _retention)
                File.Delete(path);
        }
    }

    public async Task<IReadOnlyList<NexusTicketJournalLine>?> ReadAsync(int round, Guid? player, int? ticket,
        int offset, int limit, CancellationToken cancel)
    {
        if (!TryGetArchivePath(round, out var path))
            return null;

        var wanted = offset + limit;
        var tail = new Queue<NexusTicketJournalLine>(wanted);
        await foreach (var entry in ReadRoundAsync(path, round, cancel))
        {
            if ((player != null && entry.Player != player) || (ticket != null && entry.TicketId != ticket))
                continue;
            if (tail.Count == wanted)
                tail.Dequeue();
            tail.Enqueue(entry);
        }

        return tail.Reverse().Skip(offset).Take(limit).ToArray();
    }

    internal bool ArchiveEnabled => _directory != null;

    internal sealed record PersonalLine(int TicketId, DateTime SentAt, string Text, bool FromMe, bool Closed);

    // Match the linked account before paging. Never return the journal DTO, even to its author:
    // it also holds admin names, private markup, incident links and assignment metadata.
    internal static PersonalLine? PersonalEntry(NexusTicketJournalLine line, Guid player)
    {
        if (player == Guid.Empty || line.Player != player || string.IsNullOrEmpty(line.PublicText))
            return null;
        if (line.Status == "Closed" && line.Author == null)
            return new PersonalLine(line.TicketId, line.Timestamp, line.PublicText, false, true);
        if (line.Status != null || line.StaffOnly || line.Author is not {} author || author == Guid.Empty)
            return null;
        return new PersonalLine(line.TicketId, line.Timestamp, line.PublicText, author == player, false);
    }

    internal async Task<object?> ReadPersonalAsync(int round, Guid player, int offset, int limit,
        CancellationToken cancel)
    {
        if (!TryGetArchivePath(round, out var path))
            return null;

        var tail = new Queue<PersonalLine>();
        var total = 0;
        await foreach (var entry in ReadRoundAsync(path, round, cancel))
        {
            if (PersonalEntry(entry, player) is not {} line)
                continue;
            total++;
            if (tail.Count == offset + limit)
                tail.Dequeue();
            tail.Enqueue(line);
        }

        return total == 0 ? null : new { round, total, history = tail.Reverse().Skip(offset).Take(limit).ToArray() };
    }

    private bool TryGetArchivePath(int round, out string path)
    {
        path = _directory == null ? "" : RoundPath(round);
        return path.Length > 0 && File.Exists(path) && File.GetLastWriteTimeUtc(path) >= DateTime.UtcNow - _retention;
    }

    private static async IAsyncEnumerable<NexusTicketJournalLine> ReadRoundAsync(string path, int round,
        [EnumeratorCancellation] CancellationToken cancel)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = new StreamReader(file);
        while (await reader.ReadLineAsync(cancel) is {} raw)
        {
            // Public and formatted copies can each contain 4000 escaped UTF-16 code units.
            if (raw.Length > 96_000)
                continue;

            NexusTicketJournalLine? entry;
            try
            {
                entry = JsonSerializer.Deserialize<NexusTicketJournalLine>(raw, JsonOptions);
            }
            catch (JsonException)
            {
                // A write interrupted by shutdown can end with an incomplete line.
                continue;
            }

            if (entry?.Round == round)
                yield return entry;
        }
    }
}
