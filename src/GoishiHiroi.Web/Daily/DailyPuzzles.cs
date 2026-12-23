using System.Collections.Concurrent;
using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Daily;

/// <summary>How hard a day's puzzle is: board size and the difficulty-score range it must fall in.</summary>
public sealed record DailyPlan(int Size, double MinScore, double MaxScore);

/// <summary>
/// The daily puzzles: one generated level per date, the same for every player.
/// Kept in memory (they're tiny); <see cref="DailyPuzzleMaker"/> makes them ahead of time
/// and stores them in the database, so a day's puzzle never changes once it exists.
///
/// The API uses pack id "daily" with the date as level number (20261223 = 23 Dec 2026).
/// </summary>
public sealed class DailyPuzzles(TimeProvider time)
{
    public const string PackId = "daily";

    /// <summary>A new puzzle appears at midnight, Dutch time.</summary>
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Amsterdam");

    private readonly ConcurrentDictionary<DateOnly, Level> _days = new();

    public static bool IsDaily(string packId) => string.Equals(packId, PackId, StringComparison.OrdinalIgnoreCase);

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(time.GetUtcNow(), Zone).DateTime);

    /// <summary>
    /// The week gets harder, like a newspaper puzzle: a quick Monday, a tough weekend.
    /// Never tutorial-easy: the easiest day still needs a score of 1.0. The ranges stay clear of
    /// the label boundaries (1.5, 2.5, 3.5, 4.5) so each day gets the label it's meant to have.
    /// </summary>
    public static DailyPlan PlanFor(DateOnly day) => day.DayOfWeek switch
    {
        DayOfWeek.Monday => new(6, 1.00, 1.45),    // Easy
        DayOfWeek.Tuesday => new(6, 1.60, 2.40),   // Medium
        DayOfWeek.Wednesday => new(7, 1.60, 2.40), // Medium
        DayOfWeek.Thursday => new(7, 2.60, 3.40),  // Hard
        DayOfWeek.Friday => new(8, 2.60, 3.40),    // Hard
        _ => new(8, 3.55, 3.95),                   // Expert at the weekend
    };

    /// <summary>The day's puzzle, or null if it hasn't been made (yet).</summary>
    public Level? Get(DateOnly day) => _days.GetValueOrDefault(day);

    public bool Has(DateOnly day) => _days.ContainsKey(day);

    public void Add(DateOnly day, Level level) => _days[day] = level with { Id = ToId(day), Tip = null };

    /// <summary>Every puzzle up to and including <paramref name="last"/>, newest first.</summary>
    public IReadOnlyList<(DateOnly Day, Level Level)> UpTo(DateOnly last) => _days
        .Where(kv => kv.Key <= last)
        .OrderByDescending(kv => kv.Key)
        .Select(kv => (kv.Key, kv.Value))
        .ToList();

    public IEnumerable<string> ShapeKeys => _days.Values.Select(l => l.ShapeKey());

    /// <summary>23 Dec 2026 ↔ 20261223: the "level number" of a day.</summary>
    public static int ToId(DateOnly day) => day.Year * 10_000 + day.Month * 100 + day.Day;

    public static bool TryParseId(int id, out DateOnly day)
    {
        day = default;
        var (y, m, d) = (id / 10_000, id / 100 % 100, id % 100);
        if (y is < 2000 or > 2999 || m is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(y, m)) return false;
        day = new DateOnly(y, m, d);
        return true;
    }

    /// <summary>Makes the puzzle for a day. The date is the seed, so a day always gets the same attempt.</summary>
    public static Level? Generate(DateOnly day, Func<Level, bool> isNew)
    {
        var plan = PlanFor(day);
        var random = new Random(ToId(day));
        // If a whole search fails (rare), the next round continues with the same Random: still repeatable.
        for (int round = 0; round < 5; round++)
            if (LevelGenerator.Find(plan.Size, plan.MinScore, plan.MaxScore, random, isNew) is { } level)
                return level with { Id = ToId(day) };

        // Still nothing: a slightly easier puzzle beats no puzzle. (Retrying the same day later
        // would only repeat the same search, because the date is the seed.)
        return LevelGenerator.Find(plan.Size, Math.Max(1.0, plan.MinScore - 1.0), plan.MaxScore, random, isNew, maxTries: 200_000)
            is { } easier ? easier with { Id = ToId(day) } : null;
    }
}

/// <summary>Development only: a clock stuck at noon (UTC) of a chosen day. See "Daily:PretendToday".</summary>
public sealed class PretendClock(DateOnly day) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
}
