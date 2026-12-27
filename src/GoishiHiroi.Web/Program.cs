using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using GoishiHiroi.Web.Daily;
using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Dev;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;
using GoishiHiroi.Web.Roguelite;
using GoishiHiroi.Web.Stats;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
var isDev = builder.Environment.IsDevelopment();

builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);

builder.Services.AddSingleton(sp =>
{
    var log = sp.GetRequiredService<ILogger<LevelCatalog>>();
    return LevelCatalog.LoadFromDirectory(
        Path.Combine(builder.Environment.ContentRootPath, "Levels"),
        (file, ex) => log.LogWarning(ex, "Skipped {File}: not a valid level pack.", Path.GetFileName(file)));
});
// Data Protection encrypts the progress cookie. On Azure App Service, keep the keys in the
// persistent /home share so cookies stay valid across restarts and deployments.
var dataProtection = builder.Services.AddDataProtection().SetApplicationName("GoishiHiroi");
var azureHome = Environment.GetEnvironmentVariable("HOME");
if (Environment.GetEnvironmentVariable("WEBSITE_INSTANCE_ID") is not null && azureHome is not null)
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(azureHome, "ASP.NET", "DataProtection-Keys")));

builder.Services.AddSingleton<IProgressStore, CookieProgressStore>();
builder.Services.AddSingleton<ProgressTransfer>();
builder.Services.AddSingleton<RecoveryCodes>();
builder.Services.AddSingleton<Hints>();
builder.Services.AddSingleton<RunStore>(); // the roguelite, dev only

// Play statistics go to the database in connection string "Game" (Azure SQL; LocalDB when
// developing). Without one the site works exactly the same, just without statistics.
if (builder.Configuration.GetConnectionString("Game") is { Length: > 0 } gameDb)
{
    builder.Services.AddDbContext<GameDb>(o => o.UseSqlServer(gameDb, sql => sql.EnableRetryOnFailure()));
    builder.Services.AddSingleton<QueuedPlayEvents>();
    builder.Services.AddHostedService<PlayEventWriter>();
}
// Dev mode (see DevMode): everything unlocked for the owner, and their plays aren't counted.
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<DevMode>();
builder.Services.AddSingleton<IPlayEvents>(sp => new SkipDevPlayEvents(
    sp.GetService<QueuedPlayEvents>() ?? (IPlayEvents)new NoPlayEvents(),
    sp.GetRequiredService<IHttpContextAccessor>(),
    sp.GetRequiredService<DevMode>()));

// The daily puzzle: generated days ahead in the background, stored in the database when there is one.
// Development only: "Daily:PretendToday" (e.g. 2026-12-25) makes the site act as if it's that
// day, to check special days in the calendar. Ignored in production.
builder.Services.AddSingleton(isDev && DateOnly.TryParse(builder.Configuration["Daily:PretendToday"], out var pretendToday)
    ? new PretendClock(pretendToday)
    : TimeProvider.System);
builder.Services.AddSingleton<DailyPuzzles>();
builder.Services.AddSingleton<DailyStandings>();
builder.Services.AddHostedService<DailyPuzzleMaker>();

builder.Services.AddRazorPages(); // only the private /stats page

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
    // The roguelite (dev only) asks the server for the score on every stone tapped.
    o.AddPolicy("run", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 900, Window = TimeSpan.FromMinutes(1) }));
    // Few tries per minute on the password-protected stats page, against password guessing.
    // Entering a transfer code: a few tries per minute, so codes can't be guessed.
    o.AddPolicy("transfer", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("stats", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 20, Window = TimeSpan.FromMinutes(1) }));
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

