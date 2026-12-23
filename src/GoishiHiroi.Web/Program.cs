using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;

var builder = WebApplication.CreateBuilder(args);
var isDev = builder.Environment.IsDevelopment();

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);

builder.Services.AddSingleton(_ =>
    LevelCatalog.LoadFromFile(Path.Combine(builder.Environment.ContentRootPath, "Levels", "levels.json")));
// Data Protection encrypts the progress cookie. On Azure App Service, keep the keys in the
// persistent /home share so cookies stay valid across restarts and deployments.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("GoishiHiroi");
var azureHome = Environment.GetEnvironmentVariable("HOME");
if (Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID") is not null && azureHome is not null)
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(azureHome, "ASP.NET", "DataProtection-Keys")));

builder.Services.AddSingleton<IProgressStore, CookieProgressStore>();

// Azure App Service sits behind a front end that terminates HTTPS. Read the real client IP
// (for the rate limiter) and scheme from its headers. ForwardLimit = 1 only trusts the entry
// Azure itself adds, so a client can't spoof its IP with a fake X-Forwarded-For header.
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
});

// Minify JS/CSS on the fly in production; keep it readable while developing.
builder.Services.AddWebOptimizer(minifyJavaScript: !isDev, minifyCss: !isDev);

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("api", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var hostRedirects = (builder.Configuration.GetSection("HostRedirects").Get<HostRedirect[]>() ?? [])
    .ToDictionary(r => r.From, r => r.To, StringComparer.OrdinalIgnoreCase);

var app = builder.Build();

app.UseForwardedHeaders();

// One main address: e.g. goishihiroi.com/anything → https://www.goishihiroi.com/anything
app.Use(async (http, next) =>
{
    if (hostRedirects.TryGetValue(http.Request.Host.Host, out var target))
    {
        http.Response.Redirect($"https://{target}{http.Request.PathBase}{http.Request.Path}{http.Request.QueryString}", permanent: true);
        return;
    }
    await next();
});

if (!isDev)
{
    app.UseExceptionHandler(e => e.Run(http => Results.Problem().ExecuteAsync(http)));
    app.UseHsts();
}
app.UseHttpsRedirection();

app.Use(async (http, next) =>
{
    var h = http.Response.Headers;
    h.ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; " +
        "connect-src 'self'; object-src 'none'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'";
    h.XContentTypeOptions = "nosniff";
    h.XFrameOptions = "DENY";
    h["Referrer-Policy"] = "no-referrer";
    h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=()";
    h["Cross-Origin-Opener-Policy"] = "same-origin";
    await next();
});

app.UseWebOptimizer();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache", // revalidate with ETag
});
app.UseRateLimiter();

var api = app.MapGroup("/api").RequireRateLimiting("api");

api.MapGet("/progress", (HttpContext http, IProgressStore store, LevelCatalog levels) =>
{
    var progress = store.Load(http);
    if (progress.Completed.Count > 0) store.Save(http, progress); // keeps the cookie from expiring
    return Results.Ok(ToDto(progress, levels));
});

api.MapGet("/levels/{id:int}", (int id, HttpContext http, IProgressStore store, LevelCatalog levels) =>
{
    if (levels.Get(id) is not { } level) return Results.NotFound();
    if (!store.Load(http).CanPlay(id)) return Results.StatusCode(StatusCodes.Status403Forbidden);

    return Results.Ok(new LevelDto(level.Id, level.Size, level.Stones.Select(s => new[] { s.X, s.Y }).ToArray()));
});

api.MapPost("/levels/{id:int}/solve", (int id, SolveRequest body, HttpContext http, IProgressStore store, LevelCatalog levels) =>
{
    if (levels.Get(id) is not { } level) return Results.NotFound();

    var progress = store.Load(http);
    if (!progress.CanPlay(id)) return Results.StatusCode(StatusCodes.Status403Forbidden);

    var moves = body.Moves?
        .Where(m => m is { Length: 2 })
        .Select(m => new Cell(m[0], m[1]))
        .ToList();

    if (moves is null || moves.Count == 0 || moves.Count > 256 || !Rules.IsValidSolution(level, moves))
        return Results.BadRequest(new { error = "That solution isn't valid." });

    progress.Completed.Add(id);
    store.Save(http, progress);
    return Results.Ok(ToDto(progress, levels));
});

app.Run();

static ProgressDto ToDto(PlayerProgress p, LevelCatalog levels) =>
    new(levels.Count, Math.Min(p.HighestUnlocked, levels.Count), p.Completed.Where(id => id <= levels.Count).ToArray());

record ProgressDto(int Total, int Unlocked, int[] Completed);
record LevelDto(int Id, int Size, int[][] Stones);
record SolveRequest(int[][]? Moves);
record HostRedirect(string From, string To);

public partial class Program;
