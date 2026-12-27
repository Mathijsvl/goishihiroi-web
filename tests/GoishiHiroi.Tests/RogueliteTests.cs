using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Roguelite;

namespace GoishiHiroi.Tests;

/// <summary>道中: place your stones, walk one path, score chips × mult like a hand in Balatro.</summary>
public class RogueliteTests
{
    // yours in lower case, the board's own in upper case
    private static readonly Dictionary<char, string> Kinds = new()
    {
        ['b'] = "blade", ['w'] = "whet", ['t'] = "thorn", ['x'] = "bomb", ['a'] = "armour",
        ['h'] = "bloom", ['c'] = "spring", ['l'] = "lightning", ['v'] = "venom", ['q'] = "wither",
        ['f'] = "fire", ['o'] = "oil", ['r'] = "sprout", ['g'] = "gather", ['d'] = "drum",
        ['e'] = "echo", ['m'] = "mirror", ['$'] = "coin",
        ['P'] = "pebble", ['O'] = "oni", ['S'] = "snake", ['E'] = "ember", ['W'] = "spider", ['K'] = "kappa",
    };

    /// <summary>A board from rows, with the given target; your stones on it as if you'd placed them.</summary>
    private static Run RunOn(string[] rows, long target = 1_000_000, string? master = null, int walks = 3, params string[] charms)
    {
        var run = new Run(1);
        run.Charms.AddRange(charms);
        var layout = new Dictionary<Cell, Piece>();
        for (var y = 0; y < rows.Length; y++)
            for (var x = 0; x < rows[y].Length; x++)
            {
                if (!Kinds.TryGetValue(rows[y][x], out var kind)) continue;
                layout[new Cell(x, y)] = char.IsUpper(rows[y][x]) ? new Piece(kind) : new Piece(kind, run.AddStone(kind).Id);
            }
        run.UseBoard(new Board
        {
            Number = 1, Size = Math.Max(rows.Length, rows.Max(r => r.Length)), Target = target, Master = master, Layout = layout, WalksLeft = walks,
        });
        return run;
    }

    /// <summary>Walks the path; returns every step's result (the last one says how it ended).</summary>
    private static List<StepResult> Walk(Run run, params (int x, int y)[] cells)
    {
        var results = new List<StepResult>();
        foreach (var (x, y) in cells)
        {
            var (result, error) = run.Step(new Cell(x, y));
            Assert.Null(error);
            results.Add(result!);
        }
        return results;
    }

    private static long Score(Run run, params (int x, int y)[] cells) => Walk(run, cells)[^1].Score;

    // ---------------------------------------------------------------- scoring

    [Fact]
    public void A_walk_scores_chips_times_mult_and_a_clean_path_doubles_it()
    {
        var steps = Walk(RunOn(["bb"]), (0, 0), (1, 0));
        Assert.Equal("cleared", steps[^1].Ended);
        Assert.Equal(20, steps[^1].Chips);
        Assert.Equal(2, steps[^1].Mult);       // 1, ×2 for the clean path
        Assert.Equal(40, steps[^1].Score);
    }

    [Fact]
    public void Reaching_the_target_beats_the_board()
    {
        var run = RunOn(["bb"], target: 40);
        var steps = Walk(run, (0, 0), (1, 0));
        Assert.Equal("won", steps[^1].Outcome);
        Assert.Equal(RunPhase.Shop, run.Phase);
    }

    [Fact]
    public void Missing_the_target_leaves_another_walk_and_a_new_hand()
    {
        var run = RunOn(["bb"], target: 100);
        var steps = Walk(run, (0, 0), (1, 0));
        Assert.Equal("next", steps[^1].Outcome);
        Assert.Equal(40, run.Board!.Total);
        Assert.Equal(2, run.Board.WalksLeft);
        Assert.DoesNotContain(run.Board.Layout.Values, p => p.Yours);   // walked stones went to the discards
        Assert.Equal(run.HandSizeNow, run.Board.Hand.Count);
        Assert.Null(run.Board.Path);
    }

