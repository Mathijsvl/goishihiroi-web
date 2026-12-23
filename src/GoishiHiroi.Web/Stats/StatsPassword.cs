using System.Security.Cryptography;
using System.Text;

namespace GoishiHiroi.Web.Stats;

/// <summary>
/// Protects /stats with a password (HTTP Basic authentication; the site only runs on HTTPS).
/// The password comes from configuration: App Service setting "Stats__Password".
/// Without a password the page doesn't exist (404). Any user name is accepted.
/// </summary>
public sealed class StatsPassword(RequestDelegate next, IConfiguration config)
{
    public async Task InvokeAsync(HttpContext http)
    {
        var password = config["Stats:Password"];
        if (string.IsNullOrEmpty(password))
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        if (!IsAuthorised(http.Request.Headers.Authorization.ToString(), password))
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            http.Response.Headers.WWWAuthenticate = "Basic realm=\"Goishi Hiroi stats\", charset=\"UTF-8\"";
            return;
        }

        http.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        http.Response.Headers.CacheControl = "no-store";
        await next(http);
    }

    private static bool IsAuthorised(string header, string password)
    {
        if (!header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return false;

        string decoded;
        try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim())); }
        catch (FormatException) { return false; }

        var given = decoded[(decoded.IndexOf(':') + 1)..]; // "user:password" — the user name is ignored

        // Compare hashes in constant time, so the response time reveals nothing about the password.
        return CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(given)),
            SHA256.HashData(Encoding.UTF8.GetBytes(password)));
    }
}
