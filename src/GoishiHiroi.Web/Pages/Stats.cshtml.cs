using GoishiHiroi.Web.Daily;
using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Stats;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GoishiHiroi.Web.Pages;

/// <summary>The private statistics page (/stats). Access is checked by <see cref="StatsPassword"/>.</summary>
public sealed class StatsModel(IServiceProvider services, LevelCatalog catalog, DailyPuzzles daily, ILogger<StatsModel> log) : PageModel
{
    public StatsReport? Report { get; private set; }

    /// <summary>Why there's no report, shown instead of the numbers.</summary>
    public string? Problem { get; private set; }

    public async Task OnGetAsync(CancellationToken ct)
    {
        if (services.GetService<GameDb>() is not { } db)
        {
            Problem = "Statistics are off: no database is configured (connection string \"Game\").";
            return;
        }

        try
        {
            // Creates or updates the tables if no events have been saved yet (normally the first save does it).
            await db.Database.MigrateAsync(ct);
            var lastDays = daily.UpTo(daily.Today).Take(30).ToList();
            Report = await StatsQueries.BuildAsync(db, catalog.Packs[0], DateTime.UtcNow, ct, lastDays);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(ex, "Couldn't build the statistics.");
            // This page is behind the password, so it's fine to show the database's own error: it says what to fix.
            Problem = $"Couldn't read the statistics from the database: {ex.GetBaseException().Message}";
        }
    }
}
