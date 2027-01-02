using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Content.Server._RuMC14.Nexus;

public sealed partial class NexusTicketJournal
{
    public async Task<object> MeasureAsync(int firstRound, int lastRound, CancellationToken cancel)
    {
        var roundStats = new List<object>();
        var missing = new List<int>();
        var processedBytes = 0L;
        for (var round = firstRound; round <= lastRound; round++)
        {
            if (!TryGetArchivePath(round, out var path))
            {
                missing.Add(round);
                continue;
            }

            processedBytes += new System.IO.FileInfo(path).Length;
            if (processedBytes > 64 * 1024 * 1024)
                return new { rounds = roundStats, unavailable = missing, nextRound = (int?) round };

            var stats = new Dictionary<(int, Guid), TicketMeasurement>();
            await foreach (var line in ReadRoundAsync(path, round, cancel))
                MeasureLine(stats, line, line.Timestamp);
            roundStats.Add(Summary(round, stats.Values));
        }

        return new { rounds = roundStats, unavailable = missing, nextRound = (int?) null };
    }

    // Per-ticket counters survive replacement of a player's latest ticket. They never store text.
    private readonly Dictionary<(int, Guid), TicketMeasurement> _current = new();

    internal void ResetTickets()
    {
        _activity.Clear();
        _current.Clear();
    }

    internal object CurrentMetrics() => Summary(_ticker.RoundId, _current.Values);

    private static void MeasureLine(Dictionary<(int, Guid), TicketMeasurement> stats, NexusTicketJournalLine line,
        DateTime began)
    {
        var key = (line.TicketId, line.Player);
        if (!stats.TryGetValue(key, out var ticket))
            stats[key] = ticket = new TicketMeasurement(began);
        ticket.Add(line);
    }

    private static double? Median(double[] sorted)
        => sorted.Length == 0 ? null : (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;

    internal static object Summary(int round, ICollection<TicketMeasurement> stats)
    {
        var replies = stats.Where(t => t.Reply != null).Select(t => t.Reply!.Value).Order().ToArray();
        var closeTimes = stats.Where(t => t.Close != null).Select(t => t.Close!.Value).ToArray();
        var followUps = stats.SelectMany(t => t.FollowUps).Order().ToArray();
        var ownership = stats.Where(t => t.LastAssignee != null).GroupBy(t => t.LastAssignee)
            .Select(group => new { assignee = group.Key, tickets = group.Count() }).OrderByDescending(item => item.tickets)
            .ThenBy(item => item.assignee, StringComparer.Ordinal).ToArray();
        double? meanFirst = replies.Length == 0 ? null : replies.Average();
        double? p95 = replies.Length == 0 ? null : replies[(int) Math.Ceiling(replies.Length * 0.95) - 1];
        double? meanClose = closeTimes.Length == 0 ? null : closeTimes.Average();
        return new
        {
            round, opened = stats.Count, answered = replies.Length, closed = closeTimes.Length,
            unanswered = stats.Count - replies.Length, unclosed = stats.Count - closeTimes.Length,
            reopened = stats.Sum(t => t.Reopened),
            waiting = stats.Count(t => t.Close == null && t.WaitingSince != null),
            waitingForPlayer = stats.Count(t => t.Close == null && t.WaitingForPlayer),
            pendingFollowUps = stats.Count(t => t.Close == null && t.Reply != null && t.WaitingSince != null),
            followUpSample = followUps.Length, medianFollowUpSeconds = Median(followUps),
            outcomes = stats.Where(t => t.Close != null).GroupBy(t => t.Outcome ?? "Unknown")
                .ToDictionary(group => group.Key, group => group.Count()),
            hoursMsk = stats.GroupBy(t => t.HourMsk).OrderBy(g => g.Key)
                .Select(g => new { hour = g.Key, opened = g.Count() }).ToArray(),
            modes = stats.GroupBy(t => t.Mode ?? "Unknown").Select(g => new { mode = g.Key, opened = g.Count() }).ToArray(),
            // Preserve both the live and archived API field names.
            open = stats.Count - closeTimes.Length, replySample = replies.Length,
            meanFirstResponse = meanFirst, medianFirstResponse = Median(replies), p95FirstResponse = p95,
            meanFirstResponseSeconds = meanFirst, medianFirstResponseSeconds = Median(replies),
            p95FirstResponseSeconds = p95, meanClose, meanCloseSeconds = meanClose, ownership,
        };
    }

    internal sealed class TicketMeasurement(DateTime began)
    {
        public readonly int HourMsk = (began.ToUniversalTime().Hour + 3) % 24;
        public readonly List<double> FollowUps = new();
        public DateTime? WaitingSince;
        public bool WaitingForPlayer;
        public double? Reply;
        public double? Close;
        public int Reopened;
        public string? LastAssignee;
        public string? Outcome;
        public string? Mode;

        public void Add(NexusTicketJournalLine line)
        {
            var elapsed = Math.Max(0, (line.Timestamp - began).TotalSeconds);
            Mode ??= line.Mode;
            if (line.Status != null)
                WaitingForPlayer = line.WaitingForPlayer;
            if (line.Status == "Closed")
            {
                Close ??= elapsed;
                Outcome = line.Outcome;
                WaitingSince = null;
            }
            else if (line.Status is "Open" or "Claimed" && Close != null)
            {
                Reopened++;
                Close = null;
                Outcome = null;
            }

            if (line.ClaimedBy != null)
                LastAssignee = line.ClaimedBy;

            if (Close != null || line.StaffOnly || line.Acknowledgement ||
                line.Author is not {} author || author == Guid.Empty)
                return;
            if (author == line.Player)
            {
                WaitingSince ??= line.Timestamp;
                WaitingForPlayer = false;
                return;
            }

            if (Reply != null && WaitingSince is {} since)
                FollowUps.Add(Math.Max(0, (line.Timestamp - since).TotalSeconds));
            Reply ??= elapsed;
            WaitingSince = null;
        }
    }
}
