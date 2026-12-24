using System.Collections.Concurrent;
using GoishiHiroi.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace GoishiHiroi.Web.Daily;

/// <summary>
/// How a daily solve compares: "faster than 62% of the players who solved it". Only a number
/// comes out; nobody's time or id is ever shown.
/// </summary>
/// <param name="FasterThan">Percent of the other solvers with a slower time; null while too few have solved it to say.</param>
/// <param name="Players">How many players solved this day's puzzle, this one included.</param>
public sealed record Standing(int? FasterThan, int Players);

/// <summary>
/// Each day's best solve time per player, kept in memory. The first time a day is asked for,
/// its solves so far are read from the statistics database (once); every solve after that is
/// added here as it happens, so the numbers are live even though the statistics are saved in
/// batches. Without a database it simply counts from the last restart.
/// </summary>
public sealed class DailyStandings(IServiceScopeFactory scopes, ILogger<DailyStandings> log)
{
    /// <summary>Below this many other solvers there's no percentage, just "one of the first".</summary>
    public const int MinOthers = 4;

    private readonly ConcurrentDictionary<DateOnly, Day> _days = new();

    private sealed class Day(Func<ConcurrentDictionary<Guid, int>, Task> load)
    {
        public ConcurrentDictionary<Guid, int> Best { get; } = new();
        private Task? _loading;
        public Task Loaded => LazyInitializer.EnsureInitialized(ref _loading, () => load(Best));
    }

    /// <summary>
    /// Compares a solve with the other players' best times for that day, then (when
    /// <paramref name="count"/>) adds it. Dev mode solves are compared but not counted.
    /// </summary>
    public async Task<Standing> SolveAsync(DateOnly day, Guid player, int elapsedMs, bool count)
    {
        var d = _days.GetOrAdd(day, key => new Day(best => LoadAsync(key, best)));
        await d.Loaded;

        var others = d.Best.Where(kv => kv.Key != player).Select(kv => kv.Value).ToList();
        if (count) d.Best.AddOrUpdate(player, elapsedMs, (_, old) => Math.Min(old, elapsedMs));

        var players = others.Count + 1;
        if (others.Count < MinOthers) return new Standing(null, players);
        var slower = others.Count(t => t > elapsedMs);
        return new Standing((int)Math.Floor(100.0 * slower / others.Count), players);
    }

    private async Task LoadAsync(DateOnly day, ConcurrentDictionary<Guid, int> best)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (scope.ServiceProvider.GetService<GameDb>() is not { } db) return;

            var id = DailyPuzzles.ToId(day);
            var saved = await db.PlayEvents
                .Where(e => e.Kind == PlayEventKind.Solved && e.Pack == DailyPuzzles.PackId && e.Level == id && e.ElapsedMs != null)
                .GroupBy(e => e.PlayerId)
                .Select(g => new { Player = g.Key, Ms = g.Min(e => e.ElapsedMs!.Value) })
                .ToListAsync();
            foreach (var s in saved) best.AddOrUpdate(s.Player, s.Ms, (_, old) => Math.Min(old, s.Ms));
        }
        catch (Exception ex)
        {
            // No percentages from earlier solves then; new solves still count.
            log.LogWarning(ex, "Couldn't read the daily solve times for {Day}.", day);
        }
    }
}
