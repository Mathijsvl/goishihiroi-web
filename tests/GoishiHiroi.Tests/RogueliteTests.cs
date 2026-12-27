using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Roguelite;

namespace GoishiHiroi.Tests;

/// <summary>道中, the battle version: place your stones, clear the board in one path, fight as you go.</summary>
public class RogueliteTests
{
    // yours in lower case, the enemy's in upper case
    private static readonly Dictionary<char, string> Kinds = new()
    {
        ['b'] = "blade", ['v'] = "venom", ['f'] = "fire", ['a'] = "armour", ['h'] = "heal",
        ['e'] = "echo", ['w'] = "whet", ['c'] = "cleanse", ['t'] = "thorn", ['$'] = "coin",
        ['l'] = "lightning", ['x'] = "bomb", ['o'] = "oil", ['q'] = "wither", ['m'] = "mirror",
        ['O'] = "oni", ['S'] = "snake", ['E'] = "ember", ['G'] = "guard", ['P'] = "priest", ['W'] = "spider", ['K'] = "kappa",
    };

    /// <summary>A board from rows, with the given health; your stones on it as if you'd placed them.</summary>
    private static Run RunOn(string[] rows, int health = 1_000, string? master = null, params string[] charms)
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
        run.UseBoard(new Board { Number = 1, Size = Math.Max(rows.Length, rows.Max(r => r.Length)), MaxHealth = health, Master = master, Layout = layout });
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

    private static int DamageToBoard(IEnumerable<StepResult> steps) =>
        steps.SelectMany(s => s.Events).Where(e => e.Kind == "damage").Sum(e => e.Amount);

    [Fact]
    public void Clearing_the_board_with_its_health_at_zero_beats_it()
    {
        var run = RunOn(["bb"], health: 10);
        var steps = Walk(run, (0, 0), (1, 0));

        Assert.Equal("won", steps[^1].Ended);
        Assert.Equal(RunPhase.Shop, run.Phase);
    }

    [Fact]
    public void Clearing_the_board_while_it_still_lives_fails_and_it_can_be_tried_again()
    {
        var run = RunOn(["bb"], health: 11);
        var steps = Walk(run, (0, 0), (1, 0));

        Assert.Equal("survived", steps[^1].Ended);
        Assert.Equal(RunPhase.Board, run.Phase);
        Assert.Null(run.Board!.Path);
        Assert.Equal(2, run.Board.Tries);
        Assert.Equal(2, run.Board.Layout.Count); // set up again as placed
    }

    [Fact]
    public void A_path_that_gets_stuck_fails()
    {
        var run = RunOn(["b.b", ".b.", "..."]);
        var steps = Walk(run, (0, 0), (2, 0));
        Assert.Equal("stuck", steps[^1].Ended);
    }

    [Fact]
    public void Enemy_stones_hit_you_and_armour_takes_it_first()
    {
        // 1 while the Oni waits, then its hit when it's picked up
        var bare = RunOn(["bO", ".."]);
        Walk(bare, (0, 0), (1, 0));
        Assert.Equal(Run.StartHealth - 1 - Catalog.EnemyPower(1).Oni, bare.Health);

        var armoured = RunOn(["aO", ".."]);
        Walk(armoured, (0, 0), (1, 0));
        Assert.Equal(Run.StartHealth, armoured.Health);
    }

