using GoishiHiroi.Web.Progress;

namespace GoishiHiroi.Tests;

public class TransferTests
{
    private static PlayerProgress Progress(params int[] levels) =>
        new(new() { ["main"] = new SortedSet<int>(levels) }, Guid.NewGuid(), [new DateOnly(2026, 12, 20)]);

    [Fact]
    public void A_code_gives_the_progress_once()
    {
        var transfer = new ProgressTransfer(new TestClock());
        var progress = Progress(1, 2, 3);
        var code = transfer.Create(progress);

        Assert.Same(progress, transfer.Redeem(code));
        Assert.Null(transfer.Redeem(code));
    }

    [Fact]
    public void Codes_expire_after_ten_minutes()
    {
        var clock = new TestClock();
        var transfer = new ProgressTransfer(clock);
        var code = transfer.Create(Progress(1));
        clock.Advance(ProgressTransfer.Lifetime + TimeSpan.FromSeconds(1));
        Assert.Null(transfer.Redeem(code));
    }

    [Fact]
    public void A_new_code_replaces_the_players_earlier_one()
    {
        var transfer = new ProgressTransfer(new TestClock());
        var progress = Progress(1);
        var first = transfer.Create(progress);
        var second = transfer.Create(progress);
        Assert.Null(transfer.Redeem(first));
        Assert.NotNull(transfer.Redeem(second));
    }

    [Theory]
    [InlineData("k7m-4qx", "K7M4QX")]
    [InlineData(" K7M 4QX ", "K7M4QX")]
    [InlineData("K7M4Q", null)]       // too short
    [InlineData("K7M4Q0", null)]      // 0 is never in a code
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Typed_codes_are_tidied(string? typed, string? expected) => Assert.Equal(expected, ProgressTransfer.Normalize(typed));

    [Fact]
    public void Codes_use_only_unambiguous_characters()
    {
        var transfer = new ProgressTransfer(new TestClock());
        for (var i = 0; i < 200; i++)
        {
            var code = transfer.Create(Progress(1));
            Assert.Equal(ProgressTransfer.Length, code.Length);
            Assert.DoesNotContain(code, c => "01ILOUV8".Contains(c));
            Assert.Equal(code, ProgressTransfer.Normalize(code));
        }
    }

    [Fact]
    public void Merging_keeps_everything_from_both_devices()
    {
        var phone = new PlayerProgress(new() { ["main"] = new SortedSet<int> { 1, 2, 3, 4, 5 } }, Guid.NewGuid(), [new DateOnly(2026, 12, 20), new DateOnly(2026, 12, 21)]);
        var laptop = new PlayerProgress(new() { ["main"] = new SortedSet<int> { 1, 2, 7 }, ["other"] = new SortedSet<int> { 1 } }, Guid.NewGuid(), [new DateOnly(2026, 12, 22)]);

        var merged = PlayerProgress.Merge(phone, laptop);

        Assert.Equal([1, 2, 3, 4, 5, 7], merged.Completed("main"));
        Assert.Equal([1], merged.Completed("other"));
        Assert.Equal(3, merged.DailySolved.Count);
        Assert.Equal(3, merged.DailyStreak(new DateOnly(2026, 12, 22)));
        Assert.Equal(phone.PlayerId, merged.PlayerId); // one player in the statistics
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