// The minifier marks scripts and styles "cache for a year, never re-check". Then a phone keeps
// running an old app.js after an update. Instead, browsers re-check every time (cheap: the ETag
// makes it a 304 "not modified" when nothing changed), so an update reaches everyone at once.
app.Use(async (http, next) =>
{
    if (http.Request.Path.StartsWithSegments("/js") || http.Request.Path.StartsWithSegments("/css"))
        http.Response.OnStarting(() =>
        {
            http.Response.Headers.CacheControl = "no-cache";
            return Task.CompletedTask;
        });
    await next();
});
// The game page links its script and stylesheet with a version made from their contents
// (app.js?v=3f9c2a1b). Every deploy that changes them gives them a new address, so no browser,
// however stubborn its cache, can combine a new page with an old script or stylesheet.
// The same for the other pages, at addresses without ".html": the privacy page and the
// How-to-play page in each language (for search engines; they link to each other).
var pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
{
    ["/"] = VersionedGamePage(app.Environment.WebRootPath, "index.html"),
    ["/index.html"] = VersionedGamePage(app.Environment.WebRootPath, "index.html"),
    ["/privacy"] = VersionedGamePage(app.Environment.WebRootPath, "privacy.html"),
    ["/how-to-play"] = VersionedGamePage(app.Environment.WebRootPath, "how-to-play.html"),
    ["/nl/spelregels"] = VersionedGamePage(app.Environment.WebRootPath, "nl-spelregels.html"),
};
// The roguelite (道中, dev only while it's tried out): its page and files are only there in dev
// mode; anyone else gets 404, as if they don't exist.
var runPage = VersionedGamePage(app.Environment.WebRootPath, "run.html");
app.Use(async (http, next) =>
{
    var path = http.Request.Path.Value ?? "";
    var isRun = path.Equals("/run", StringComparison.OrdinalIgnoreCase);
    if (isRun || path.StartsWith("/run.html", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/js/run", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/css/run", StringComparison.OrdinalIgnoreCase))
    {
        if (!http.RequestServices.GetRequiredService<DevMode>().IsOn(http)) { http.Response.StatusCode = StatusCodes.Status404NotFound; return; }
        if (isRun)
        {
            http.Response.ContentType = "text/html; charset=utf-8";
            http.Response.Headers.CacheControl = "no-cache";
            await http.Response.WriteAsync(runPage);
            return;
        }
    }
    await next();
});

// Each daily puzzle has its own address, /daily/2026-12-26, and /daily is today's: the game
// page itself, which opens that puzzle.
var dailyAddress = new System.Text.RegularExpressions.Regex(@"^/daily(/\d{4}-\d{2}-\d{2})?/?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
app.Use(async (http, next) =>
{
    var path = http.Request.Path.Value ?? "";
    if ((HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
        && (pages.TryGetValue(path, out var page) || (dailyAddress.IsMatch(path) && pages.TryGetValue("/", out page))))
    {
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-cache";
        await http.Response.WriteAsync(page);
        return;
    }
    await next();
});

app.UseWebOptimizer();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache", // revalidate with ETag
});
app.UseRateLimiter();
app.UseWhen(http => http.Request.Path.StartsWithSegments("/stats"), stats => stats.UseMiddleware<StatsPassword>());

app.MapRazorPages().RequireRateLimiting("stats");

var api = app.MapGroup("/api").RequireRateLimiting("api");
app.MapRunApi();

// GET  /api/progress                          → every pack with the player's progress
// GET  /api/packs/{pack}/levels/{id}          → one level, only if it's unlocked
// POST /api/packs/{pack}/levels/{id}/solve    → checks the moves; on success records progress
// POST /api/packs/{pack}/levels/{id}/attempt  → a failed attempt (stuck or restarted), for the statistics
// GET  /api/daily                             → the daily puzzles up to today, with the player's solved days
// POST /api/packs/{pack}/levels/{id}/hint     → a starting stone from which the board can be cleared
// POST /api/transfer                          → a code to move this browser's progress to another device
// POST /api/transfer/redeem                   → merges the progress behind a code into this browser's
//
// The daily puzzles use the same level endpoints with pack "daily" and the date as level
// number: /api/packs/daily/levels/20261223. Every day up to today is open; later days don't exist yet.

api.MapGet("/progress", (HttpContext http, IProgressStore store, LevelCatalog catalog, IPlayEvents events, DevMode dev) =>
{
    var progress = store.Load(http);
    store.Save(http, progress); // keeps the cookie from expiring, and gives new players their anonymous id
    events.Record(progress.PlayerId, PlayEventKind.Visit); // called once each time the game is opened
    return Results.Ok(ToDto(progress, catalog, dev.IsOn(http)));
});

api.MapGet("/daily", (HttpContext http, IProgressStore store, DailyPuzzles daily, DevMode dev) =>
    Results.Ok(ToDailyDto(store.Load(http), daily, dev.IsOn(http))));

api.MapGet("/packs/{packId}/levels/{id:int}", (string packId, int id, HttpContext http, IProgressStore store, LevelCatalog catalog, DailyPuzzles daily, IPlayEvents events, DevMode dev) =>
{
    var progress = store.Load(http);
    var (pack, level, result) = Find(packId, id, progress, catalog, daily, dev.IsOn(http));
    if (level is null) return result;

    events.Record(progress.PlayerId, PlayEventKind.LevelOpened, pack, id);
    return Results.Ok(new LevelDto(pack, level.Id, level.Size, level.Stones.Select(s => new[] { s.X, s.Y }).ToArray(), level.Tip, level.Label));
});

