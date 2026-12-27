using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Roguelite;

namespace GoishiHiroi.Tests;

/// <summary>道中, the roguelite: your bag, placing and lifting, the path as your poker hand, and the run around it.</summary>
public class RogueliteTests
{
    private static readonly Dictionary<char, string> Kinds = new()
    {
        ['w'] = "white", ['b'] = "black", ['e'] = "echo", ['s'] = "snow", ['g'] = "gold",
        ['r'] = "red", ['l'] = "lantern", ['k'] = "kado", ['c'] = "coin",
    };

    /// <summary>A board from rows (w white, b black, e echo, s snow, g gold, l lantern, k corner, c coin, # rock) and a hand.</summary>
    private static Run RunOn(string[] rows, string hand = "", long target = 1_000_000, int paths = 3, string? master = null, params string[] charms)
    {
        var run = new Run(1);
        run.Charms.AddRange(charms);
        var board = new Board
        {
            Number = 1, Size = rows.Length, Target = target, Master = master, Deal = 0,
            PathsLeft = paths, PathsTotal = paths, LiftsLeft = Run.Lifts,
        };
        for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == '#') board.Rocks.Add(new Cell(x, y));
                else if (Kinds.TryGetValue(rows[y][x], out var kind)) board.Stones[new Cell(x, y)] = run.AddStone(kind).Id;
            }
        foreach (var c in hand) board.Hand.Add(run.AddStone(Kinds[c]).Id);
        run.UseBoard(board);
        return run;
    }

    private static Cell[] Cells(params (int x, int y)[] cells) => cells.Select(c => new Cell(c.x, c.y)).ToArray();
    private static Turn Walk(params (int x, int y)[] cells) => new([], [], Cells(cells));

    // The far corner keeps a stone, so these paths don't clear the board (that has its own ×5).
    private static readonly string Spare = "....w";

    [Fact]
    public void Stones_fire_in_order_white_white_black_echo_is_100()
    {
        var run = RunOn(["wwbe.", ".....", ".....", ".....", Spare]);
        var (result, error) = run.Play(Walk((0, 0), (1, 0), (2, 0), (3, 0)));

        Assert.Null(error);
        Assert.Equal(20, result!.Points);
        Assert.Equal(5, result.Mult);   // 1, +2 black, +2 the echo of the black
        Assert.Equal(100, result.Total);
    }

    [Fact]
    public void Ending_on_gold_doubles_it()
    {
        var run = RunOn(["wwbeg", ".....", ".....", ".....", Spare]);
        Assert.Equal(200, run.Play(Walk((0, 0), (1, 0), (2, 0), (3, 0), (4, 0))).Result!.Total);
    }

    [Fact]
    public void Gold_anywhere_but_last_does_nothing_and_says_why()
    {
        var run = RunOn(["gw...", ".....", ".....", ".....", Spare]);
        var result = run.Play(Walk((0, 0), (1, 0))).Result!;

        Assert.Equal(10, result.Total);
        Assert.Contains(result.Events, e => e.Kind == "none" && e.Label == "Gold only counts last");
    }

    [Fact]
    public void Every_turn_in_the_path_adds_mult()
    {
        var run = RunOn(["w.w..", ".....", "..w..", ".....", Spare]);
        var result = run.Play(Walk((0, 0), (2, 0), (2, 2))).Result!;

        Assert.Equal(30, result.Points);
        Assert.Equal(2, result.Mult);
        Assert.Contains(result.Events, e => e.Label == "Turn");
    }

    [Fact]
    public void Clearing_the_board_in_one_path_gives_times_five_and_coins()
    {
        var run = RunOn(["wb", ".."]);
        var coins = run.Coins;
        var result = run.Play(Walk((0, 0), (1, 0))).Result!;

        Assert.True(result.Cleared);
        Assert.Equal(10 * 3 * 5, result.Total);
        Assert.Equal(coins + 5, run.Coins);
    }

    [Fact]
    public void A_stone_placed_from_the_hand_becomes_part_of_the_path()
    {
        var run = RunOn(["w....", ".....", ".....", ".....", Spare], hand: "b");
        var black = run.Board!.Hand[0];
        var turn = new Turn([], [new Placement(black, new Cell(3, 0))], Cells((0, 0), (3, 0)));
        var (result, error) = run.Play(turn);

        Assert.Null(error);
        Assert.Equal(30, result!.Total);  // 10 points × (1 + 2)
        Assert.DoesNotContain(black, run.Board.Hand);
    }

    [Fact]
    public void Placing_needs_an_empty_point_and_a_stone_from_the_hand()
    {
        var run = RunOn(["w.w..", ".....", ".....", ".....", Spare], hand: "b");
        var black = run.Board!.Hand[0];

        Assert.NotNull(run.Play(new Turn([], [new Placement(black, new Cell(2, 0))], Cells((0, 0)))).Error);
        Assert.NotNull(run.Play(new Turn([], [new Placement(999, new Cell(1, 0))], Cells((0, 0)))).Error);
        Assert.Equal(3, run.Board.PathsLeft);
    }

    [Fact]
    public void A_lifted_stone_can_be_placed_somewhere_better()
    {
        // the black at (0,2) is out of line; lift it and put it behind the white
        var run = RunOn(["w....", ".....", "b....", ".....", Spare]);
        var black = run.Board!.Stones[new Cell(0, 2)];
        var turn = new Turn(Cells((0, 2)), [new Placement(black, new Cell(4, 0))], Cells((0, 0), (4, 0)));
        var (result, error) = run.Play(turn);

        Assert.Null(error);
        Assert.Equal(30, result!.Total);
        Assert.Equal(Run.Lifts - 1, run.Board.LiftsLeft);
    }

    [Fact]
    public void Lifts_are_limited()
    {
        var run = RunOn(["wwww.", ".....", ".....", ".....", Spare]);
        var turn = new Turn(Cells((0, 0), (1, 0), (2, 0), (3, 0)), [], Cells((4, 4)));
        Assert.Equal("No lifts left.", run.Play(turn).Error);
    }

    [Theory]
    [InlineData(new[] { 0, 0, 2, 0 })]        // over the rock
    [InlineData(new[] { 0, 2, 1, 3 })]        // diagonal
    [InlineData(new[] { 3, 2, 4, 2, 3, 2 })]  // back again
    [InlineData(new[] { 0, 2, 4, 2 })]        // past the first stone in the line
    public void Illegal_paths_are_refused_and_change_nothing(int[] xy)
    {
        var run = RunOn(["w#w..", ".....", "w..ww", ".w...", Spare]);
        var cells = Enumerable.Range(0, xy.Length / 2).Select(i => new Cell(xy[i * 2], xy[i * 2 + 1])).ToArray();

        Assert.NotNull(run.Play(new Turn([], [], cells)).Error);
        Assert.Equal(7, run.Board!.Stones.Count);
        Assert.Equal(3, run.Board.PathsLeft);
    }

    [Fact]
    public void A_snowball_grows_for_the_rest_of_the_run()
    {
        var run = RunOn(["s....", ".....", ".....", ".....", Spare]);
        var snow = run.Board!.Stones[new Cell(0, 0)];
        Assert.Equal(5, run.Play(Walk((0, 0))).Result!.Total);
        Assert.Equal(5, run.Stone(snow)!.Grow);
    }

    [Fact]
    public void A_lantern_counts_the_stones_around_it()
    {
        var run = RunOn(["lw...", "ww...", ".....", ".....", Spare]);
        var result = run.Play(Walk((0, 0))).Result!;
        Assert.Equal(15, result.Points); // three stones around it
    }

    [Fact]
    public void A_corner_stone_doubles_only_after_a_turn()
    {
        var turned = RunOn(["w.w..", ".....", "..k..", ".....", Spare]).Play(Walk((0, 0), (2, 0), (2, 2))).Result!;
        var straight = RunOn(["w.k..", ".....", ".....", ".....", Spare]).Play(Walk((0, 0), (2, 0))).Result!;

        Assert.Equal(20 * 4, turned.Total);   // mult 1 + 1 for the turn, ×2
        Assert.Equal(10, straight.Total);
    }

    [Fact]
    public void Charms_bend_the_rules()
    {
        var plain = RunOn(["wwbeg", ".....", ".....", ".....", Spare]).Play(Walk((0, 0), (1, 0), (2, 0), (3, 0))).Result!;
        var built = RunOn(["wwbeg", ".....", ".....", ".....", Spare], charms: ["heavy", "shadow", "cat"])
            .Play(Walk((0, 0), (1, 0), (2, 0), (3, 0))).Result!;

        Assert.Equal(100, plain.Total);
        Assert.Equal(40 * 7, built.Total); // 20 a white; the echo fires the black twice
    }

    [Fact]
    public void A_preview_scores_without_changing_anything()
    {
        var run = RunOn(["wb...", ".....", ".....", ".....", Spare], hand: "w");
        var coins = run.Coins;
        var turn = new Turn(Cells((4, 4)), [new Placement(run.Board!.Hand[0], new Cell(2, 0))], Cells((0, 0), (1, 0), (2, 0)));
        var (preview, _) = run.Preview(turn);

        Assert.Equal(3, run.Board.Stones.Count);
        Assert.Single(run.Board.Hand);
        Assert.Equal(Run.Lifts, run.Board.LiftsLeft);
        Assert.Equal(0, run.Board.Score);
        Assert.Equal(coins, run.Coins);
        Assert.Equal(run.Play(turn).Result!.Total, preview!.Total);
    }

    [Fact]
    public void A_new_run_deals_an_eight_by_eight_board_and_a_hand()
    {
        var run = new Run(42);
        Assert.Equal(8, run.Board!.Size);
        Assert.Equal(Run.Dealt, run.Board.Stones.Count);
        Assert.Equal(Run.HandSize, run.Board.Hand.Count);
        Assert.Equal(24, run.Bag.Count);
        Assert.Equal(24 - Run.Dealt - Run.HandSize, run.DrawPile.Count);
    }

    [Fact]
    public void After_a_path_new_stones_fill_the_gaps()
    {
        var run = new Run(7);
        var start = run.Board!.Stones.Keys.First();
        run.Play(new Turn([], [], [start]));

        Assert.Equal(2, run.Board.PathsLeft);
        Assert.Equal(Run.Dealt, run.Board.Stones.Count);
        Assert.Equal(Run.HandSize, run.Board.Hand.Count);
        Assert.Equal(24, run.Board.Stones.Count + run.Board.Hand.Count + run.DrawPile.Count);
    }

    [Fact]
    public void Running_out_of_paths_below_the_target_ends_the_run()
    {
        var run = RunOn(["w....", ".....", ".....", ".....", Spare], target: 1_000, paths: 1);
        run.Play(Walk((0, 0)));
        Assert.Equal(RunPhase.Lost, run.Phase);
    }

    [Fact]
    public void The_teahouse_gives_a_stone_sells_and_thins_the_bag()
    {
        var run = RunOn(["w....", ".....", ".....", ".....", Spare], target: 1);
        run.Play(Walk((0, 0)));
        Assert.Equal(RunPhase.Shop, run.Phase);
        Assert.Equal(3, run.Gifts.Count);
        Assert.Equal(4, run.Shop.Count);

        var bag = run.Bag.Count;
        Assert.Null(run.TakeGift(1));
        Assert.NotNull(run.TakeGift(0));                // one per visit
        Assert.Equal(bag + 1, run.Bag.Count);

        run.Coins = 100;
        var stone = run.Shop.FindIndex(o => o.Kind == "stone");
        Assert.Null(run.Buy(stone));
        Assert.Equal(bag + 2, run.Bag.Count);
        var charm = run.Shop.FindIndex(o => o.Kind == "charm");
        Assert.Null(run.Buy(charm));
        Assert.Single(run.Charms);

        Assert.Null(run.RemoveStone(run.Bag[0].Id));
        Assert.NotNull(run.RemoveStone(run.Bag[0].Id)); // one per visit
        Assert.Equal(bag + 1, run.Bag.Count);

        Assert.Null(run.Continue());
        Assert.Equal(2, run.BoardNumber);
        Assert.Equal(Run.Dealt, run.Board!.Stones.Count);
    }

    [Fact]
    public void Boards_four_and_eight_are_masters()
    {
        var run = new Run(3);
        for (var board = 1; board <= 4; board++)
        {
            Assert.Equal(board == 4, run.Board!.IsMaster);
            if (board == 4) break;
            run.Board.Score = run.Board.Target - 1;
            run.Play(new Turn([], [], [run.Board.Stones.Keys.First()]));
            Assert.Equal(RunPhase.Shop, run.Phase);
            run.Continue();
        }
    }
}
