using System.Text.Json;
using System.Threading.Channels;
using GoishiHiroi.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace GoishiHiroi.Web.Stats;

/// <summary>Records play events. Never blocks or fails the game: events are queued and saved in the background.</summary>
public interface IPlayEvents
{
    void Record(Guid playerId, PlayEventKind kind, string? pack = null, int? level = null, int? moves = null, int? elapsedMs = null);
}

/// <summary>Used when no database is configured: statistics are simply off.</summary>
public sealed class NoPlayEvents : IPlayEvents
{
    public void Record(Guid playerId, PlayEventKind kind, string? pack, int? level, int? moves, int? elapsedMs) { }
}

/// <summary>
/// Queues events in memory and lets <see cref="PlayEventWriter"/> save them in batches.
/// Holds up to 200,000 events (tens of MB at most); beyond that the oldest are dropped
/// rather than using ever more memory.
/// </summary>
public sealed class QueuedPlayEvents : IPlayEvents
{
    private readonly Channel<PlayEvent> _queue = Channel.CreateBounded<PlayEvent>(
        new BoundedChannelOptions(200_000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, bool> _forgotten = new();

    /// <summary>
    /// Drops this player's events that are still waiting to be saved (used when the owner turns
    /// on dev mode: their earlier plays leave the statistics).
    /// </summary>
    public void Forget(Guid playerId) => _forgotten[playerId] = true;

    /// <summary>The next event to save, skipping forgotten players.</summary>
    public bool TryTake(out PlayEvent e)
    {
        while (_queue.Reader.TryRead(out e!))
            if (!_forgotten.ContainsKey(e.PlayerId)) return true;
        return false;
    }

    /// <summary>Puts an event back after a failed save.</summary>
    public void Requeue(PlayEvent e) => _queue.Writer.TryWrite(e);

    public void Record(Guid playerId, PlayEventKind kind, string? pack, int? level, int? moves, int? elapsedMs) =>
        _queue.Writer.TryWrite(new PlayEvent
        {
            At = DateTime.UtcNow,
            PlayerId = playerId,
            Kind = kind,
            Pack = pack,
            Level = level,
            Moves = moves,
            ElapsedMs = elapsedMs,
        });
}

/// <summary>
/// Background service: saves the queued events to the database in one go every few hours
/// (setting "Stats:SaveEveryMinutes", default 360). When the site shuts down (deploy, restart),
/// what's still queued is written to a file on the app's own disk and read back at the next start,
/// so nothing is lost and the database doesn't have to wake up for it.
///
/// Why not right away: the free Azure SQL tier only costs nothing while it's asleep. Every write
/// wakes it for at least ~15 minutes of its monthly allowance, so a few big writes a day keep it
/// free where a write per visit would keep it awake all day. The price: the stats page runs up
/// to a few hours behind.
/// </summary>
public sealed class PlayEventWriter(
    QueuedPlayEvents queue, IServiceScopeFactory scopes, IConfiguration config, IHostEnvironment env, ILogger<PlayEventWriter> log)
    : BackgroundService
{
    private readonly TimeSpan _interval = TimeSpan.FromMinutes(config.GetValue("Stats:SaveEveryMinutes", 360.0));
    private bool _migrated;

    /// <summary>On Azure App Service: the persistent /home share. Locally: App_Data in the project.</summary>
    private string PendingFile => Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID") is not null
        && Environment.GetEnvironmentVariable("HOME") is { } home
            ? Path.Combine(home, "data", "goishihiroi", "pending-play-events.jsonl")
            : Path.Combine(env.ContentRootPath, "App_Data", "pending-play-events.jsonl");

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        LoadPendingFile();
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await Task.Delay(_interval, stop);
                await SaveQueuedAsync(stop);
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        WritePendingFile(); // don't lose what's in memory on a deploy or restart
    }

    private void WritePendingFile()
    {
        var pending = new List<PlayEvent>();
        while (queue.TryTake(out var e)) pending.Add(e);
        if (pending.Count == 0) return;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingFile)!);
            File.AppendAllLines(PendingFile, pending.Select(e => JsonSerializer.Serialize(e)));
            log.LogInformation("Kept {Count} unsaved play events in {File}.", pending.Count, PendingFile);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Couldn't keep {Count} unsaved play events.", pending.Count);
        }
    }

    private void LoadPendingFile()
    {
        if (!File.Exists(PendingFile)) return;
        try
        {
            var count = 0;
            foreach (var line in File.ReadLines(PendingFile))
                if (JsonSerializer.Deserialize<PlayEvent>(line) is { } e) { queue.Requeue(e); count++; }
            File.Delete(PendingFile);
            log.LogInformation("Picked up {Count} play events from the last run.", count);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Couldn't read {File}; leaving it for a look.", PendingFile);
        }
    }

    private async Task SaveQueuedAsync(CancellationToken ct)
    {
        var batch = new List<PlayEvent>();
        while (queue.TryTake(out var e)) batch.Add(e);
        if (batch.Count == 0) return; // nothing happened: let the database sleep

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDb>();

            // First write since the site started: bring the tables up to date (new migrations).
            if (!_migrated)
            {
                await db.Database.MigrateAsync(ct);
                _migrated = true;
            }

            db.PlayEvents.AddRange(batch);
            await db.SaveChangesAsync(ct);
            log.LogInformation("Saved {Count} play events.", batch.Count);
        }
        catch (Exception ex)
        {
            // Put them back for the next round (the queue drops the oldest if it overflows).
            foreach (var e in batch) queue.Requeue(e);
            log.LogWarning(ex, "Couldn't save {Count} play events; trying again next round.", batch.Count);
        }
    }
}
