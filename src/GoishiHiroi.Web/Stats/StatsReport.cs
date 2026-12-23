using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Game;
using Microsoft.EntityFrameworkCore;

namespace GoishiHiroi.Web.Stats;

public sealed record StatsReport(
    DateTime GeneratedAt,
    int PlayersAllTime,
    int PlayersToday,
    int PlayersLast7Days,
    int VisitsLast7Days,
    IReadOnlyList<DayRow> Days,
    string PackName,
    int PlayersFinished,
    IReadOnlyList<LevelRow> Levels);

/// <summary>Visits = times the game was opened; Players = different players that day.</summary>
public sealed record DayRow(DateOnly Day, int Visits, int Players);

/// <param name="Reached">Players who opened this level.</param>
/// <param name="Solved">Players who cleared it.</param>
/// <param name="FailsPerSolver">Average failed attempts (stuck or restarted) before a player's first clear.</param>
/// <param name="MedianSeconds">Typical time from opening the level to clearing it (first clear per player).</param>
/// <param name="AtLevel">Players for whom this is the furthest level they've reached right now.</param>
/// <param name="StoppedHere">Of those, players who haven't played for 7 days or more.</param>
public sealed record LevelRow(
    int Level,
    int Size,
    string? Label,
    int Reached,
    int Solved,
    double? FailsPerSolver,
    int? MedianSeconds,
    int AtLevel,
    int StoppedHere)
{
    public double? SolveRate => Reached == 0 ? null : (double)Solved / Reached;
}

public static class StatsQueries
{
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromDays(7);

    public static async Task<StatsReport> BuildAsync(GameDb db, LevelPack pack, DateTime nowUtc, CancellationToken ct = default)
    {
        var today = nowUtc.Date;
        var since30 = today.AddDays(-29);
        var since7 = today.AddDays(-6);

        // ---- visits
        var visits = db.PlayEvents.Where(e => e.Kind == PlayEventKind.Visit);

        var dayCounts = await visits
            .Where(e => e.At >= since30)
            .GroupBy(e => e.At.Date)
            .Select(g => new { Day = g.Key, Visits = g.Count(), Players = g.Select(e => e.PlayerId).Distinct().Count() })
            .ToListAsync(ct);

        var days = Enumerable.Range(0, 30)
            .Select(i => since30.AddDays(i))
            .Select(d => dayCounts.FirstOrDefault(c => c.Day == d) is { } c
                ? new DayRow(DateOnly.FromDateTime(d), c.Visits, c.Players)
                : new DayRow(DateOnly.FromDateTime(d), 0, 0))
            .Reverse() // newest first
            .ToList();

        var playersAllTime = await db.PlayEvents.Select(e => e.PlayerId).Distinct().CountAsync(ct);
        var playersToday = await visits.Where(e => e.At >= today).Select(e => e.PlayerId).Distinct().CountAsync(ct);
        var players7 = await visits.Where(e => e.At >= since7).Select(e => e.PlayerId).Distinct().CountAsync(ct);
        var visits7 = await visits.CountAsync(e => e.At >= since7, ct);

        // ---- levels
        // Loaded into memory and worked out here: simple to read, and quick enough for many
        // thousands of players. With far more, switch to daily summary tables.
        var events = await db.PlayEvents
            .Where(e => e.Pack == pack.Id && e.Level != null && e.Kind != PlayEventKind.Visit)
            .Select(e => new LevelEvent(e.PlayerId, e.Level!.Value, e.Kind, e.At, e.ElapsedMs))
            .ToListAsync(ct);

        var byLevel = events.GroupBy(e => e.Level).ToDictionary(g => g.Key, g => g.ToList());

        // Where every player is now: one past their highest cleared level.
        var players = events.GroupBy(e => e.Player).Select(g => new
        {
            Current = g.Where(e => e.Kind == PlayEventKind.Solved).Select(e => e.Level).DefaultIfEmpty(0).Max() + 1,
            LastSeen = g.Max(e => e.At),
        }).ToList();

        var rows = pack.Levels.Select(level =>
        {
            var list = byLevel.GetValueOrDefault(level.Id) ?? [];

            var firstSolve = list
                .Where(e => e.Kind == PlayEventKind.Solved)
                .GroupBy(e => e.Player)
                .ToDictionary(g => g.Key, g => g.MinBy(e => e.At)!);

            var failsBeforeSolve = firstSolve.Select(s => list.Count(e =>
                e.Player == s.Key && e.At < s.Value.At && e.Kind is PlayEventKind.Stuck or PlayEventKind.Restarted));

            var here = players.Where(p => p.Current == level.Id).ToList();

            return new LevelRow(
                level.Id,
                level.Size,
                level.Label,
                Reached: list.Where(e => e.Kind == PlayEventKind.LevelOpened).Select(e => e.Player).Distinct().Count(),
                Solved: firstSolve.Count,
                FailsPerSolver: firstSolve.Count == 0 ? null : failsBeforeSolve.Average(),
                MedianSeconds: Median(firstSolve.Values.Where(s => s.ElapsedMs is not null).Select(s => s.ElapsedMs!.Value / 1000)),
                AtLevel: here.Count,
                StoppedHere: here.Count(p => nowUtc - p.LastSeen >= StoppedAfter));
        }).ToList();

        return new StatsReport(
            nowUtc, playersAllTime, playersToday, players7, visits7, days,
            pack.Name,
            PlayersFinished: players.Count(p => p.Current > pack.Count),
            rows);
    }

    private static int? Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0) return null;
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private sealed record LevelEvent(Guid Player, int Level, PlayEventKind Kind, DateTime At, int? ElapsedMs);
}
