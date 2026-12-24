using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace GoishiHiroi.Web.Progress;

/// <summary>Which levels a player has cleared, per pack, and which daily puzzles.</summary>
public sealed class PlayerProgress
{
    private readonly Dictionary<string, SortedSet<int>> _completed;

    private readonly SortedSet<DateOnly> _dailySolved;

    /// <param name="playerId">The player's anonymous id; a new one is made when null.</param>
    /// <param name="dailySolved">Days whose daily puzzle the player solved.</param>
    public PlayerProgress(Dictionary<string, SortedSet<int>>? completed = null, Guid? playerId = null, IEnumerable<DateOnly>? dailySolved = null)
    {
        _completed = new(completed ?? new(), StringComparer.OrdinalIgnoreCase);
        PlayerId = playerId ?? Guid.NewGuid();
        _dailySolved = new(dailySolved ?? []);
    }

    public static PlayerProgress Empty => new();

    /// <summary>
    /// A random id, only used to count players anonymously in the play statistics.
    /// It says nothing about who the player is. Later, a player account can take it over.
    /// </summary>
    public Guid PlayerId { get; }

    public IReadOnlyDictionary<string, SortedSet<int>> ByPack => _completed;

    public IReadOnlyCollection<int> Completed(string packId) =>
        _completed.TryGetValue(packId, out var set) ? set : [];

    /// <summary>Level 1 of every pack is always open; finishing level n opens level n + 1.</summary>
    public int HighestUnlocked(string packId) =>
        _completed.TryGetValue(packId, out var set) && set.Count > 0 ? set.Max + 1 : 1;

    public bool CanPlay(string packId, int levelId) => levelId >= 1 && levelId <= HighestUnlocked(packId);

    public void MarkCompleted(string packId, int levelId)
    {
        if (!_completed.TryGetValue(packId, out var set)) _completed[packId] = set = new SortedSet<int>();
        set.Add(levelId);
    }

    public bool IsEmpty => _completed.Values.All(s => s.Count == 0) && _dailySolved.Count == 0;

    public IReadOnlyCollection<DateOnly> DailySolved => _dailySolved;

    public bool IsDailySolved(DateOnly day) => _dailySolved.Contains(day);

    public void MarkDailySolved(DateOnly day) => _dailySolved.Add(day);

    /// <summary>
    /// Both together, for moving progress to another device: every level and daily puzzle
    /// solved on either. The player id is <paramref name="from"/>'s, so the statistics count
    /// the two devices as one player.
    /// </summary>
    public static PlayerProgress Merge(PlayerProgress from, PlayerProgress into)
    {
        var packs = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in new[] { from, into })
            foreach (var (pack, levels) in source.ByPack)
            {
                if (!packs.TryGetValue(pack, out var set)) packs[pack] = set = new SortedSet<int>();
                set.UnionWith(levels);
            }
        return new PlayerProgress(packs, from.PlayerId, from.DailySolved.Concat(into.DailySolved));
    }

    /// <summary>
    /// Days in a row with the daily puzzle solved, counting back from today. Today not solved
    /// yet doesn't break it: then it counts from yesterday.
    /// </summary>
    public int DailyStreak(DateOnly today)
    {
        var day = _dailySolved.Contains(today) ? today : today.AddDays(-1);
        var streak = 0;
        while (_dailySolved.Contains(day)) { streak++; day = day.AddDays(-1); }
        return streak;
    }
}

/// <summary>
/// Stores a set of days as a bit list from 1 Jan 2026 (bit n = that day + n), in base64:
/// a year of daily puzzles takes about 60 characters of the cookie.
/// </summary>
public static class DaySet
{
    public static readonly DateOnly Epoch = new(2026, 1, 1);

    public static string Encode(IEnumerable<DateOnly> days)
    {
        var offsets = days.Select(d => d.DayNumber - Epoch.DayNumber).Where(n => n >= 0).ToList();
        if (offsets.Count == 0) return "";
        var bits = new byte[offsets.Max() / 8 + 1];
        foreach (var n in offsets) bits[n / 8] |= (byte)(1 << (n % 8));
        return Convert.ToBase64String(bits);
    }

    public static IEnumerable<DateOnly> Decode(string? encoded)
    {
        if (string.IsNullOrEmpty(encoded)) yield break;
        var bits = Convert.FromBase64String(encoded);
        for (int i = 0; i < bits.Length * 8; i++)
            if ((bits[i / 8] & (1 << (i % 8))) != 0) yield return Epoch.AddDays(i);
    }
}

/// <summary>
/// Where progress is kept. Swap the implementation (database, accounts…) without touching the game code.
/// </summary>
public interface IProgressStore
{
    PlayerProgress Load(HttpContext http);
    void Save(HttpContext http, PlayerProgress progress);
}

/// <summary>
/// Stores progress in an encrypted, tamper-proof, HttpOnly cookie.
/// No database and no sign-up needed: the player simply continues where they left off on the same browser.
/// The cookie is encrypted with ASP.NET Data Protection, so it can't be read or edited to unlock levels.
/// </summary>
public sealed class CookieProgressStore(IDataProtectionProvider dataProtection, IHostEnvironment env) : IProgressStore
{
    private const string CookieName = "gh_progress";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GoishiHiroi.Progress.v1");

    public PlayerProgress Load(HttpContext http)
    {
        if (!http.Request.Cookies.TryGetValue(CookieName, out var value) || string.IsNullOrEmpty(value))
            return PlayerProgress.Empty;

        try
        {
            var data = JsonSerializer.Deserialize<CookieData>(_protector.Unprotect(value));
            if (data is null) return PlayerProgress.Empty;

            // The first cookie version (a plain list for the old 8×8-only numbering) is
            // deliberately ignored: those level numbers no longer match the campaign.
            var packs = (data.P ?? new()).ToDictionary(kv => kv.Key, kv => new SortedSet<int>(kv.Value));
            return new PlayerProgress(packs, data.Id, DaySet.Decode(data.D));
        }
        catch
        {
            // Tampered with, or encrypted with an old key: start fresh rather than fail.
            return PlayerProgress.Empty;
        }
    }

    public void Save(HttpContext http, PlayerProgress progress)
    {
        var dailySolved = DaySet.Encode(progress.DailySolved);
        var data = new CookieData(
            progress.ByPack.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()),
            progress.PlayerId,
            dailySolved.Length > 0 ? dailySolved : null);
        http.Response.Cookies.Append(CookieName, _protector.Protect(JsonSerializer.Serialize(data)), new CookieOptions
        {
            HttpOnly = true,
            Secure = !env.IsDevelopment() || http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(400), // browsers cap cookie lifetime at ~400 days; it's renewed on every visit
            Path = "/",
        });
    }

    /// <param name="P">Completed levels per pack id.</param>
    /// <param name="Id">Anonymous player id (cookies from before the statistics have none).</param>
    /// <param name="D">Solved daily puzzles, see <see cref="DaySet"/>.</param>
    private sealed record CookieData(Dictionary<string, int[]>? P, Guid? Id = null, string? D = null);
}
