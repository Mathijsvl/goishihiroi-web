using GoishiHiroi.Web.Daily;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoishiHiroi.Tests;

/// <summary>"Faster than X%" for the daily puzzle, without a database (counts from the start).</summary>
public class StandingsTests
{
    private static readonly DateOnly Day = new(2026, 12, 24);

    private static DailyStandings Standings() =>
        new(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), NullLogger<DailyStandings>.Instance);

    [Fact]
    public async Task The_first_solver_is_first()
    {
        var s = await Standings().SolveAsync(Day, Guid.NewGuid(), 60_000, count: true);
        Assert.Equal(new Standing(null, 1), s);
    }

    [Fact]
    public async Task Too_few_others_gives_no_percentage()
    {
        var standings = Standings();
        for (var i = 0; i < DailyStandings.MinOthers - 1; i++) await standings.SolveAsync(Day, Guid.NewGuid(), 60_000, count: true);
        var s = await standings.SolveAsync(Day, Guid.NewGuid(), 30_000, count: true);
        Assert.Null(s.FasterThan);
        Assert.Equal(DailyStandings.MinOthers, s.Players);
    }

    [Fact]
    public async Task Percentage_of_the_others_with_a_slower_time()
    {
        var standings = Standings();
        foreach (var seconds in new[] { 10, 20, 50, 60, 70 }) await standings.SolveAsync(Day, Guid.NewGuid(), seconds * 1000, count: true);
        var s = await standings.SolveAsync(Day, Guid.NewGuid(), 30_000, count: true);
        Assert.Equal(60, s.FasterThan); // slower than 3 of 5
        Assert.Equal(6, s.Players);
    }

    [Fact]
    public async Task A_player_is_never_compared_with_their_own_earlier_time()
    {
        var standings = Standings();
        var me = Guid.NewGuid();
        foreach (var seconds in new[] { 10, 20, 50, 60 }) await standings.SolveAsync(Day, Guid.NewGuid(), seconds * 1000, count: true);
        await standings.SolveAsync(Day, me, 90_000, count: true);
        var again = await standings.SolveAsync(Day, me, 30_000, count: true);
        Assert.Equal(50, again.FasterThan); // 2 of the 4 others, not counting my own 90 s
        Assert.Equal(5, again.Players);
    }

    [Fact]
    public async Task A_solve_after_a_hint_is_not_compared_and_does_not_count()
    {
        var standings = Standings();
        var me = Guid.NewGuid();
        foreach (var seconds in new[] { 10, 20, 50, 60 }) await standings.SolveAsync(Day, Guid.NewGuid(), seconds * 1000, count: true);
        standings.Hinted(Day, me);

        var mine = await standings.SolveAsync(Day, me, 5_000, count: true);
        Assert.True(mine.Hinted);
        Assert.Null(mine.FasterThan);

        var next = await standings.SolveAsync(Day, Guid.NewGuid(), 15_000, count: true);
        Assert.Equal(75, next.FasterThan); // 3 of the 4 others; my hinted 5 s isn't among them
    }

    [Fact]
    public async Task A_hint_on_another_day_changes_nothing()
    {
        var standings = Standings();
        var me = Guid.NewGuid();
        standings.Hinted(Day.AddDays(-1), me);
        var s = await standings.SolveAsync(Day, me, 60_000, count: true);
        Assert.False(s.Hinted);
    }

    [Fact]
    public async Task Dev_mode_solves_are_not_counted()
    {
        var standings = Standings();
        await standings.SolveAsync(Day, Guid.NewGuid(), 1_000, count: false);
        var s = await standings.SolveAsync(Day, Guid.NewGuid(), 60_000, count: true);
        Assert.Equal(1, s.Players);
    }

    [Fact]
    public async Task Days_are_separate()
    {
        var standings = Standings();
        await standings.SolveAsync(Day, Guid.NewGuid(), 1_000, count: true);
        var s = await standings.SolveAsync(Day.AddDays(1), Guid.NewGuid(), 60_000, count: true);
        Assert.Equal(1, s.Players);
    }
}