api.MapPost("/packs/{packId}/levels/{id:int}/solve", async (string packId, int id, SolveRequest body, HttpContext http, IProgressStore store, LevelCatalog catalog, DailyPuzzles daily, DailyStandings standings, IPlayEvents events, DevMode dev) =>
{
    var progress = store.Load(http);
    var isDev = dev.IsOn(http);
    var (pack, level, result) = Find(packId, id, progress, catalog, daily, isDev);
    if (level is null) return result;

    var moves = body.Moves?
        .Where(m => m is { Length: 2 })
        .Select(m => new Cell(m[0], m[1]))
        .ToList();

    if (moves is null || moves.Count == 0 || moves.Count > 256 || !Rules.IsValidSolution(level, moves))
        return Results.BadRequest(new { error = "That solution isn't valid." });

    var isDaily = DailyPuzzles.TryParseId(id, out var day) && pack == DailyPuzzles.PackId;
    if (isDaily) progress.MarkDailySolved(day);
    else progress.MarkCompleted(pack, id);
    store.Save(http, progress);
    var elapsed = ClampElapsed(body.ElapsedMs);
    events.Record(progress.PlayerId, PlayEventKind.Solved, pack, id, moves.Count, elapsed);
    // The answer has the same shape as GET /progress, or GET /daily for a daily puzzle. A daily
    // solve also says how its time compares ("faster than 62%"); dev mode solves aren't counted.
    if (!isDaily) return Results.Ok(ToDto(progress, catalog, isDev));
    var standing = elapsed is { } ms ? await standings.SolveAsync(day, progress.PlayerId, ms, count: !isDev) : null;
    return Results.Ok(ToDailyDto(progress, daily, isDev) with { Standing = standing });
});

api.MapPost("/packs/{packId}/levels/{id:int}/attempt", (string packId, int id, AttemptRequest body, HttpContext http, IProgressStore store, LevelCatalog catalog, DailyPuzzles daily, IPlayEvents events, DevMode dev) =>
{
    var progress = store.Load(http);
    var (pack, level, result) = Find(packId, id, progress, catalog, daily, dev.IsOn(http));
    if (level is null) return result;

    PlayEventKind? kind = body.Outcome switch { "stuck" => PlayEventKind.Stuck, "restart" => PlayEventKind.Restarted, _ => null };
    if (kind is null) return Results.BadRequest();

    events.Record(progress.PlayerId, kind.Value, pack, id, Math.Clamp(body.Moves, 0, 256), ClampElapsed(body.ElapsedMs));
    return Results.NoContent();
});

api.MapPost("/packs/{packId}/levels/{id:int}/hint", (string packId, int id, HttpContext http, IProgressStore store, LevelCatalog catalog, DailyPuzzles daily, DailyStandings standings, Hints hints, IPlayEvents events, DevMode dev) =>
{
    var progress = store.Load(http);
    var (pack, level, result) = Find(packId, id, progress, catalog, daily, dev.IsOn(http));
    if (level is null) return result;
    if (hints.Start(pack, id, level) is not { } start) return Results.NotFound();

    events.Record(progress.PlayerId, PlayEventKind.Hint, pack, id);
    // A daily puzzle solved with a hint still counts, but its time isn't compared with others'.
    if (pack == DailyPuzzles.PackId && DailyPuzzles.TryParseId(id, out var day)) standings.Hinted(day, progress.PlayerId);
    return Results.Ok(new HintDto(start.X, start.Y));
});

api.MapPost("/transfer", (HttpContext http, IProgressStore store, ProgressTransfer transfer) =>
{
    var progress = store.Load(http);
    var code = transfer.Create(progress);
    return Results.Ok(new TransferCodeDto(code, (int)ProgressTransfer.Lifetime.TotalSeconds));
});

app.MapPost("/api/transfer/redeem", async (RedeemRequest body, HttpContext http, IProgressStore store, ProgressTransfer transfer, RecoveryCodes recovery, LevelCatalog catalog, DevMode dev, ILogger<RecoveryCodes> log) =>
{
    // A transfer code from another device, or else a recovery code made on the statistics page.
    var moved = transfer.Redeem(body.Code);
    if (moved is null)
    {
        try { moved = await recovery.RedeemAsync(body.Code, http.RequestAborted); }
        catch (Exception ex) when (!http.RequestAborted.IsCancellationRequested) { log.LogWarning(ex, "Couldn't check a recovery code."); }
    }
    if (moved is null)
        return Results.NotFound(new { error = "That code doesn't work. It may have expired or been used already." });

    var here = store.Load(http);
    var merged = PlayerProgress.Merge(moved, here);
    store.Save(http, merged);
    var levels = merged.ByPack.Values.Sum(s => s.Count);
    return Results.Ok(new RedeemedDto(levels, merged.DailySolved.Count, ToDto(merged, catalog, dev.IsOn(http))));
}).RequireRateLimiting("transfer");

app.Run();

