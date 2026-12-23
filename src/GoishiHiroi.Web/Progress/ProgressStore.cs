using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace GoishiHiroi.Web.Progress;

/// <summary>Which levels a player has cleared, per pack.</summary>
public sealed class PlayerProgress
{
    private readonly Dictionary<string, SortedSet<int>> _completed;

    /// <param name="playerId">The player's anonymous id; a new one is made when null.</param>
    public PlayerProgress(Dictionary<string, SortedSet<int>>? completed = null, Guid? playerId = null)
    {
        _completed = new(completed ?? new(), StringComparer.OrdinalIgnoreCase);
        PlayerId = playerId ?? Guid.NewGuid();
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

    public bool IsEmpty => _completed.Values.All(s => s.Count == 0);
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
            return new PlayerProgress(packs, data.Id);
        }
        catch
        {
            // Tampered with, or encrypted with an old key: start fresh rather than fail.
            return PlayerProgress.Empty;
        }
    }

    public void Save(HttpContext http, PlayerProgress progress)
    {
        var data = new CookieData(progress.ByPack.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray()), progress.PlayerId);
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
    private sealed record CookieData(Dictionary<string, int[]>? P, Guid? Id = null);
}
