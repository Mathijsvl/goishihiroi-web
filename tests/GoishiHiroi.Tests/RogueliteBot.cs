using System.Text;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Roguelite;

namespace GoishiHiroi.Tests;

/// <summary>
/// A bot that plays whole runs of 道中, for balancing. It finds paths through the enemies with room
/// for its own stones, tries orders for the stones in its hand, and shops by a simple taste.
/// Off in the normal test run: set GOISHI_SIM to the number of runs (and GOISHI_SIM_OUT to a file).
/// </summary>
public class RogueliteBot
{
    [Fact]
    public void Simulate()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("GOISHI_SIM"), out var runs)) return;
        var report = Play(runs);
        var file = Environment.GetEnvironmentVariable("GOISHI_SIM_OUT");
        if (file is not null) File.WriteAllText(file, report);
    }

    private sealed class Stats
    {
        public int Reached, Won, HealthIn, HealthOut, Tries, BestHit, Died, NoPlan;
        public long Damage;
    }

    public static string Play(int runs)
    {
        var stats = Enumerable.Range(0, Run.Boards + 1).Select(_ => new Stats()).ToArray();
        var wins = 0;
        var charmsOfWinners = new Dictionary<string, int>();
        var biggest = 0;
        var masters = new Dictionary<string, (int, int)>();
        for (var seed = 1; seed <= runs; seed++)
        {
            var run = new Run(seed * 7919);
            var random = new Random(seed);
            while (run.Phase is RunPhase.Board or RunPhase.Shop)
            {
                if (run.Phase == RunPhase.Shop) { Shop(run, random); run.Continue(); continue; }
                var s = stats[run.BoardNumber];
                s.Reached++;
                s.HealthIn += run.Health;
                var number = run.BoardNumber;
                var master = run.Board!.Master;
                var (won, damage) = PlayBoard(run, random);
                s.Damage += damage;
                s.BestHit = Math.Max(s.BestHit, damage);
                biggest = Math.Max(biggest, damage);
                if (won) { s.Won++; s.HealthOut += run.Health; s.Tries += run.Phase == RunPhase.Won ? 1 : 1; }
                if (master is not null) { var m = masters.GetValueOrDefault(master); masters[master] = (m.Item1 + 1, m.Item2 + (won ? 1 : 0)); }
                if (won) { }
                else { if (run.Phase == RunPhase.Lost) s.Died++; else if (damage == 0) s.NoPlan++; break; }
                if (run.Phase == RunPhase.Won) { wins++; foreach (var c in run.Charms) charmsOfWinners[c] = charmsOfWinners.GetValueOrDefault(c) + 1; }
                _ = number;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"{runs} runs, {wins} won ({100.0 * wins / runs:0}%), biggest path damage {biggest}");
        sb.AppendLine("board  hp  reached  won%  hpIn  hpOut  avgDmg  bestDmg  died  noPlan");
        for (var b = 1; b <= Run.Boards; b++)
        {
            var s = stats[b];
            if (s.Reached == 0) continue;
            sb.AppendLine($"{b,5} {Run.Spec(b).Health,4} {s.Reached,7} {100.0 * s.Won / s.Reached,5:0} {(double)s.HealthIn / s.Reached,5:0} {(s.Won == 0 ? 0 : (double)s.HealthOut / s.Won),6:0} {(double)s.Damage / s.Reached,7:0} {s.BestHit,8} {s.Died,5} {s.NoPlan,6}");
        }
        sb.AppendLine("charms of winners: " + string.Join(", ", charmsOfWinners.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        sb.AppendLine("masters (fought, won): " + string.Join(", ", masters.Select(kv => $"{kv.Key} {kv.Value.Item1}/{kv.Value.Item2}")));
        sb.AppendLine("hurt per board reached: " + string.Join(", ", Hurts.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {(double)kv.Value / stats[int.Parse(kv.Key[1..kv.Key.IndexOf(' ')])].Reached:0.0}")));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ a board

    /// <summary>Plays the board until it's won or hopeless. Returns whether it was won and the most damage dealt.</summary>
    private static (bool Won, int Damage) PlayBoard(Run run, Random random)
    {
        var bestDamage = 0;
        while (true)
        {
            var board = run.Board!;
            var (plan, order, won, damage) = BestPlan(run, random);
            bestDamage = Math.Max(bestDamage, damage);
            if (won)
            {
                Execute(run, plan!, order!);
                return (run.Phase is RunPhase.Shop or RunPhase.Won, bestDamage);
            }
            if (board.RedrawsLeft > 0 && run.Redraw() is null) continue;
            // no win in sight: walk the best try for real (it hurts), which gives one more redraw
            if (plan is null || board.Tries >= 5) return (false, bestDamage);
            Execute(run, plan, order!);
            if (run.Phase != RunPhase.Board) return (run.Phase is RunPhase.Shop or RunPhase.Won, bestDamage);
            foreach (var c in board.Layout.Where(kv => kv.Value.Yours).Select(kv => kv.Key).ToList()) run.Take(c);
            if (run.Redraw() is not null) return (false, bestDamage);
        }
    }

    private static void Execute(Run run, Plan plan, List<int> order)
    {
        var o = 0;
        for (var i = 0; i < plan.Cells.Count; i++)
            if (plan.Own[i]) run.Place(order[o++], plan.Cells[i]);
        foreach (var c in plan.Cells)
        {
            var number = run.BoardNumber;
            var (result, _) = run.Step(c);
            foreach (var e in result?.Events ?? [])
                if (e.Kind == "hurt")
                {
                    var why = e.Label is null || char.IsDigit(e.Label[0]) ? "hit" : e.Label.Contains("waiting") ? "waiting" : e.Label.Split(',')[0];
                    var key = $"b{number} {why}";
                    lock (Hurts) Hurts[key] = Hurts.GetValueOrDefault(key) + e.Amount;
                }
            if (result?.Ended is not null) break;
        }
        if (run.Board?.Path is not null) run.GiveUp();
    }

    private static readonly int Effort = int.TryParse(Environment.GetEnvironmentVariable("GOISHI_EFFORT"), out var e) ? e : 8;

    private static readonly Dictionary<string, int> Hurts = [];

    private sealed record Plan(List<Cell> Cells, List<bool> Own);

    private static (Plan? Plan, List<int>? Order, bool Won, int Damage) BestPlan(Run run, Random random)
    {
        var board = run.Board!;
        var hand = board.Hand.ToList();
        Plan? bestPlan = null;
        List<int>? bestOrder = null;
        var bestScore = double.MinValue;
        var bestWon = false;
        var bestDmg = 0;
        for (var k = hand.Count; k >= Math.Max(0, hand.Count - 2); k--)
        {
            var plans = FindPlans(board, k, random, Effort);
            foreach (var plan in plans)
                foreach (var order in Orders(run, hand, k, random, Effort * 2))
                {
                    var (won, health, damage) = Try(run, plan, order);
                    var score = (won ? 100_000 : 0) + health * 10 + (won ? 0 : damage);
                    if (score > bestScore) { (bestScore, bestPlan, bestOrder, bestWon, bestDmg) = (score, plan, order, won, damage); }
                }
            if (bestWon) break;
        }
        return (bestPlan, bestOrder, bestWon, bestDmg);
    }

    /// <summary>Orders of the hand's stones for the plan's slots: random ones, and one sorted by a simple taste.</summary>
    private static IEnumerable<List<int>> Orders(Run run, List<int> hand, int k, Random random, int count)
    {
        static int Early(string kind) => kind switch
        {
            "venom" => 0, "fire" => 1, "oil" => 2, "armour" => 2, "whet" => 3, "wither" => 4, "cleanse" => 9, "thorn" => 10, _ => 5,
        };
        yield return hand.OrderBy(id => Early(run.Stone(id)!.Kind)).Take(k).ToList();
        for (var i = 0; i < count; i++) yield return hand.OrderBy(_ => random.Next()).Take(k).ToList();
    }

    /// <summary>Walks the plan without keeping anything: how it would end, your health after, damage dealt.</summary>
    private static (bool Won, int Health, int Damage) Try(Run run, Plan plan, List<int> order)
    {
        var board = run.Board!;
        var layout = new Dictionary<Cell, Piece>(board.Layout);
        var health = run.Health;
        var o = 0;
        for (var i = 0; i < plan.Cells.Count; i++)
            if (plan.Own[i]) { var id = order[o++]; board.Layout[plan.Cells[i]] = new Piece(run.Stone(id)!.Kind, id); }
        string? ended = null;
        var damage = 0;
        foreach (var c in plan.Cells)
        {
            var (result, _) = Fight.Step(run, c);
            if (result is null) { ended = "error"; break; }
            damage += result.Events.Where(e => e.Kind == "damage").Sum(e => e.Amount);
            if (result.Ended is not null) { ended = result.Ended; break; }
        }
        var after = run.Health;
        run.Health = health;
        board.Path = null;
        board.Layout.Clear();
        foreach (var kv in layout) board.Layout[kv.Key] = kv.Value;
        return (ended == "won", after, damage);
    }

    // ------------------------------------------------------------------ paths

    private static readonly (int, int)[] Dirs = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    /// <summary>Paths that pick up every enemy and put exactly k of your stones on empty points along the way.</summary>
    private static List<Plan> FindPlans(Board board, int k, Random random, int want)
    {
        var enemies = board.Layout.Where(kv => !kv.Value.Yours).Select(kv => kv.Key).ToHashSet();
        var found = new List<Plan>();
        var seen = new HashSet<string>();
        var size = board.Size;
        var budget = 0;

        var cells = new List<Cell>();
        var own = new List<bool>();
        var crossed = new HashSet<Cell>();
        var used = new HashSet<Cell>();

        void Dfs(Cell at, (int, int)? last, int ownLeft, int enemiesLeft)
        {
            if (found.Count >= want || ++budget > 4000) return;
            if (enemiesLeft == 0 && ownLeft == 0)
            {
                var key = string.Join(";", cells.Select((c, i) => $"{c.X},{c.Y}{(own[i] ? "o" : "")}"));
                if (seen.Add(key)) found.Add(new Plan([.. cells], [.. own]));
                return;
            }
            var options = new List<(Cell C, (int, int) D, bool Own)>();
            foreach (var d in Dirs)
            {
                if (last is { } l && (d.Item1, d.Item2) == (-l.Item1, -l.Item2)) continue;
                for (int x = at.X + d.Item1, y = at.Y + d.Item2; x >= 0 && y >= 0 && x < size && y < size; x += d.Item1, y += d.Item2)
                {
                    var c = new Cell(x, y);
                    if (used.Contains(c)) continue;
                    if (enemies.Contains(c)) { options.Add((c, d, false)); break; }
                    if (ownLeft > 0 && !crossed.Contains(c)) options.Add((c, d, true));
                }
            }
            foreach (var (c, d, isOwn) in options.OrderBy(_ => random.Next()))
            {
                var passed = new List<Cell>();
                for (int x = at.X + d.Item1, y = at.Y + d.Item2; (x, y) != (c.X, c.Y); x += d.Item1, y += d.Item2)
                    if (crossed.Add(new Cell(x, y))) passed.Add(new Cell(x, y));
                cells.Add(c); own.Add(isOwn); used.Add(c);
                Dfs(c, d, ownLeft - (isOwn ? 1 : 0), enemiesLeft - (isOwn ? 0 : 1));
                cells.RemoveAt(cells.Count - 1); own.RemoveAt(own.Count - 1); used.Remove(c);
                foreach (var p in passed) crossed.Remove(p);
                if (found.Count >= want || budget > 4000) return;
            }
        }

        for (var attempt = 0; attempt < 6 && found.Count < want; attempt++)
        {
            budget = 0;
            var starts = enemies.Select(c => (c, false)).ToList();
            if (k > 0)
                for (var i = 0; i < 4; i++)
                {
                    var c = new Cell(random.Next(size), random.Next(size));
                    if (!enemies.Contains(c)) starts.Add((c, true));
                }
            var (start, startOwn) = starts[random.Next(starts.Count)];
            cells.Add(start); own.Add(startOwn); used.Add(start);
            Dfs(start, null, k - (startOwn ? 1 : 0), enemies.Count - (startOwn ? 0 : 1));
            cells.Clear(); own.Clear(); used.Clear(); crossed.Clear();
        }
        return found;
    }

    // ------------------------------------------------------------------ the teahouse

    private static readonly Dictionary<string, int> StoneTaste = new()
    {
        ["lightning"] = 8, ["venom"] = 7, ["whet"] = 6, ["fire"] = 6, ["bomb"] = 5, ["thorn"] = 5,
        ["echo"] = 5, ["blade"] = 4, ["coin"] = 3, ["heal"] = 3, ["armour"] = 2, ["cleanse"] = 1,
        ["oil"] = 5, ["wither"] = 5, ["mirror"] = 6,
    };

    private static readonly Dictionary<string, int> CharmTaste = new()
    {
        ["sleeves"] = 9, ["pockets"] = 8, ["plague"] = 8, ["whirlwind"] = 7, ["first"] = 6, ["last"] = 6,
        ["sharp"] = 6, ["sac"] = 6, ["heart"] = 6, ["bellows"] = 5, ["shell"] = 5, ["lotus"] = 5,
        ["wildfire"] = 6, ["thorns"] = 5, ["restless"] = 5, ["shadow"] = 4, ["bulwark"] = 3, ["overkill"] = 3,
        ["momentum"] = 7, ["smoke"] = 5, ["thunderhead"] = 7,
    };

    private static int Taste(string kind, string id) =>
        kind == "charm" ? CharmTaste.GetValueOrDefault(id, 3) : StoneTaste.GetValueOrDefault(id, 3);

    private static void Shop(Run run, Random random)
    {
        if (run.Relics.Count > 0)
            run.TakeRelic(run.Relics.Select((r, i) => (r, i)).MaxBy(x => Taste("charm", x.r)).i);
        var low = run.Health < run.MaxHealth * 0.6;
        var merchant = run.Merchants.OrderByDescending(m => m switch
        {
            "rest" => low ? 20 : 0,
            "polisher" => run.Coins >= 6 ? 8 : 0,
            "gift" => 5 + random.Next(3),
            "monk" => run.Bag.Count > 10 ? 5 : 1,
            "armour" => low ? 9 : 3 + random.Next(4),
            _ when Catalog.Sells(m) => run.Coins >= 5 ? 4 + random.Next(4) : 2,
            _ => 1,
        }).First();
        run.Visit(merchant);
        if (merchant == "rest") run.Buy(0);
        if (merchant == "gift") run.TakeGift(run.Gifts.Select((g, i) => (g, i)).MaxBy(x => Taste("stone", x.g) + random.NextDouble()).i);
        if (merchant == "monk")
        {
            var plain = run.Bag.FirstOrDefault(s => s.Kind == "armour") ?? run.Bag.MinBy(s => Taste("stone", s.Kind));
            if (plain is not null) run.Buy(0, plain.Id);
        }
        if (merchant == "polisher")
        {
            var best = run.Bag.Where(s => s.Edition is null).MaxBy(s => Taste("stone", s.Kind));
            if (best is not null) run.Buy(run.Shop.FindIndex(o => o.Id == "shiny"), best.Id);
        }
        if (merchant == "fortune" && run.Coins >= 8) run.Buy(run.Shop.FindIndex(o => o.Id == "gamble"));
        for (var pass = 0; pass < 3; pass++)
        {
            var best = run.Shop.Select((o, i) => (o, i)).Where(x => !x.o.Sold && x.o.Price <= run.Coins)
                .Where(x => x.o.Kind == "stone" ? Taste("stone", x.o.Id) >= 5 : Taste("charm", x.o.Id) >= 4 && run.Charms.Count < Run.CharmSlots)
                .OrderByDescending(x => Taste(x.o.Kind, x.o.Id) + (x.o.Kind == "charm" ? 2 : 0)).FirstOrDefault();
            if (best.o is null) break;
            run.Buy(best.i);
        }
    }
}