// A page with "?v=…" after each /js/… and /css/… file replaced by a hash of that file.
static string VersionedGamePage(string webRoot, string file)
{
    var html = File.ReadAllText(Path.Combine(webRoot, file));
    return System.Text.RegularExpressions.Regex.Replace(html, @"(/(?:js|css)/[\w.-]+\.(?:js|css))(\?v=[^""]*)?""", m =>
    {
        var file = Path.Combine(webRoot, m.Groups[1].Value.TrimStart('/'));
        if (!File.Exists(file)) return m.Value;
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file)))[..8];
        return $"{m.Groups[1].Value}?v={hash}\"";
    });
}

// Time on a level as reported by the browser; capped at a day so one forgotten tab can't skew the numbers.
static int? ClampElapsed(int? ms) => ms is null ? null : Math.Clamp(ms.Value, 0, 24 * 60 * 60 * 1000);

// Looks up a level and checks the player may play it. Campaign levels unlock one by one; daily
// puzzles are open up to today. In dev mode everything is open, including daily puzzles made
// ahead. Returns the level, or null with the response to send instead.
static (string Pack, Level? Level, IResult Result) Find(string packId, int id, PlayerProgress progress, LevelCatalog catalog, DailyPuzzles daily, bool dev)
{
    if (DailyPuzzles.IsDaily(packId))
    {
        // Days after today get the same 404 as days that don't exist: nothing to peek at.
        return DailyPuzzles.TryParseId(id, out var day) && (dev || day <= daily.Today) && daily.Get(day) is { } puzzle
            ? (DailyPuzzles.PackId, puzzle, Results.Ok())
            : (DailyPuzzles.PackId, null, Results.NotFound());
    }

    if (catalog.GetPack(packId) is not { } pack || pack.Get(id) is not { } level)
        return (packId, null, Results.NotFound());
    return dev || progress.CanPlay(pack.Id, id)
        ? (pack.Id, level, Results.Ok())
        : (pack.Id, null, Results.StatusCode(StatusCodes.Status403Forbidden));
}

static DailyDto ToDailyDto(PlayerProgress p, DailyPuzzles daily, bool dev)
{
    var today = daily.Today;
    return new DailyDto(
        today.ToString("yyyy-MM-dd"),
        p.DailyStreak(today),
        daily.UpTo(dev ? DateOnly.MaxValue : today) // dev mode: the days made ahead too
            .Select(d => new DayDto(DailyPuzzles.ToId(d.Day), d.Day.ToString("yyyy-MM-dd"), d.Level.Size, d.Level.Label, p.IsDailySolved(d.Day), SpecialDays.For(d.Day)))
            .ToArray());
}

static ProgressDto ToDto(PlayerProgress p, LevelCatalog catalog, bool dev) => new(catalog.Packs
    .Select(pack => new PackDto(
        pack.Id,
        pack.Name,
        pack.Count,
        dev ? pack.Count : Math.Min(p.HighestUnlocked(pack.Id), pack.Count),
        Math.Min(p.HighestUnlocked(pack.Id), pack.Count),
        p.Completed(pack.Id).Where(id => id <= pack.Count).ToArray(),
        pack.Levels.Count(l => l.IsTutorial),
        pack.Levels.Select(l => l.Size).ToArray(),
        pack.Levels.Select(l => l.Label).ToArray()))
    .ToArray(), dev);

// Dev: dev mode is on in this browser (the game shows a small DEV mark).
record ProgressDto(PackDto[] Packs, bool Dev);
// Unlocked: the highest level that may be played (all of them in dev mode). Next: where the
// player is in the campaign, for "continue". Sizes and Labels: per level in order, so the level
// list can group them (5×5, 6×6, …) and show how hard each one is. Labels are "Tutorial",
// "Easy", "Medium", "Hard", "Expert" or "Master".
record PackDto(string Id, string Name, int Total, int Unlocked, int Next, int[] Completed, int Tutorials, int[] Sizes, string?[] Labels);
// Days: newest first. Id is the "level number" for the level endpoints (20261223).
// Standing: only in the answer to a solve, see DailyStandings.
record DailyDto(string Today, int Streak, DayDto[] Days, Standing? Standing = null);
// Special: a holiday or fun date (name, kanji, note, greeting), or null on an ordinary day.
record DayDto(int Id, string Date, int Size, string? Label, bool Solved, SpecialDay? Special);
record LevelDto(string Pack, int Id, int Size, int[][] Stones, string? Tip, string? Label);
record SolveRequest(int[][]? Moves, int? ElapsedMs = null);
record AttemptRequest(string? Outcome, int Moves, int? ElapsedMs);
record HostRedirect(string From, string To);
record TransferCodeDto(string Code, int ExpiresInSeconds);
record HintDto(int X, int Y);
record RedeemRequest(string? Code);
// Levels and Daily: what this browser has now, after merging. Progress: as GET /progress.
record RedeemedDto(int Levels, int Daily, ProgressDto Progress);

public partial class Program;
