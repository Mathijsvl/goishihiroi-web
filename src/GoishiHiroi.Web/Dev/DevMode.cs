using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Stats;
using Microsoft.AspNetCore.DataProtection;

namespace GoishiHiroi.Web.Dev;

/// <summary>
/// Dev mode, for the site's owner: every level open, daily puzzles made ahead playable, and
/// nothing counted in the statistics. Turned on per browser from the password-protected /stats
/// page, which sets the "gh_dev" cookie. Like the progress cookie it's encrypted with Data
/// Protection, so nobody can make one without the server's keys.
/// </summary>
public sealed class DevMode(IDataProtectionProvider dataProtection, IHostEnvironment env)
{
    public const string CookieName = "gh_dev";
    private const string Marker = "dev-mode-v1";
    private static readonly object CacheKey = new();
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GoishiHiroi.DevMode.v1");

    public bool IsOn(HttpContext http)
    {
        if (http.Items.TryGetValue(CacheKey, out var cached)) return (bool)cached!;
        var on = false;
        if (http.Request.Cookies.TryGetValue(CookieName, out var value) && !string.IsNullOrEmpty(value))
        {
            try { on = _protector.Unprotect(value) == Marker; }
            catch { /* tampered with, or an old key: not on */ }
        }
        http.Items[CacheKey] = on;
        return on;
    }

    public void TurnOn(HttpContext http)
    {
        http.Response.Cookies.Append(CookieName, _protector.Protect(Marker), Options(http));
        http.Items[CacheKey] = true;
    }

    public void TurnOff(HttpContext http)
    {
        http.Response.Cookies.Delete(CookieName, Options(http));
        http.Items[CacheKey] = false;
    }

    private CookieOptions Options(HttpContext http) => new()
    {
        HttpOnly = true,
        Secure = !env.IsDevelopment() || http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        IsEssential = true,
        MaxAge = TimeSpan.FromDays(400),
        Path = "/",
    };
}

/// <summary>Records play events, except from a browser in dev mode: the owner's testing isn't counted.</summary>
public sealed class SkipDevPlayEvents(IPlayEvents inner, IHttpContextAccessor http, DevMode dev) : IPlayEvents
{
    public void Record(Guid playerId, PlayEventKind kind, string? pack = null, int? level = null, int? moves = null, int? elapsedMs = null)
    {
        if (http.HttpContext is { } context && dev.IsOn(context)) return;
        inner.Record(playerId, kind, pack, level, moves, elapsedMs);
    }
}
