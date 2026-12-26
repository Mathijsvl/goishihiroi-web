using GoishiHiroi.Web.Daily;
using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Dev;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;
using GoishiHiroi.Web.Stats;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace GoishiHiroi.Web.Pages;

/// <summary>The private statistics page (/stats). Access is checked by <see cref="StatsPassword"/>.</summary>
public sealed class StatsModel(
    IServiceProvider services, LevelCatalog catalog, DailyPuzzles daily, DevMode devMode, IProgressStore progress, RecoveryCodes recovery,
    ILogger<StatsModel> log)
    : PageModel
{
    public StatsReport? Report { get; private set; }

    /// <summary>Why there's no report, shown instead of the numbers.</summary>
    public string? Problem { get; private set; }

    /// <summary>Dev mode is on in the browser looking at this page.</summary>
    public bool DevOn { get; private set; }

    /// <summary>What the last dev mode button did.</summary>
    public string? DevMessage { get; private set; }

    /// <summary>The recovery code just made, to show once.</summary>
    public RecoveryCode? Recovery { get; private set; }

    /// <summary>Why no recovery code could be made.</summary>
    public string? RecoveryProblem { get; private set; }

    /// <summary>Levels in the campaign, for the recovery form.</summary>
    public int LevelCount => catalog.Packs[0].Count;

    public async Task OnGetAsync(string? dev, int? removed, CancellationToken ct)
    {
        DevOn = devMode.IsOn(HttpContext);
        DevMessage = dev switch
        {
            "on" => removed switch
            {
                null => "Dev mode is on in this browser. Earlier plays from this browser couldn't be removed from the statistics.",
                0 => "Dev mode is on in this browser.",
                1 => "Dev mode is on in this browser, and 1 earlier play from it was removed from the statistics.",
                _ => $"Dev mode is on in this browser, and {removed} earlier plays from it were removed from the statistics.",
            },
            "off" => "Dev mode is off in this browser: it plays and counts like any other again.",
            _ => null,
        };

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

    /// <summary>
    /// Turns dev mode on in this browser, and takes this browser's earlier plays out of the
    /// statistics (saved ones and ones still waiting to be saved).
    /// </summary>
    public async Task<IActionResult> OnPostDevOnAsync(CancellationToken ct)
    {
        devMode.TurnOn(HttpContext);
        var playerId = progress.Load(HttpContext).PlayerId;
        services.GetService<QueuedPlayEvents>()?.Forget(playerId);

        int? removed = 0;
        if (services.GetService<GameDb>() is { } db)
        {
            try
            {
                await db.Database.MigrateAsync(ct);
                removed = await db.PlayEvents.Where(e => e.PlayerId == playerId).ExecuteDeleteAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Couldn't remove the earlier plays of a dev browser.");
                removed = null;
            }
        }
        return RedirectToPage(new { dev = "on", removed });
    }

    /// <summary>
    /// A code that gives a player their levels back: they continue on <paramref name="level"/>,
    /// so every level before it counts as cleared. Shown on this page, not in the address.
    /// </summary>
    public async Task OnPostRecoveryAsync(int level, CancellationToken ct)
    {
        var pack = catalog.Packs[0];
        if (level < 2 || level > pack.Count + 1)
            RecoveryProblem = $"Pick a level from 2 to {pack.Count + 1} ({pack.Count + 1} means every level cleared).";
        else
        {
            try
            {
                Recovery = await recovery.CreateAsync(pack.Id, level - 1, ct);
                if (Recovery is null) RecoveryProblem = "Recovery codes need the database, and none is configured.";
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "Couldn't make a recovery code.");
                RecoveryProblem = $"Couldn't save the code in the database: {ex.GetBaseException().Message}";
            }
        }
        await OnGetAsync(null, null, ct);
    }

    public IActionResult OnPostDevOff()
    {
        devMode.TurnOff(HttpContext);
        return RedirectToPage(new { dev = "off" });
    }
}
