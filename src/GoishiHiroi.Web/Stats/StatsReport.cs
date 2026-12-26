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
    IReadOnlyList<LevelRow> Levels,
    IReadOnlyList<DailyRow> Daily);

/// <summary>Visits = times the game was opened; Players = different players that day.</summary>
public sealed record DayRow(DateOnly Day, int Visits, int Players);

/// <param name="Reached">Players who opened this level.</param>
/// <param name="Solved">Players who cleared it.</param>
/// <param name="FailsPerSolver">Average failed attempts (stuck or restarted) before a player's first clear.</param>
/// <param name="MedianSeconds">Typical time from opening the level to clearing it (first clear per player).</param>
/// <param name="Hinted">Players who asked for a hint on this level.</param>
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
    int Hinted,
    int AtLevel,
    int StoppedHere)
{
    public double? SolveRate => Reached == 0 ? null : (double)Solved / Reached;
    public double? HintRate => Reached == 0 ? null : (double)Hinted / Reached;
}

/// <summary>One daily puzzle: same measures as a level. Score is the generator's difficulty score.</summary>
public sealed record DailyRow(
    DateOnly Day,
    int Size,
    string? Label,
    double? Score,
    int Reached,
    int Solved,
    double? FailsPerSolver,
    int? MedianSeconds,
    int Hinted)
{
    public double? SolveRate => Reached == 0 ? null : (double)Solved / Reached;
    public double? HintRate => Reached == 0 ? null : (double)Hinted / Reached;
}

public static class StatsQueries
{
    public static readonly TimeSpan StoppedAfter = TimeSpan.FromDays(7);

    /// <param name="daily">The daily puzzles to report on (newest first), e.g. the last 30 days.</param>
    public static async Task<StatsReport> BuildAsync(GameDb db, LevelPack pack, DateTime nowUtc, CancellationToken ct = default,
        IReadOnlyList<(DateOnly Day, Level Level)>? daily = null)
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
            var m = Measure(byLevel.GetValueOrDefault(level.Id) ?? []);
            var here = players.Where(p => p.Current == level.Id).ToList();
            return new LevelRow(
                level.Id, level.Size, level.Label, m.Reached, m.Solved, m.FailsPerSolver, m.MedianSeconds, m.Hinted,
                AtLevel: here.Count,
                StoppedHere: here.Count(p => nowUtc - p.LastSeen >= StoppedAfter));
        }).ToList();

        // ---- daily puzzles (level number = the date, 20261223)
        var dailyRows = new List<DailyRow>();
        if (daily is { Count: > 0 })
        {
            var ids = daily.Select(d => d.Level.Id).ToList();
            var dailyEvents = await db.PlayEvents
                .Where(e => e.Pack == "daily" && e.Level != null && ids.Contains(e.Level.Value) && e.Kind != PlayEventKind.Visit)
                .Select(e => new LevelEvent(e.PlayerId, e.Level!.Value, e.Kind, e.At, e.ElapsedMs))
                .ToListAsync(ct);
            var byDay = dailyEvents.GroupBy(e => e.Level).ToDictionary(g => g.Key, g => g.ToList());

            dailyRows = daily.Select(d =>
            {
                var m = Measure(byDay.GetValueOrDefault(d.Level.Id) ?? []);
                return new DailyRow(d.Day, d.Level.Size, d.Level.Label, d.Level.Score, m.Reached, m.Solved, m.FailsPerSolver, m.MedianSeconds, m.Hinted);
            }).ToList();
        }

        return new StatsReport(
            nowUtc, playersAllTime, playersToday, players7, visits7, days,
            pack.Name,
            PlayersFinished: players.Count(p => p.Current > pack.Count),
            rows,
            dailyRows);
    }

    /// <summary>Reached, cleared, fails before the first clear, typical time and hints, from one level's events.</summary>
    private static (int Reached, int Solved, double? FailsPerSolver, int? MedianSeconds, int Hinted) Measure(List<LevelEvent> list)
    {
        var firstSolve = list
            .Where(e => e.Kind == PlayEventKind.Solved)
            .GroupBy(e => e.Player)
            .ToDictionary(g => g.Key, g => g.MinBy(e => e.At)!);

        var failsBeforeSolve = firstSolve.Select(s => list.Count(e =>
            e.Player == s.Key && e.At < s.Value.At && e.Kind is PlayEventKind.Stuck or PlayEventKind.Restarted));

        return (
            list.Where(e => e.Kind == PlayEventKind.LevelOpened).Select(e => e.Player).Distinct().Count(),
            firstSolve.Count,
            firstSolve.Count == 0 ? null : failsBeforeSolve.Average(),
            Median(firstSolve.Values.Where(s => s.ElapsedMs is not null).Select(s => s.ElapsedMs!.Value / 1000)),
            list.Where(e => e.Kind == PlayEventKind.Hint).Select(e => e.Player).Distinct().Count());
    }

    private static int? Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0) return null;
        return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    private sealed record LevelEvent(Guid Player, int Level, PlayEventKind Kind, DateTime At, int? ElapsedMs);
}
