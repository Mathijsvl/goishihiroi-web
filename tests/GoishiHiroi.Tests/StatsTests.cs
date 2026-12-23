using System.Text;
using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Stats;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace GoishiHiroi.Tests;

public class StatsTests : IDisposable
{
    // Production uses SQL Server; an in-memory SQLite database is close enough to test the sums.
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly GameDb _db;

    private static readonly DateTime Now = new(2027, 1, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly LevelPack Pack = new("main", "Levels",
    [
        Level.FromRows(1, ["o.o", "...", "..."], score: 0.2),
        Level.FromRows(2, ["o.o", "...", "o.."], score: 1.8),
        Level.FromRows(3, ["o.o", "...", "o.o"], score: 3.0),
    ]);

    public StatsTests()
    {
        _connection.Open();
        _db = new GameDb(new DbContextOptionsBuilder<GameDb>().UseSqlite(_connection).Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private static readonly Guid Ann = Guid.NewGuid(), Bob = Guid.NewGuid(), Cas = Guid.NewGuid();

    private void Add(Guid player, PlayEventKind kind, double hoursAgo, int? level = null, int? elapsedMs = null) =>
        _db.PlayEvents.Add(new PlayEvent
        {
            PlayerId = player,
            Kind = kind,
            At = Now.AddHours(-hoursAgo),
            Pack = level is null ? null : "main",
            Level = level,
            ElapsedMs = elapsedMs,
        });

    private async Task<StatsReport> Report()
    {
        await _db.SaveChangesAsync();
        return await StatsQueries.BuildAsync(_db, Pack, Now);
    }

    [Fact]
    public async Task Counts_visits_and_different_players_per_day()
    {
        Add(Ann, PlayEventKind.Visit, 1);
        Add(Ann, PlayEventKind.Visit, 2);
        Add(Bob, PlayEventKind.Visit, 3);
        Add(Cas, PlayEventKind.Visit, 24 * 3); // three days ago
        Add(Cas, PlayEventKind.Visit, 24 * 40); // too long ago for the 30-day list

        var r = await Report();

        Assert.Equal(new DayRow(new DateOnly(2027, 1, 10), 3, 2), r.Days[0]);
        Assert.Equal(new DayRow(new DateOnly(2027, 1, 7), 1, 1), r.Days[3]);
        Assert.Equal(30, r.Days.Count);
        Assert.Equal(2, r.PlayersToday);
        Assert.Equal(3, r.PlayersLast7Days);
        Assert.Equal(4, r.VisitsLast7Days);
        Assert.Equal(3, r.PlayersAllTime);
    }

    [Fact]
    public async Task Measures_each_level_from_what_players_did()
    {
        // Ann: clears 1 straight away (20 s), gets stuck twice on 2, then clears it (90 s).
        Add(Ann, PlayEventKind.LevelOpened, 5, 1);
        Add(Ann, PlayEventKind.Solved, 4.9, 1, 20_000);
        Add(Ann, PlayEventKind.LevelOpened, 4.8, 2);
        Add(Ann, PlayEventKind.Stuck, 4.7, 2);
        Add(Ann, PlayEventKind.Restarted, 4.6, 2);
        Add(Ann, PlayEventKind.Solved, 4.5, 2, 90_000);
        Add(Ann, PlayEventKind.Stuck, 4.4, 2); // after her first clear: not counted
        Add(Ann, PlayEventKind.LevelOpened, 4.3, 3);

        // Bob: clears 1 (40 s), opens 2 and leaves for good (10 days ago).
        Add(Bob, PlayEventKind.LevelOpened, 24 * 10 + 2, 1);
        Add(Bob, PlayEventKind.Solved, 24 * 10 + 1, 1, 40_000);
        Add(Bob, PlayEventKind.LevelOpened, 24 * 10, 2);

        var r = await Report();
        var (l1, l2, l3) = (r.Levels[0], r.Levels[1], r.Levels[2]);

        Assert.Equal((2, 2, 1.0), (l1.Reached, l1.Solved, l1.SolveRate!.Value));
        Assert.Equal(30, l1.MedianSeconds); // (20 + 40) / 2
        Assert.Equal(0, l1.FailsPerSolver);

        Assert.Equal((2, 1, 0.5), (l2.Reached, l2.Solved, l2.SolveRate!.Value));
        Assert.Equal(2, l2.FailsPerSolver);
        Assert.Equal(90, l2.MedianSeconds);
        Assert.Equal((1, 1), (l2.AtLevel, l2.StoppedHere)); // Bob, gone for 10 days

        Assert.Equal((1, 0), (l3.Reached, l3.Solved));
        Assert.Equal((1, 0), (l3.AtLevel, l3.StoppedHere)); // Ann, still playing
        Assert.Null(l3.MedianSeconds);
        Assert.Equal("Hard", l3.Label);
    }

    [Fact]
    public async Task Measures_daily_puzzles_by_date()
    {
        var day = new DateOnly(2027, 1, 9);
        var puzzle = Level.FromRows(20270109, ["o.o", "...", "o.o"], score: 3.7);
        void Daily(Guid player, PlayEventKind kind, double hoursAgo, int? ms = null) =>
            _db.PlayEvents.Add(new PlayEvent { PlayerId = player, Kind = kind, At = Now.AddHours(-hoursAgo), Pack = "daily", Level = 20270109, ElapsedMs = ms });

        Daily(Ann, PlayEventKind.LevelOpened, 3);
        Daily(Ann, PlayEventKind.Stuck, 2.9);
        Daily(Ann, PlayEventKind.Solved, 2.8, 120_000);
        Daily(Bob, PlayEventKind.LevelOpened, 2);
        Add(Cas, PlayEventKind.LevelOpened, 1, 9); // level 9 of the campaign: not the same thing
        await _db.SaveChangesAsync();

        var r = await StatsQueries.BuildAsync(_db, Pack, Now, daily: [(day, puzzle)]);

        var d = Assert.Single(r.Daily);
        Assert.Equal((day, "Expert", 2, 1), (d.Day, d.Label, d.Reached, d.Solved));
        Assert.Equal((1.0, 120), (d.FailsPerSolver!.Value, d.MedianSeconds!.Value));
    }

    [Fact]
    public async Task Works_without_any_data()
    {
        var r = await Report();
        Assert.Equal(0, r.PlayersAllTime);
        Assert.All(r.Levels, l => Assert.Null(l.SolveRate));
    }
}

public class StatsPasswordTests
{
    private static async Task<int> Status(string? password, string? authorization)
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Stats:Password"] = password })
            .Build();
        var reachedPage = false;
        var middleware = new StatsPassword(_ => { reachedPage = true; return Task.CompletedTask; }, config);

        var http = new DefaultHttpContext();
        if (authorization is not null) http.Request.Headers.Authorization = authorization;
        await middleware.InvokeAsync(http);

        return reachedPage ? 200 : http.Response.StatusCode;
    }

    private static string Basic(string userAndPassword) =>
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(userAndPassword));

    [Fact] public async Task No_password_configured_means_no_page() => Assert.Equal(404, await Status(null, Basic("x:anything")));
    [Fact] public async Task Asks_for_the_password() => Assert.Equal(401, await Status("s3cret", null));
    [Fact] public async Task Wrong_password_is_refused() => Assert.Equal(401, await Status("s3cret", Basic("me:guess")));
    [Fact] public async Task Garbage_header_is_refused() => Assert.Equal(401, await Status("s3cret", "Basic %%%"));
    [Fact] public async Task Right_password_opens_the_page() => Assert.Equal(200, await Status("s3cret", Basic("me:s3cret")));
    [Fact] public async Task Password_may_contain_a_colon() => Assert.Equal(200, await Status("a:b", Basic("me:a:b")));
}