    [Fact]
    public void Poison_hurts_again_on_every_stone_picked_up()
    {
        // venom: 2 at once, then a blade (5) and 2, a blade (5) and 2
        var run = RunOn(["vbb"]);
        Assert.Equal(16, DamageToBoard(Walk(run, (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void Poison_goes_past_armour_damage_does_not()
    {
        // the guard's armour takes most of the blade's 5; the poison ticks (2, 2) go straight through
        var run = RunOn(["Gvb"]);
        Assert.Equal(5 - Catalog.EnemyPower(1).Guard + 2 + 2, DamageToBoard(Walk(run, (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void Burn_grows_with_fire_in_a_row_and_dies_down_after_other_stones()
    {
        // fire: burn 4, ticks 4; fire in a row: +8 → 12, ticks 12; blade 5, burn ticks 12, then 11; blade 5, ticks 11
        var run = RunOn(["ffbb"]);
        Assert.Equal(4 + 12 + 5 + 12 + 5 + 11, DamageToBoard(Walk(run, (0, 0), (1, 0), (2, 0), (3, 0))));
    }

    [Fact]
    public void Enemy_stones_waiting_on_the_board_hit_you_every_step()
    {
        // two blades first: the Oni wait, 1 a step; then each Oni hits, and while one is left it waits for 1
        var run = RunOn(["bbOO"]);
        var oni = Catalog.EnemyPower(1).Oni;
        Walk(run, (0, 0), (1, 0), (2, 0), (3, 0));
        Assert.Equal(Run.StartHealth - 1 - 1 - (oni + 1) - oni, run.Health);
    }

    [Fact]
    public void A_stone_reached_after_a_turn_fires_twice()
    {
        // right to left along the top, then down: the last blade fires twice
        var run = RunOn(["bb", "b."]);
        var steps = Walk(run, (1, 0), (0, 0), (0, 1));
        Assert.Equal(5 + 5 + 10, DamageToBoard(steps));
        Assert.Contains(steps[^1].Events, e => e.Kind == "turn");
    }

    [Fact]
    public void The_boards_health_stops_at_zero_so_a_priest_heals_it_from_there()
    {
        var run = RunOn(["bbP"], health: 3);
        Walk(run, (0, 0));
        Assert.Equal(0, run.Board!.Path!.BoardHealth);
        var steps = Walk(run, (1, 0), (2, 0));
        Assert.Equal("survived", steps[^1].Ended);            // healed back up from 0
        Assert.Contains(steps[^1].Events, e => e.Kind == "board-heal" && e.Amount == 3);
    }

    [Fact]
    public void Lightning_doubles_for_every_lightning_before_it()
    {
        var run = RunOn(["lll"]);
        Assert.Equal(3 + 6 + 12, DamageToBoard(Walk(run, (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void A_bomb_hurts_more_with_stones_around_it()
    {
        // the bomb in the middle of a plus, picked up first: 4 around it
        var run = RunOn([".b.", "bxb", ".b."]);
        Assert.Equal(16, DamageToBoard(Walk(run, (1, 1))));
    }

    [Fact]
    public void Enemy_stones_get_stronger_further_on()
    {
        Assert.True(Catalog.EnemyPower(8).Oni > Catalog.EnemyPower(1).Oni);
        Assert.True(Run.Spec(8).Health > Run.Spec(1).Health * 10);
    }

    [Fact]
    public void Enemy_poison_hurts_you_until_cleansed()
    {
        var run = RunOn(["Scb"]);
        Walk(run, (0, 0), (1, 0), (2, 0));
        Assert.Equal(Run.StartHealth - 1, run.Health);
    }

    [Fact]
    public void An_echo_even_echoes_an_enemy()
    {
        var run = RunOn(["Oe"]);
        Walk(run, (0, 0), (1, 0));
        Assert.Equal(Run.StartHealth - 2 * Catalog.EnemyPower(1).Oni, run.Health);
    }

    [Fact]
    public void Your_health_carries_over_and_running_out_ends_the_journey()
    {
        var run = RunOn(["bO"], health: 50);
        Walk(run, (0, 0), (1, 0));        // survived: the board lives
        Assert.Equal(Run.StartHealth - 1 - Catalog.EnemyPower(1).Oni, run.Health);

        run.Health = 3;
        var steps = Walk(run, (0, 0), (1, 0));
        Assert.Equal("lost", steps[^1].Ended);
        Assert.Equal(RunPhase.Lost, run.Phase);
    }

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
        var enemy = board.Layout.Keys.First();

        Assert.NotNull(run.Place(stone, enemy));          // taken
        Assert.Null(run.Place(stone, empty));
        Assert.DoesNotContain(stone, board.Hand);
        Assert.NotNull(run.Take(enemy));                  // not yours
        Assert.Null(run.Take(empty));
        Assert.Contains(stone, board.Hand);
    }

    [Fact]
    public void A_new_journey_starts_with_a_bag_of_eight_and_a_hand_of_five_drawn_from_it()
    {
        var run = new Run(42);
        Assert.Equal(6, run.Board!.Size);
        Assert.All(run.Board.Layout.Values, p => Assert.True(p.Enemy));
        Assert.Single(run.Board.Layout);
        Assert.Equal(8, run.Bag.Count);
        Assert.Equal(Run.HandSize, run.Board.Hand.Count);
        Assert.Equal(8 - Run.HandSize, run.DrawPile.Count);
        Assert.Equal(Run.StartHealth, run.Health);
    }

    [Fact]
    public void A_redraw_swaps_the_stones_not_placed_for_new_ones()
    {
        var run = new Run(42);
        var board = run.Board!;
        var empty = Enumerable.Range(0, 36).Select(i => new Cell(i % 6, i / 6)).First(c => !board.Layout.ContainsKey(c));
        var placed = board.Hand[0];
        run.Place(placed, empty);
        var kept = board.Hand.ToList();

        Assert.Null(run.Redraw());
        Assert.Equal(Run.HandSize - 1, board.Hand.Count);        // the placed stone still counts
        Assert.Contains(board.Hand, id => !kept.Contains(id));    // the 3 in the pile come first
        Assert.Equal(Run.Redraws - 1, board.RedrawsLeft);
        Assert.Null(run.Redraw());
        Assert.NotNull(run.Redraw());                             // none left
    }

    [Fact]
    public void The_teahouse_gives_sells_rests_and_thins_the_bag()
    {
        var run = RunOn(["bb"], health: 1);
        Walk(run, (0, 0), (1, 0));
        Assert.Equal(RunPhase.Shop, run.Phase);

        // three stops to choose from, always one that sells something; nothing happens until you choose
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

        run.Health = 10;
        Assert.Null(run.Continue());
        Assert.Equal(2, run.BoardNumber);
        Assert.Equal(Run.HandSize, run.Board!.Hand.Count);
        Assert.Equal(10, run.Health); // it carries over
    }

    [Fact]
    public void The_gift_the_hot_spring_and_the_monk_are_stops_of_their_own()
    {
        Run Stop(string id)
        {
            var run = RunOn(["b"], health: 1);
            Walk(run, (0, 0));
            run.Merchants.Clear();
            run.Merchants.Add(id);
            Assert.Null(run.Visit(id));
            return run;
        }

        var gift = Stop("gift");
        Assert.Equal(3, gift.Gifts.Count);
        var bag = gift.Bag.Count;
        Assert.Null(gift.TakeGift(2));
        Assert.Equal(bag + 1, gift.Bag.Count);

        var spring = Stop("rest");
        spring.Health = 10;
        Assert.Null(spring.Buy(0));
        Assert.Equal(10 + Run.SpringHealth, spring.Health);

        var monk = Stop("monk");
        foreach (var k in new[] { "blade", "blade", "blade", "blade", "blade" }) monk.AddStone(k);
        bag = monk.Bag.Count;
        Assert.NotNull(monk.Buy(0));                 // which stone?
        Assert.Null(monk.Buy(0, monk.Bag[0].Id));
        Assert.Equal(bag - 1, monk.Bag.Count);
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
                var b = new Board { Number = board, Size = 6, MaxHealth = 1, Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } };
                for (var n = 1; n < board; n++) { run.UseBoard(b); run.Step(new Cell(0, 0)); run.Continue(); }
                run.UseBoard(new Board { Number = board, Size = 6, MaxHealth = 1, Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } });
                run.Step(new Cell(0, 0));
                count += run.Merchants.Count(m => Catalog.Merchant(m)!.From >= 2);
            }
            return count;
        }
        Assert.True(Rare(7) > Rare(2));
    }

    [Fact]
    public void Boards_four_and_eight_are_masters()
    {
        var run = new Run(3);
        for (var n = 1; n < 4; n++)
        {
            Assert.False(run.Board!.IsMaster);
            // beat it by hand: one blade of yours next to nothing else
            var board = new Board { Number = n, Size = 6, MaxHealth = 1, Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } };
            run.UseBoard(board);
            run.Step(new Cell(0, 0));
            run.Continue();
        }
        Assert.True(run.Board!.IsMaster);
    }
    [Fact]
    public void A_mirror_makes_the_next_stone_fire_twice()
    {
        Assert.Equal(10 + 5, DamageToBoard(Walk(RunOn(["mbb"]), (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void A_spider_webs_the_next_stone()
    {
        Assert.Equal(0, DamageToBoard(Walk(RunOn(["Wb"]), (0, 0), (1, 0))));
    }

    [Fact]
    public void A_kappa_washes_the_poison_off_the_board()
    {
        // venom ticks 2, the blade 5 and 2 more, then the Kappa takes the poison away
        Assert.Equal(2 + 5 + 2, DamageToBoard(Walk(RunOn(["vbK"]), (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void Oil_doubles_the_burn_and_wither_ticks_the_poison_three_times()
    {
        // fire 4, fire 8 more (12), oil doubles it to 24
        Assert.Equal(4 + 12 + 24, DamageToBoard(Walk(RunOn(["ffo"]), (0, 0), (1, 0), (2, 0))));
        // venom 2; wither ticks it 3 times, then it ticks as usual
        Assert.Equal(2 + 6 + 2, DamageToBoard(Walk(RunOn(["vq"]), (0, 0), (1, 0))));
    }

    [Fact]
    public void Thunderhead_makes_lightning_double_twice_as_fast()
    {
        Assert.Equal(3 + 6 + 12, DamageToBoard(Walk(RunOn(["lll"]), (0, 0), (1, 0), (2, 0))));
        Assert.Equal(3 + 12 + 48, DamageToBoard(Walk(RunOn(["lll"], charms: "thunderhead"), (0, 0), (1, 0), (2, 0))));
    }

    [Fact]
    public void Momentum_grows_your_damage_with_every_turn()
    {
        // the third blade comes after a turn: it fires twice, each 2 harder
        Assert.Equal(5 + 5 + 7 * 2, DamageToBoard(Walk(RunOn(["bb", " b"], charms: "momentum"), (0, 0), (1, 0), (1, 1))));
    }

    [Fact]
    public void Smoke_turns_the_burn_on_the_board_into_poison()
    {
        // burn 4 ticks and poisons for 1; then the blade 5, poison 1, burn 4
        Assert.Equal(4 + 5 + 1 + 4, DamageToBoard(Walk(RunOn(["fb"], charms: "smoke"), (0, 0), (1, 0))));
    }

    [Fact]
    public void Regrowth_heals_before_the_stone_fires_so_the_last_stone_can_win()
    {
        var steps = Walk(RunOn(["bb"], health: 7, master: "regrowth"), (0, 0), (1, 0));
        Assert.Equal("won", steps[^1].Ended);
    }

    [Fact]
    public void Rising_tide_gives_the_board_armour_every_step()
    {
        // the second blade: 3 of its 5 go into the armour
        Assert.Equal(5 + 2, DamageToBoard(Walk(RunOn(["bb"], master: "tide"), (0, 0), (1, 0))));
    }

    [Fact]
    public void A_failed_path_always_leaves_a_redraw()
    {
        var run = RunOn(["b"], health: 100);
        Assert.Equal(0, run.Board!.RedrawsLeft);
        Assert.Equal("survived", Walk(run, (0, 0))[^1].Ended);
        Assert.Equal(1, run.Board!.RedrawsLeft);
    }

    [Fact]
    public void Early_boards_only_bring_a_few_kinds_of_enemy()
    {
        Assert.Equal(["oni"], Catalog.EnemiesOn(1));
        Assert.All(Catalog.EnemiesOn(2), e => Assert.Contains(e, Catalog.Enemies));
        Assert.Equal(Catalog.Enemies.Count, Catalog.EnemiesOn(8).Count);
    }

    [Fact]
    public void A_shiny_stone_fires_once_more_and_a_gold_one_pays()
    {
        var run = RunOn(["bb"]);
        run.Bag[^2].Edition = "shiny";
        run.Bag[^1].Edition = "gold";
        var steps = Walk(run, (0, 0), (1, 0));
        Assert.Equal(10 + 5, DamageToBoard(steps));
        Assert.Equal(1, steps.SelectMany(s => s.Events).Where(e => e.Kind == "coins").Sum(e => e.Amount));
    }

    [Fact]
    public void The_polisher_makes_one_of_your_stones_shine()
    {
        var run = RunOn(["bb"], health: 1);
        Walk(run, (0, 0), (1, 0));
        run.Merchants.Clear();
        run.Merchants.Add("polisher");
        Assert.Null(run.Visit("polisher"));
        run.Coins = 20;
        var stone = run.Bag[0];
        Assert.NotNull(run.Buy(0));               // which stone?
        Assert.Null(run.Buy(0, stone.Id));
        Assert.Equal("shiny", stone.Edition);
        Assert.NotNull(run.Buy(1, run.Bag[1].Id)); // one stone per visit
    }

    [Fact]
    public void The_fortune_teller_trades_health_for_a_shiny_rare_stone()
    {
        var run = RunOn(["b"], health: 1);
        Walk(run, (0, 0));
        run.Merchants.Clear();
        run.Merchants.Add("fortune");
        run.Visit("fortune");
        var (health, bag) = (run.Health, run.Bag.Count);
        Assert.Null(run.Buy(run.Shop.FindIndex(o => o.Id == "blood")));
        Assert.Equal(health - 10, run.Health);
        Assert.Equal(bag + 1, run.Bag.Count);
        Assert.Equal("shiny", run.Bag[^1].Edition);
        Assert.NotEqual(Rarity.Common, Catalog.Stone(run.Bag[^1].Kind)!.Rarity);
    }

    [Fact]
    public void Each_traveller_starts_with_a_bag_of_their_own()
    {
        var herbalist = new Run(5, "herbalist");
        Assert.Equal(3, herbalist.Bag.Count(b => b.Kind == "venom"));
        var trickster = new Run(5, "trickster");
        Assert.Contains("pockets", trickster.Charms);
        Assert.Equal(Run.HandSize + 1, trickster.HandSizeNow);
    }

    [Fact]
    public void Heat_makes_boards_tougher_and_enemies_hit_harder()
    {
        var cool = new Run(9);
        var hot = new Run(9, heat: 2);
        Assert.True(hot.Board!.MaxHealth > cool.Board!.MaxHealth);
        Assert.Equal(cool.EnemyLevel + 2, hot.EnemyLevel);
    }

    [Fact]
    public void Records_unlock_travellers_and_heat()
    {
        var records = new Records();
        Assert.False(records.Unlocked("herbalist"));
        var run = RunOn(["b"], health: 1);
        Walk(run, (0, 0));
        records.Note(run);                   // on to board 2 is not yet board 3
        for (var n = 2; n <= Run.Boards; n++)
        {
            run.Continue();
            run.UseBoard(new Board { Number = n, Size = 6, MaxHealth = 1, Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } });
            run.Step(new Cell(0, 0));
            records.Note(run);
        }
        Assert.Equal(RunPhase.Won, run.Phase);
        Assert.True(records.Unlocked("herbalist") && records.Unlocked("firewalker") && records.Unlocked("trickster"));
        Assert.Equal(1, records.HeatUnlocked);
        records.Note(run);                   // counted once
        Assert.Equal(1, records.Journeys);
    }

    [Fact]
    public void A_master_leaves_a_charm_to_choose_free()
    {
        var run = RunOn(["b"], health: 1, master: "iron");
        run.Board!.Path = null;
        var board = new Board { Number = 4, Size = 6, MaxHealth = 1, Master = "swarm", Layout = new() { [new Cell(0, 0)] = new Piece("blade", run.Bag[0].Id) } };
        run.UseBoard(board);
        run.Step(new Cell(0, 0));
        Assert.Equal(3, run.Relics.Count);
        Assert.Null(run.TakeRelic(1));
        Assert.Contains(run.Relics[1], run.Charms);
        Assert.NotNull(run.TakeRelic(0)); // just one
    }

    [Fact]
    public void The_shrine_and_the_wanderer_offer_trades()
    {
        var run = RunOn(["b"], health: 1);
        Walk(run, (0, 0));
        run.Merchants.Clear();
        run.Merchants.Add("shrine");
        run.Visit("shrine");
        run.Coins = 10;
        var most = run.MaxHealth;
        Assert.Null(run.Buy(run.Shop.FindIndex(o => o.Id == "offering")));
        Assert.Equal(most + 8, run.MaxHealth);
        Assert.Null(run.Buy(run.Shop.FindIndex(o => o.Id == "pray")));
        Assert.Contains(run.Bag, s => s.Edition == "shiny");
        Assert.NotNull(run.LastDeal);
    }

    [Fact]
    public void A_preview_tells_what_a_step_would_do_and_changes_nothing()
    {
        var run = RunOn(["bO"], health: 1000);
        var before = run.Health;
        var (steps, health, error) = run.Preview([], [new Cell(0, 0), new Cell(1, 0)]);
        Assert.Null(error);
        Assert.Equal(2, steps.Count);
        Assert.Equal(before, run.Health);
        Assert.Null(run.Board!.Path);

        var real = Walk(run, (0, 0), (1, 0));
        Assert.Equal(health, run.Health);
        Assert.Equal(DamageToBoard(steps), DamageToBoard(real));
    }

    [Fact]
    public void Every_new_try_makes_the_enemies_angrier()
    {
        var run = RunOn(["bO"], health: 1000);
        var first = run.EnemyLevelNow;
        Walk(run, (0, 0), (1, 0));            // survived: the board lives
        Assert.Equal(first + 1, run.EnemyLevelNow);
    }

    [Fact]
    public void Records_survive_being_written_down_and_read_back()
    {
        var records = new Records { Journeys = 3, Wins = 1, BestBoard = 9, HeatUnlocked = 1 };
        records.History.Add(new JourneyEntry("herbalist", 1, 6, false));
        var back = System.Text.Json.JsonSerializer.Deserialize<Records>(System.Text.Json.JsonSerializer.Serialize(records))!;
        Assert.Equal(3, back.Journeys);
        Assert.Equal(1, back.HeatUnlocked);
        Assert.True(back.Unlocked("trickster"));
        Assert.Equal("herbalist", Assert.Single(back.History).Traveller);
    }
}