    [Fact]
    public void Running_out_of_walks_ends_the_journey()
    {
        var run = RunOn(["bb"], target: 1000, walks: 1);
        Assert.Equal("lost", Walk(run, (0, 0), (1, 0))[^1].Outcome);
        Assert.Equal(RunPhase.Lost, run.Phase);
    }

    [Fact]
    public void A_stuck_path_still_scores_but_isnt_clean()
    {
        var steps = Walk(RunOn(["b.", ".b"]), (0, 0));
        Assert.Equal("stuck", steps[^1].Ended);
        Assert.Equal(10, steps[^1].Score);
    }

    [Fact]
    public void You_can_stop_a_walk_and_score_what_you_have()
    {
        var run = RunOn(["bbb"]);
        Walk(run, (0, 0), (1, 0));
        var (result, error) = run.StopWalk();
        Assert.Null(error);
        Assert.Equal(20, result!.Score);
        Assert.Equal(20, run.Board!.Total);
    }

    [Fact]
    public void A_stone_reached_after_a_turn_fires_twice()
    {
        // right along the top, then down: the last blade fires twice
        Assert.Equal((10 + 10 + 20) * 2, Score(RunOn(["bb", ".b"]), (0, 0), (1, 0), (1, 1)));
    }

    [Fact]
    public void Bloom_adds_mult_and_spring_multiplies_it()
    {
        Assert.Equal(10 * (1 + 3) * 2, Score(RunOn(["bh"]), (0, 0), (1, 0)));
        Assert.Equal(10 * 4 * 1.5 * 2, Score(RunOn(["bhc"]), (0, 0), (1, 0), (2, 0)));
    }

    [Fact]
    public void Poison_adds_to_mult_after_every_stone()
    {
        // venom: poison 1, then every stone adds 1 mult: 1+1+1+1 = 4, ×2 clean
        Assert.Equal(20 * 4 * 2, Score(RunOn(["vbb"]), (0, 0), (1, 0), (2, 0)));
        // wither adds the poison 3 more times
        Assert.Equal(10 * (1 + 1 + 3 + 1 + 1) * 2, Score(RunOn(["vqb"]), (0, 0), (1, 0), (2, 0)));
    }

    [Fact]
    public void Burn_adds_to_chips_grows_with_fire_in_a_row_and_dies_down()
    {
        // fire: burn 5 (5 chips); blade 10 and burn 5, then it dies down to 4; blade 10 and 4
        Assert.Equal((5 + 15 + 14) * 2, Score(RunOn(["fbb"]), (0, 0), (1, 0), (2, 0)));
        // fire in a row: 5, then 10 more (15); oil doubles it to 30
        Assert.Equal((5 + 15 + 30) * 2, Score(RunOn(["ffo"]), (0, 0), (1, 0), (2, 0)));
    }

    [Fact]
    public void Lightning_doubles_for_every_lightning_before_it()
    {
        Assert.Equal((1 + 2 + 4 + 8) * 2, Walk(RunOn(["lll"]), (0, 0), (1, 0), (2, 0))[^1].Mult);
        Assert.Equal((1 + 2 + 8 + 32) * 2, Walk(RunOn(["lll"], charms: "thunderhead"), (0, 0), (1, 0), (2, 0))[^1].Mult);
    }

    [Fact]
    public void Pebbles_give_chips_and_the_garden_makes_them_better()
    {
        Assert.Equal(10 * 2, Score(RunOn(["PP"]), (0, 0), (1, 0)));
        Assert.Equal(30 * 2, Score(RunOn(["PP"], charms: "garden"), (0, 0), (1, 0)));
        Assert.Equal(0, Score(RunOn(["PP"], master: "iron"), (0, 0), (1, 0)));
        // the gatherer counts the pebbles before it
        Assert.Equal((5 + 5 + 16) * 2, Score(RunOn(["PPg"]), (0, 0), (1, 0), (2, 0)));
    }

