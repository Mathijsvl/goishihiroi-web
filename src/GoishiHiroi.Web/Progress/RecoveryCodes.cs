using GoishiHiroi.Web.Data;
using Microsoft.EntityFrameworkCore;

namespace GoishiHiroi.Web.Progress;

/// <summary>
/// Codes that give a player their levels back, made by the site's owner on the statistics page
/// ("my dad was on level 40 and cleared his browser data"). Unlike a transfer code these are
/// saved in the database, so they survive a restart, and they last a week. The player enters
/// one where a transfer code goes (or opens the link); it works once.
/// The daily puzzles can't be given back: who solved which isn't known.
/// </summary>
public sealed class RecoveryCodes(IServiceScopeFactory scopes, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>A new code that clears levels 1 to <paramref name="clearedUpTo"/> of a pack; null without a database.</summary>
    public async Task<RecoveryCode?> CreateAsync(string pack, int clearedUpTo, CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<GameDb>() is not { } db) return null;

        var now = time.GetUtcNow().UtcDateTime;
        await db.RecoveryCodes.Where(r => r.ExpiresAt < now.AddDays(-30)).ExecuteDeleteAsync(ct); // tidy up old ones

        while (true)
        {
            var code = ProgressTransfer.NewCode();
            if (await db.RecoveryCodes.AnyAsync(r => r.Code == code, ct)) continue;
            var entry = new RecoveryCode { Code = code, Pack = pack, ClearedUpTo = clearedUpTo, CreatedAt = now, ExpiresAt = now + Lifetime };
            db.RecoveryCodes.Add(entry);
            await db.SaveChangesAsync(ct);
            return entry;
        }
    }

    /// <summary>The progress behind a code, once: null when it's unknown, used or expired.</summary>
    public async Task<PlayerProgress?> RedeemAsync(string? typed, CancellationToken ct = default)
    {
        if (ProgressTransfer.Normalize(typed) is not { } code) return null;
        await using var scope = scopes.CreateAsyncScope();
        if (scope.ServiceProvider.GetService<GameDb>() is not { } db) return null;

        var now = time.GetUtcNow().UtcDateTime;
        // Marks it used in one step, so two tries at the same moment can't both get it.
        var claimed = await db.RecoveryCodes
            .Where(r => r.Code == code && r.UsedAt == null && r.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.UsedAt, now), ct);
        if (claimed == 0) return null;

        var entry = await db.RecoveryCodes.AsNoTracking().SingleAsync(r => r.Code == code, ct);
        var progress = new PlayerProgress();
        for (var level = 1; level <= entry.ClearedUpTo; level++) progress.MarkCompleted(entry.Pack, level);
        return progress;
    }
}
