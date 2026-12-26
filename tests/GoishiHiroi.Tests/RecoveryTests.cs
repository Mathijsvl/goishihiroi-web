using GoishiHiroi.Web.Data;
using GoishiHiroi.Web.Progress;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoishiHiroi.Tests;

/// <summary>Recovery codes from the statistics page, against an in-memory SQLite database.</summary>
public class RecoveryTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _services;
    private readonly Clock _clock = new();
    private readonly RecoveryCodes _codes;

    public RecoveryTests()
    {
        _connection.Open();
        _services = new ServiceCollection()
            .AddDbContext<GameDb>(o => o.UseSqlite(_connection))
            .BuildServiceProvider();
        using (var scope = _services.CreateScope()) scope.ServiceProvider.GetRequiredService<GameDb>().Database.EnsureCreated();
        _codes = new RecoveryCodes(_services.GetRequiredService<IServiceScopeFactory>(), _clock);
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    [Fact]
    public async Task A_code_clears_every_level_before_the_one_to_continue_on()
    {
        var code = await _codes.CreateAsync("main", 39);
        var progress = await _codes.RedeemAsync(code!.Code.ToLowerInvariant().Insert(3, "-"));

        Assert.NotNull(progress);
        Assert.Equal(Enumerable.Range(1, 39), progress.Completed("main"));
        Assert.Equal(40, progress.HighestUnlocked("main"));
    }

    [Fact]
    public async Task A_code_works_once()
    {
        var code = await _codes.CreateAsync("main", 10);
        Assert.NotNull(await _codes.RedeemAsync(code!.Code));
        Assert.Null(await _codes.RedeemAsync(code.Code));
    }

    [Fact]
    public async Task A_code_still_works_after_a_day_and_not_after_a_week()
    {
        var first = await _codes.CreateAsync("main", 10);
        var second = await _codes.CreateAsync("main", 10);

        _clock.Advance(TimeSpan.FromHours(30));
        Assert.NotNull(await _codes.RedeemAsync(first!.Code));

        _clock.Advance(RecoveryCodes.Lifetime);
        Assert.Null(await _codes.RedeemAsync(second!.Code));
    }

    [Fact]
    public async Task Unknown_codes_give_nothing()
    {
        Assert.Null(await _codes.RedeemAsync("ABCDEF"));
        Assert.Null(await _codes.RedeemAsync("not a code"));
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