    [Fact]
    public void Trouble_stones_take_away_but_armour_stops_one()
    {
        var oni = Catalog.TroublePower(1).Oni;
        Assert.Equal(Math.Max(0, 10 - oni) * 2, Score(RunOn(["bO"]), (0, 0), (1, 0)));
        Assert.Equal(5 * 2, Score(RunOn(["aO"]), (0, 0), (1, 0)));
        // thorny skin turns trouble into mult
        Assert.Equal(10 * (1 + 3) * 2, Score(RunOn(["bO"], charms: "thorns"), (0, 0), (1, 0)));
        // a spider webs the next stone
        Assert.Equal(0, Score(RunOn(["Wb"]), (0, 0), (1, 0)));
        // a kappa washes the poison away
        // (venom ticks twice, then the kappa takes the poison: no more ticks)
        Assert.Equal(20 * (1 + 1 + 1) * 2, Score(RunOn(["vbKb"]), (0, 0), (1, 0), (2, 0), (3, 0)));
    }

    [Fact]
    public void A_mirror_doubles_the_next_stone_and_an_echo_repeats_the_last()
    {
        Assert.Equal((20 + 10) * 2, Score(RunOn(["mbb"]), (0, 0), (1, 0), (2, 0)));
        Assert.Equal(20 * 2, Score(RunOn(["be"]), (0, 0), (1, 0)));
    }

    [Fact]
    public void Drums_and_momentum_reward_turns()
    {
        // the drum comes after a turn: it fires twice, +2 mult for the one turn each time
        Assert.Equal(20 * (1 + 4) * 2, Score(RunOn(["bb", ".d"]), (0, 0), (1, 0), (1, 1)));
        Assert.Equal(40 * (1 + 2) * 2, Score(RunOn(["bb", ".b"], charms: "momentum"), (0, 0), (1, 0), (1, 1)));
    }

    [Fact]
    public void A_sprout_grows_every_time_it_fires_for_the_whole_journey()
    {
        var run = RunOn(["rb"]);
        Assert.Equal(10 * 2 * 2, Score(run, (0, 0), (1, 0)));
        Assert.Equal(1, run.Bag.Single(s => s.Kind == "sprout").Growth);
    }

    [Fact]
    public void The_temple_levels_make_a_kind_of_stone_better_for_good()
    {
        var run = RunOn(["bb"]);
        run.Levels["blade"] = 1;
        Assert.Equal(32 * 2, Score(run, (0, 0), (1, 0)));
    }

    [Fact]
    public void A_shiny_stone_fires_once_more_and_a_gold_one_pays()
    {
        var run = RunOn(["bb"], target: 1);
        run.Bag[^2].Edition = "shiny";
        run.Bag[^1].Edition = "gold";
        var steps = Walk(run, (0, 0), (1, 0));
        Assert.Equal(30 * 2, steps[^1].Score);
        Assert.Contains(steps.SelectMany(s => s.Events), e => e.Kind == "coins" && e.Label == "Gold");
    }

    [Fact]
    public void Some_charms_multiply_the_whole_walk()
    {
        // the great drum: ×2 with 4 turns or more
        var zigzag = new[] { "bb...", ".bb..", "..bb.", "...b." };
        var cells = new[] { (0, 0), (1, 0), (1, 1), (2, 1), (2, 2), (3, 2), (3, 3) };
        var plain = Score(RunOn(zigzag), cells);
        Assert.Equal(plain * 2, Score(RunOn(zigzag, charms: "taiko"), cells));
        // the hourglass: ×2 on the second walk
        var run = RunOn(["bb"], charms: "hourglass");
        Assert.Equal(40, Score(run, (0, 0), (1, 0)));
        run.Board!.Layout[new Cell(0, 0)] = new Piece("blade", run.AddStone("blade").Id);
        run.Board.Layout[new Cell(1, 0)] = new Piece("blade", run.AddStone("blade").Id);
        Assert.Equal(80, Score(run, (0, 0), (1, 0)));
    }

