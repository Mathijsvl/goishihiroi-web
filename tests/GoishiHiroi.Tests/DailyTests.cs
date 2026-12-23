using GoishiHiroi.Web.Daily;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GoishiHiroi.Tests;

public class DailyTests
{
    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    [Fact]
    public void A_new_day_starts_at_midnight_Dutch_time()
    {
        // 23:30 UTC in winter is 00:30 in Amsterdam: already the next day there.
        var daily = new DailyPuzzles(new FixedTime(new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 24), daily.Today);

        daily = new DailyPuzzles(new FixedTime(new DateTimeOffset(2026, 12, 23, 22, 30, 0, TimeSpan.Zero)));
        Assert.Equal(new DateOnly(2026, 12, 23), daily.Today);
    }

    [Theory]
    [InlineData(20261223, true)]
    [InlineData(20240229, true)]  // leap day
    [InlineData(20250229, false)]
    [InlineData(20261301, false)]
    [InlineData(20261200, false)]
    [InlineData(5, false)]
    public void Day_numbers_are_dates(int id, bool valid)
    {
        Assert.Equal(valid, DailyPuzzles.TryParseId(id, out var day));
        if (valid) Assert.Equal(id, DailyPuzzles.ToId(day));
    }

    [Fact]
    public void Every_weekday_has_one_clear_label_and_is_never_tutorial_easy()
    {
        var monday = new DateOnly(2027, 1, 4);
        var labels = new List<string>();
        for (int i = 0; i < 7; i++)
        {
            var plan = DailyPuzzles.PlanFor(monday.AddDays(i));
            Assert.True(plan.MinScore >= 1.0);
            Assert.Equal(Difficulty.Label(plan.MinScore), Difficulty.Label(plan.MaxScore));
            labels.Add(Difficulty.Label(plan.MinScore));
        }
        Assert.Equal(["Easy", "Medium", "Medium", "Hard", "Hard", "Expert", "Expert"], labels);
    }

    [Theory]
    [InlineData("2027-01-04")] // Monday, Easy
    [InlineData("2027-01-06")] // Wednesday, Medium
    [InlineData("2027-01-08")] // Friday, Hard
    public void A_day_gets_a_solvable_puzzle_of_its_planned_difficulty_and_the_same_one_every_time(string date)
    {
        var day = DateOnly.Parse(date);
        var a = DailyPuzzles.Generate(day, _ => true)!;
        var b = DailyPuzzles.Generate(day, _ => true)!;

        var plan = DailyPuzzles.PlanFor(day);
        Assert.Equal(plan.Size, a.Size);
        Assert.InRange(a.Score!.Value, plan.MinScore, plan.MaxScore);
        Assert.Equal(Math.Round(Difficulty.Analyse(a).Score, 2), a.Score);
        Assert.NotNull(Solver.Solve(a));
        Assert.Equal(DailyPuzzles.ToId(day), a.Id);
        Assert.Equal(a.ToRows(), b.ToRows());
    }

    [Fact]
    public void Generation_skips_puzzles_that_already_exist()
    {
        var day = new DateOnly(2027, 1, 4);
        var first = DailyPuzzles.Generate(day, _ => true)!;
        var other = DailyPuzzles.Generate(day, l => l.ShapeKey() != first.ShapeKey())!;
        Assert.NotEqual(first.ShapeKey(), other.ShapeKey());
    }

    [Fact]
    public void The_archive_lists_days_up_to_today_newest_first()
    {
        var daily = new DailyPuzzles(TimeProvider.System);
        var level = Level.FromRows(0, ["o.o", "...", "o.o"], score: 1.2);
        foreach (var d in new[] { 20, 22, 21, 23 }) daily.Add(new DateOnly(2026, 12, d), level);

        var days = daily.UpTo(new DateOnly(2026, 12, 22));
        Assert.Equal([22, 21, 20], days.Select(d => d.Day.Day));
        Assert.Equal(20261222, days[0].Level.Id);
    }
}

public class DailyProgressTests
{
    private static readonly IDataProtectionProvider Keys = new EphemeralDataProtectionProvider();

