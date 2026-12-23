using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace GoishiHiroi.Web.Progress;

public sealed record PlayerProgress(SortedSet<int> Completed)
{
    public static PlayerProgress Empty => new(new SortedSet<int>());

    /// <summary>Level 1 is always open; finishing level n opens level n + 1.</summary>
    public int HighestUnlocked => Completed.Count == 0 ? 1 : Completed.Max + 1;

    public bool CanPlay(int levelId) => levelId >= 1 && levelId <= HighestUnlocked;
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
            var json = _protector.Unprotect(value);
            var data = JsonSerializer.Deserialize<CookieData>(json);
            return data is null ? PlayerProgress.Empty : new PlayerProgress(new SortedSet<int>(data.C));
        }
        catch
        {
            // Tampered with, or encrypted with an old key: start fresh rather than fail.
            return PlayerProgress.Empty;
        }
    }

    public void Save(HttpContext http, PlayerProgress progress)
    {
        var json = JsonSerializer.Serialize(new CookieData(progress.Completed.ToArray()));
        http.Response.Cookies.Append(CookieName, _protector.Protect(json), new CookieOptions
        {
            HttpOnly = true,
            Secure = !env.IsDevelopment() || http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(400), // browsers cap cookie lifetime at ~400 days; it's renewed on every save
            Path = "/",
        });
    }

    private sealed record CookieData(int[] C);
}