    [Fact]
    public void A_preview_tells_what_steps_would_do_and_changes_nothing()
    {
        var run = RunOn(["rb"]);
        var (steps, error) = run.Preview([], [new Cell(0, 0), new Cell(1, 0)]);
        Assert.Null(error);
        Assert.Equal(2, steps.Count);
        Assert.Null(run.Board!.Path);
        Assert.Equal(0, run.Bag.Single(s => s.Kind == "sprout").Growth);
        Assert.Equal(steps[^1].Score, Score(run, (0, 0), (1, 0)));
    }

    // ---------------------------------------------------------------- walking and placing

    [Fact]
    public void You_can_only_go_up_down_left_or_right_and_never_back()
    {
        var run = RunOn(["b.b", ".b.", "b.b"]);
        Assert.Null(run.Step(new Cell(0, 0)).Error);
        Assert.NotNull(run.Step(new Cell(1, 1)).Error); // diagonal
        Assert.Null(run.Step(new Cell(2, 0)).Error);
        Assert.NotNull(run.Step(new Cell(0, 0)).Error); // picked up already
    }

    [Fact]
    public void You_place_your_own_stones_and_can_take_them_back()
    {
        var run = new Run(5);
        var board = run.Board!;
        var stone = board.Hand[0];
        var empty = Enumerable.Range(0, 36).Select(i => new Cell(i % 6, i / 6)).First(c => !board.Layout.ContainsKey(c));
        var theirs = board.Layout.Keys.First();

        Assert.NotNull(run.Place(stone, theirs));         // taken
        Assert.Null(run.Place(stone, empty));
        Assert.DoesNotContain(stone, board.Hand);
        Assert.NotNull(run.Take(theirs));                 // not yours
        Assert.Null(run.Take(empty));
        Assert.Contains(stone, board.Hand);
    }

    [Fact]
    public void A_new_journey_starts_with_pebbles_a_target_and_a_hand_of_five()
    {
        var run = new Run(42);
        Assert.Equal(6, run.Board!.Size);
        Assert.All(run.Board.Layout.Values, p => Assert.Equal("pebble", p.Kind)); // no trouble on the first board
        Assert.Equal(Run.Spec(1).Target, run.Board.Target);
        Assert.Equal(Run.Walks, run.Board.WalksLeft);
        Assert.Equal(8, run.Bag.Count);
        Assert.Equal(Run.HandSize, run.Board.Hand.Count);
    }

    [Fact]
    public void A_redraw_swaps_the_stones_not_placed_for_new_ones()
    {
        var run = new Run(42);
        var board = run.Board!;
        var empty = Enumerable.Range(0, 36).Select(i => new Cell(i % 6, i / 6)).First(c => !board.Layout.ContainsKey(c));
        run.Place(board.Hand[0], empty);
        var kept = board.Hand.ToList();

        Assert.Null(run.Redraw());
        Assert.Equal(Run.HandSize - 1, board.Hand.Count);        // the placed stone still counts
        Assert.Contains(board.Hand, id => !kept.Contains(id));
        Assert.Equal(Run.Redraws - 1, board.RedrawsLeft);
        Assert.Null(run.Redraw());
        Assert.NotNull(run.Redraw());                             // none left
    }

