using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Stats;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GoishiHiroi.Web.Pages;

/// <summary>The private statistics page (/stats). Access is checked by <see cref="StatsPassword"/>.</summary>
public sealed class StatsModel(IServiceProvider services, LevelCatalog catalog, ILogger<StatsModel> log) : PageModel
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
            Report = await StatsQueries.BuildAsync(db, catalog.Packs[0], DateTime.UtcNow, ct);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Couldn't build the statistics.");
            Problem = "The database couldn't be reached. The free Azure SQL tier pauses when idle and takes up to a minute to wake up: refresh in a moment.";
        }
    }
}
