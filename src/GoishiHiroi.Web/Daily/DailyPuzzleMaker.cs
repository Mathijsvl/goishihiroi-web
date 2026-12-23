using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Game;
using Microsoft.EntityFrameworkCore;

namespace GoishiHiroi.Web.Daily;

/// <summary>
/// Background service that keeps the daily puzzles ready: today's and those of the coming
/// days (setting "Daily:DaysAhead", default 14). It checks every hour and only works when a day
/// is missing, so normally it makes one new puzzle a day, days in advance.
/// Optional "Daily:FirstDay" (e.g. 2026-12-14) also fills the archive back to that date, so it
/// isn't empty on launch day; those days are made last.
///
/// With a database the puzzles are stored there and loaded at start, so a day's puzzle never
/// changes, and the archive of past days survives restarts. Without one (local development
/// without LocalDB) they're only kept in memory.
/// </summary>
public sealed class DailyPuzzleMaker(
    DailyPuzzles daily, LevelCatalog catalog, IServiceScopeFactory scopes, IConfiguration config, ILogger<DailyPuzzleMaker> log)
    : BackgroundService
{
    private readonly int _daysAhead = config.GetValue("Daily:DaysAhead", 14);
    private readonly DateOnly? _firstDay = DateOnly.TryParse(config["Daily:FirstDay"], out var first) ? first : null;
    private readonly bool _hasDatabase = !string.IsNullOrEmpty(config.GetConnectionString("Game"));
    private bool _loaded;

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var wait = TimeSpan.FromHours(1);
            try
            {
                if (_hasDatabase && !_loaded) await LoadStoredAsync(stop);
                await MakeMissingAsync(stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Couldn't prepare the daily puzzles; trying again in a minute.");
                wait = TimeSpan.FromMinutes(1);
            }

            try { await Task.Delay(wait, stop); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task LoadStoredAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDb>();
        await db.Database.MigrateAsync(ct);

        var stored = await db.DailyPuzzles.AsNoTracking().ToListAsync(ct);
        foreach (var p in stored) daily.Add(p.Day, Level.FromRows(0, p.Rows.Split('/'), score: p.Score));
        _loaded = true;
        log.LogInformation("Loaded {Count} daily puzzles.", stored.Count);
    }

    private async Task MakeMissingAsync(CancellationToken ct)
    {
        var today = daily.Today;
        var wanted = Enumerable.Range(0, _daysAhead + 1).Select(i => today.AddDays(i)); // today first
        if (_firstDay < today)
            wanted = wanted.Concat(Enumerable.Range(1, today.DayNumber - _firstDay.Value.DayNumber).Select(i => today.AddDays(-i)));

        foreach (var day in wanted)
        {
            if (daily.Has(day)) continue;

            // Never a copy of a campaign level or an earlier day, also not rotated or mirrored.
            var taken = catalog.Packs.SelectMany(p => p.Levels).Select(l => l.ShapeKey()).Concat(daily.ShapeKeys).ToHashSet();
            var started = DateTime.UtcNow;
            var level = await Task.Run(() => DailyPuzzles.Generate(day, l => !taken.Contains(l.ShapeKey())), ct);
            if (level is null)
            {
                log.LogWarning("No daily puzzle found for {Day}; trying again later.", day);
                continue;
            }

            if (_hasDatabase)
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<GameDb>();
                db.DailyPuzzles.Add(new DailyPuzzle
                {
                    Day = day,
                    Rows = string.Join('/', level.ToRows()),
                    Score = level.Score ?? 0,
                    CreatedAt = DateTime.UtcNow,
                });
                await db.SaveChangesAsync(ct);
            }
            daily.Add(day, level);
            log.LogInformation("Made the daily puzzle for {Day}: {Size}×{Size}, {Label} ({Score}), in {Seconds:0}s.",
                day, level.Size, level.Size, level.Label, level.Score, (DateTime.UtcNow - started).TotalSeconds);
        }
    }
}