    /// <summary>Beats the board in front of the run with one blade of its own.</summary>
    private static void BeatBoard(Run run, int number, string? master = null)
    {
        run.UseBoard(new Board { Number = number, Size = 6, Target = 1, Master = master, Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } });
        run.Step(new Cell(0, 0));
    }

    [Fact]
    public void Boards_four_and_eight_are_masters()
    {
        var run = new Run(3);
        for (var n = 1; n < 4; n++)
        {
            Assert.False(run.Board!.IsMaster);
            BeatBoard(run, n);
            run.Continue();
        }
        Assert.True(run.Board!.IsMaster);
    }

    [Fact]
    public void Trouble_comes_later_and_hurts_more_further_on()
    {
        Assert.Equal(["oni"], Catalog.TroubleOn(1));
        Assert.Equal(Catalog.Trouble.Count, Catalog.TroubleOn(8).Count);
        Assert.True(Catalog.TroublePower(8).Oni > Catalog.TroublePower(1).Oni);
    }

    // ---------------------------------------------------------------- the teahouse

    private static Run AtStop(string id)
    {
        var run = RunOn(["b"], target: 1);
        Walk(run, (0, 0));
        run.Merchants.Clear();
        run.Merchants.Add(id);
        Assert.Null(run.Visit(id));
        return run;
    }

    [Fact]
    public void The_teahouse_offers_three_stops_and_you_choose_one()
    {
        var run = RunOn(["bb"], target: 1);
        Walk(run, (0, 0), (1, 0));
        Assert.Equal(RunPhase.Shop, run.Phase);
        Assert.Equal(3, run.Merchants.Count);
        Assert.Contains(run.Merchants, Catalog.Sells);
        Assert.Empty(run.Shop);
        Assert.NotNull(run.TakeGift(0));

        var seller = run.Merchants.First(Catalog.Sells);
        Assert.Null(run.Visit(seller));
        Assert.NotNull(run.Visit(run.Merchants.First(m => m != seller))); // one stop per board
        run.Coins = 100;
        var bag = run.Bag.Count;
        while (!run.Shop.Any(o => o.Kind == "stone")) run.Reroll();
        Assert.Null(run.Buy(run.Shop.FindIndex(o => o.Kind == "stone")));
        Assert.Equal(bag + 1, run.Bag.Count);

        Assert.Null(run.Continue());
        Assert.Equal(2, run.BoardNumber);
        Assert.Equal(Run.HandSize, run.Board!.Hand.Count);
    }

    [Fact]
    public void The_gift_the_temple_and_the_monk()
    {
        var gift = AtStop("gift");
        Assert.Equal(3, gift.Gifts.Count);
        var bag = gift.Bag.Count;
        Assert.Null(gift.TakeGift(2));
        Assert.Equal(bag + 1, gift.Bag.Count);

        var temple = AtStop("temple");
        Assert.NotEmpty(temple.Shop);
        var kind = temple.Shop[0].Id;
        Assert.Null(temple.Buy(0));
        Assert.Equal(1, temple.Levels[kind]);
        Assert.All(temple.Shop, o => Assert.True(o.Sold));   // one level per visit

        var monk = AtStop("monk");
        foreach (var k in new[] { "blade", "blade", "blade", "blade", "blade" }) monk.AddStone(k);
        bag = monk.Bag.Count;
        Assert.NotNull(monk.Buy(0));                 // which stone?
        Assert.Null(monk.Buy(0, monk.Bag[0].Id));
        Assert.Equal(bag - 1, monk.Bag.Count);
    }

    [Fact]
    public void The_polisher_makes_one_of_your_stones_shine()
    {
        var run = AtStop("polisher");
        run.Coins = 20;
        var stone = run.Bag[0];
        var shiny = run.Shop.FindIndex(o => o.Id == "shiny");
        Assert.NotNull(run.Buy(shiny));               // which stone?
        Assert.Null(run.Buy(shiny, stone.Id));
        Assert.Equal("shiny", stone.Edition);
        Assert.NotNull(run.Buy(run.Shop.FindIndex(o => o.Id == "gold"), run.Bag[1].Id)); // one stone per visit
    }

    [Fact]
    public void Deals_trade_one_thing_for_another()
    {
        var fortune = AtStop("fortune");
        var bag = fortune.Bag.Count;
        Assert.Null(fortune.Buy(fortune.Shop.FindIndex(o => o.Id == "blood")));
        Assert.Equal(bag + 1, fortune.Bag.Count);
        Assert.Equal("shiny", fortune.Bag[^1].Edition);
        Assert.NotEqual(Rarity.Common, Catalog.Stone(fortune.Bag[^1].Kind)!.Rarity);
        fortune.Continue();
        Assert.Equal(Run.Walks - 1, fortune.Board!.WalksLeft);   // the price: one walk fewer

        var shrine = AtStop("shrine");
        shrine.Coins = 20;
        Assert.Null(shrine.Buy(shrine.Shop.FindIndex(o => o.Id == "offering")));
        shrine.Continue();
        Assert.Equal(Run.Redraws + 1, shrine.Board!.RedrawsLeft);
    }

    [Fact]
    public void A_master_leaves_a_charm_to_choose_free()
    {
        var run = new Run(7);
        BeatBoard(run, 4, master: "swarm");
        Assert.Equal(3, run.Relics.Count);
        Assert.Null(run.TakeRelic(1));
        Assert.Contains(run.Relics[1], run.Charms);
        Assert.NotNull(run.TakeRelic(0)); // just one
    }

    [Fact]
    public void Rarer_stops_come_more_often_further_along_the_road()
    {
        int Rare(int board)
        {
            var count = 0;
            for (var seed = 0; seed < 300; seed++)
            {
                var run = new Run(seed);
                for (var n = 1; n < board; n++) { BeatBoard(run, n); run.Continue(); }
                BeatBoard(run, board);
                count += run.Merchants.Count(m => Catalog.Merchant(m)!.From >= 2);
            }
            return count;
        }
        Assert.True(Rare(7) > Rare(2));
    }

    // ---------------------------------------------------------------- travellers, heat, records

    [Fact]
    public void Each_traveller_starts_with_a_bag_of_their_own()
    {
        Assert.Equal(3, new Run(5, "herbalist").Bag.Count(b => b.Kind == "venom"));
        var trickster = new Run(5, "trickster");
        Assert.Contains("pockets", trickster.Charms);
        Assert.Equal(Run.HandSize + 1, trickster.HandSizeNow);
    }

    [Fact]
    public void Heat_raises_the_targets_and_the_trouble()
    {
        var cool = new Run(9);
        var hot = new Run(9, heat: 2);
        Assert.True(hot.Board!.Target > cool.Board!.Target);
        Assert.Equal(cool.TroubleLevel + 2, hot.TroubleLevel);
    }

    [Fact]
    public void Records_unlock_travellers_and_heat()
    {
        var records = new Records();
        Assert.False(records.Unlocked("herbalist"));
        var run = new Run(11);
        for (var n = 1; n <= Run.Boards; n++)
        {
            BeatBoard(run, n);
            records.Note(run);
            if (n < Run.Boards) run.Continue();
        }
        Assert.Equal(RunPhase.Won, run.Phase);
        Assert.True(records.Unlocked("herbalist") && records.Unlocked("firewalker") && records.Unlocked("trickster"));
        Assert.Equal(1, records.HeatUnlocked);
        records.Note(run);                   // counted once
        Assert.Equal(1, records.Journeys);
    }

    [Fact]
    public void Records_survive_being_written_down_and_read_back()
    {
        var records = new Records { Journeys = 3, Wins = 1, BestBoard = 9, HeatUnlocked = 1 };
        records.History.Add(new JourneyEntry("herbalist", 1, 6, false));
        var back = System.Text.Json.JsonSerializer.Deserialize<Records>(System.Text.Json.JsonSerializer.Serialize(records))!;
        Assert.Equal(3, back.Journeys);
        Assert.True(back.Unlocked("trickster"));
        Assert.Equal("herbalist", Assert.Single(back.History).Traveller);
    }
}