    [Fact]
    public void Solved_days_survive_the_cookie()
    {
        var store = new CookieProgressStore(Keys, new Env());
        var progress = new PlayerProgress();
        progress.MarkCompleted("main", 1);
        progress.MarkDailySolved(new DateOnly(2026, 12, 20));
        progress.MarkDailySolved(new DateOnly(2027, 3, 1));

        var saving = new DefaultHttpContext();
        store.Save(saving, progress);
        var cookie = saving.Response.Headers.SetCookie.ToString().Split(';')[0]; // "gh_progress=…"

        var loading = new DefaultHttpContext();
        loading.Request.Headers.Cookie = cookie;
        var loaded = store.Load(loading);

        Assert.Equal(progress.PlayerId, loaded.PlayerId);
        Assert.Equal([new DateOnly(2026, 12, 20), new DateOnly(2027, 3, 1)], loaded.DailySolved);
        Assert.Equal(2, loaded.HighestUnlocked("main"));
    }

    [Fact]
    public void A_year_of_daily_puzzles_fits_easily_in_the_cookie()
    {
        var year = Enumerable.Range(0, 365).Select(i => new DateOnly(2027, 1, 1).AddDays(i)).ToList();
        var encoded = DaySet.Encode(year);
        Assert.True(encoded.Length < 150, $"{encoded.Length} characters");
        Assert.Equal(year, DaySet.Decode(encoded));
    }

    [Fact]
    public void Streak_counts_days_in_a_row_and_today_unsolved_does_not_break_it()
    {
        var today = new DateOnly(2026, 12, 23);
        var p = new PlayerProgress(dailySolved: [today.AddDays(-1), today.AddDays(-2), today.AddDays(-4)]);
        Assert.Equal(2, p.DailyStreak(today));

        p.MarkDailySolved(today);
        Assert.Equal(3, p.DailyStreak(today));
        Assert.Equal(0, p.DailyStreak(today.AddDays(2))); // missed yesterday
    }

    private sealed class Env : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Production";
        public string ApplicationName { get; set; } = "Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}

public class SpecialDayTests
{
    [Theory]
    [InlineData(2024, "2024-03-31")]
    [InlineData(2025, "2025-04-20")]
    [InlineData(2027, "2027-03-28")]
    [InlineData(2028, "2028-04-16")]
    [InlineData(2038, "2038-04-25")] // latest possible
    public void Easter_is_calculated_correctly(int year, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), SpecialDays.Easter(year));

    [Theory]
    [InlineData("2026-12-25", "Christmas")]
    [InlineData("2027-01-01", "New Year’s Day")]
    [InlineData("2027-02-06", "Lunar New Year")]
    [InlineData("2027-03-14", "Pi Day")]
    [InlineData("2027-03-28", "Easter")]
    [InlineData("2027-07-07", "Tanabata")]
    [InlineData("2027-08-13", "Friday the 13th")]
    [InlineData("2028-02-29", "Leap Day")]
    [InlineData("2027-10-31", "Halloween")]
    public void Special_days_fall_on_their_dates(string date, string name) =>
        Assert.Equal(name, SpecialDays.For(DateOnly.Parse(date))?.Name);

    [Fact]
    public void Ordinary_days_are_ordinary()
    {
        Assert.Null(SpecialDays.For(new DateOnly(2027, 1, 5)));
        Assert.Null(SpecialDays.For(new DateOnly(2027, 9, 13))); // a 13th, but a Monday
    }

    [Fact]
    public void Every_special_day_has_one_kanji_a_note_and_a_greeting()
    {
        var all = Enumerable.Range(0, 366 * 4).Select(i => SpecialDays.For(new DateOnly(2027, 1, 1).AddDays(i))).OfType<SpecialDay>().ToList();
        Assert.True(all.Count > 40);
        Assert.All(all, s =>
        {
            Assert.Equal(1, s.Kanji.Length);
            Assert.False(string.IsNullOrWhiteSpace(s.Note));
            Assert.False(string.IsNullOrWhiteSpace(s.Greeting));
        });
    }
}
