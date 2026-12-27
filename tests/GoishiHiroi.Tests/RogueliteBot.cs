using System.Text;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Roguelite;

namespace GoishiHiroi.Tests;

/// <summary>
/// A bot that plays whole runs of 道中, for balancing. It finds paths through the board's stones
/// with room for its own, tries orders for the stones in its hand, and shops by a simple taste.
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

    private static readonly int Effort = int.TryParse(Environment.GetEnvironmentVariable("GOISHI_EFFORT"), out var e) ? e : 8;

    private sealed class Stats
    {
        public int Reached, Won;
        public double Ratio;       // the total scored over the target, summed
        public List<long> Walks = [];
    }

    public static string Play(int runs)
    {
        var stats = Enumerable.Range(0, Run.Boards + 1).Select(_ => new Stats()).ToArray();
        var wins = 0;
        long biggest = 0;
        var charmsOfWinners = new Dictionary<string, int>();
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
                var board = run.Board!;
                var master = board.Master;
                PlayBoard(run, random, s);
                s.Ratio += (double)board.Total / board.Target;
                biggest = Math.Max(biggest, board.BestWalk);
                var won = run.Phase is RunPhase.Shop or RunPhase.Won;
                if (master is not null) { var m = masters.GetValueOrDefault(master); masters[master] = (m.Item1 + 1, m.Item2 + (won ? 1 : 0)); }
                if (!won) break;
                s.Won++;
                if (run.Phase == RunPhase.Won) { wins++; foreach (var c in run.Charms) charmsOfWinners[c] = charmsOfWinners.GetValueOrDefault(c) + 1; }
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine($"{runs} runs, {wins} won ({100.0 * wins / runs:0}%), biggest walk {biggest:N0}");
        sb.AppendLine("board  target  reached  won%  total/target  medianWalk  bestWalk");
        for (var b = 1; b <= Run.Boards; b++)
        {
            var s = stats[b];
            if (s.Reached == 0 || s.Walks.Count == 0) continue;
            s.Walks.Sort();
            sb.AppendLine($"{b,5} {Run.Spec(b).Target,7} {s.Reached,8} {100.0 * s.Won / s.Reached,5:0} {s.Ratio / s.Reached,13:0.00} {s.Walks[s.Walks.Count / 2],11:N0} {s.Walks[^1],9:N0}");
        }
        sb.AppendLine("charms of winners: " + string.Join(", ", charmsOfWinners.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value}")));
        sb.AppendLine("masters (fought/won): " + string.Join(", ", masters.Select(kv => $"{kv.Key} {kv.Value.Item1}/{kv.Value.Item2}")));
        return sb.ToString();
    }

    // ------------------------------------------------------------------ a board

    private static void PlayBoard(Run run, Random random, Stats s)
    {
        for (var guard = 0; guard < 20 && run.Phase == RunPhase.Board; guard++)
        {
            var board = run.Board!;
            var (plan, order, score) = BestPlan(run, random);
            var needed = (board.Target - board.Total) / (double)Math.Max(1, board.WalksLeft);
            if (score < needed * 0.7 && board.RedrawsLeft > 0 && run.Redraw() is null) continue;
            if (plan is null) return;
            Execute(run, plan, order!);
            s.Walks.Add(score);
        }
    }

    private static void Execute(Run run, Plan plan, List<int> order)
    {
        var o = 0;
        for (var i = 0; i < plan.Cells.Count; i++)
            if (plan.Own[i]) run.Place(order[o++], plan.Cells[i]);
        foreach (var c in plan.Cells)
        {
            var (result, _) = run.Step(c);
            if (result?.Ended is not null) return;
        }
        if (run.Board?.Path is not null) run.StopWalk();
    }

    private sealed record Plan(List<Cell> Cells, List<bool> Own);

    private static (Plan? Plan, List<int>? Order, long Score) BestPlan(Run run, Random random)
    {
        var hand = run.Board!.Hand.ToList();
        Plan? bestPlan = null;
        List<int>? bestOrder = null;
        long best = -1;
        for (var k = hand.Count; k >= Math.Max(0, hand.Count - 2); k--)
            foreach (var plan in FindPlans(run.Board!, k, random, Effort))
                foreach (var order in Orders(run, hand, k, random, Effort * 2))
                {
                    var o = 0;
                    var place = new List<(int, Cell)>();
                    for (var i = 0; i < plan.Cells.Count; i++)
                        if (plan.Own[i]) place.Add((order[o++], plan.Cells[i]));
                    var (steps, error) = run.Preview(place, plan.Cells);
                    if (error is not null || steps.Count == 0) continue;
                    var score = steps[^1].Score;
                    if (score > best) (best, bestPlan, bestOrder) = (score, plan, order);
                }
        return (bestPlan, bestOrder, best);
    }

    /// <summary>Orders of the hand's stones for the plan's slots: random ones, and one sorted by a simple taste.</summary>
    private static IEnumerable<List<int>> Orders(Run run, List<int> hand, int k, Random random, int count)
    {
        static int Early(string kind) => kind switch
        {
            "venom" => 0, "fire" => 1, "oil" => 2, "whet" => 3, "mirror" => 4, "wither" => 6, "spring" => 9, "thorn" => 8, "drum" => 8, _ => 5,
        };
        yield return hand.OrderBy(id => Early(run.Stone(id)!.Kind)).Take(k).ToList();
        for (var i = 0; i < count; i++) yield return hand.OrderBy(_ => random.Next()).Take(k).ToList();
    }

    // ------------------------------------------------------------------ paths

    private static readonly (int, int)[] Dirs = [(0, -1), (1, 0), (0, 1), (-1, 0)];

    /// <summary>Paths that pick up every board stone and put exactly k of your stones on empty points along the way.</summary>
    private static List<Plan> FindPlans(Board board, int k, Random random, int want)
    {
        var theirs = board.Layout.Where(kv => !kv.Value.Yours).Select(kv => kv.Key).ToHashSet();
        var found = new List<Plan>();
        var size = board.Size;
        var budget = 0;
        var cells = new List<Cell>();
        var own = new List<bool>();
        var crossed = new HashSet<Cell>();
        var used = new HashSet<Cell>();

        void Dfs(Cell at, (int, int)? last, int ownLeft, int theirsLeft)
        {
            if (found.Count >= want || ++budget > 4000) return;
            if (theirsLeft == 0 && ownLeft == 0) { found.Add(new Plan([.. cells], [.. own])); return; }
            var options = new List<(Cell C, (int, int) D, bool Own)>();
            foreach (var d in Dirs)
            {
                if (last is { } l && (d.Item1, d.Item2) == (-l.Item1, -l.Item2)) continue;
                for (int x = at.X + d.Item1, y = at.Y + d.Item2; x >= 0 && y >= 0 && x < size && y < size; x += d.Item1, y += d.Item2)
                {
                    var c = new Cell(x, y);
                    if (used.Contains(c)) continue;
                    if (theirs.Contains(c)) { options.Add((c, d, false)); break; }
                    if (ownLeft > 0 && !crossed.Contains(c)) options.Add((c, d, true));
                }
            }
            foreach (var (c, d, isOwn) in options.OrderBy(_ => random.Next()))
            {
                var passed = new List<Cell>();
                for (int x = at.X + d.Item1, y = at.Y + d.Item2; (x, y) != (c.X, c.Y); x += d.Item1, y += d.Item2)
                    if (crossed.Add(new Cell(x, y))) passed.Add(new Cell(x, y));
                cells.Add(c); own.Add(isOwn); used.Add(c);
                Dfs(c, d, ownLeft - (isOwn ? 1 : 0), theirsLeft - (isOwn ? 0 : 1));
                cells.RemoveAt(cells.Count - 1); own.RemoveAt(own.Count - 1); used.Remove(c);
                foreach (var p in passed) crossed.Remove(p);
                if (found.Count >= want || budget > 4000) return;
            }
        }

        for (var attempt = 0; attempt < 6 && found.Count < want; attempt++)
        {
            budget = 0;
            var starts = theirs.Select(c => (c, false)).ToList();
            if (k > 0)
                for (var i = 0; i < 4; i++)
                {
                    var c = new Cell(random.Next(size), random.Next(size));
                    if (!theirs.Contains(c)) starts.Add((c, true));
                }
            var (start, startOwn) = starts[random.Next(starts.Count)];
            cells.Add(start); own.Add(startOwn); used.Add(start);
            Dfs(start, null, k - (startOwn ? 1 : 0), theirs.Count - (startOwn ? 0 : 1));
            cells.Clear(); own.Clear(); used.Clear(); crossed.Clear();
        }
        return found;
    }

    // ------------------------------------------------------------------ the teahouse

    private static readonly Dictionary<string, int> StoneTaste = new()
    {
        ["lightning"] = 8, ["venom"] = 7, ["spring"] = 7, ["whet"] = 6, ["fire"] = 6, ["sprout"] = 6, ["bloom"] = 6,
        ["mirror"] = 6, ["drum"] = 5, ["bomb"] = 5, ["thorn"] = 5, ["echo"] = 5, ["oil"] = 5, ["wither"] = 5,
        ["gather"] = 4, ["blade"] = 4, ["coin"] = 2, ["armour"] = 2,
    };

    private static int Taste(string kind, string id) =>
        kind == "charm" ? Catalog.Charm(id)?.Rarity switch { Rarity.Legendary => 8, Rarity.Rare => 6, Rarity.Common => 4, _ => 3 } : StoneTaste.GetValueOrDefault(id, 3);

    private static void Shop(Run run, Random random)
    {
        if (run.Relics.Count > 0)
            run.TakeRelic(run.Relics.Select((r, i) => (r, i)).MaxBy(x => Taste("charm", x.r) + random.NextDouble()).i);
        var merchant = run.Merchants.OrderByDescending(m => m switch
        {
            "polisher" => run.Coins >= 6 ? 7 : 0,
            "gift" => 5 + random.Next(3),
            "temple" => 5 + random.Next(4),
            "monk" => run.Bag.Count > 11 ? 5 : 1,
            _ when Catalog.Sells(m) => run.Coins >= 5 ? 4 + random.Next(5) : 2,
            _ => 1,
        }).First();
        run.Visit(merchant);
        switch (merchant)
        {
            case "gift": run.TakeGift(run.Gifts.Select((g, i) => (g, i)).MaxBy(x => Taste("stone", x.g) + random.NextDouble()).i); break;
            case "temple":
                var level = run.Shop.Select((o, i) => (o, i)).MaxBy(x => run.Bag.Count(s => s.Kind == x.o.Id) + (x.o.Id == "pebble" ? 3 : 0));
                run.Buy(level.i);
                break;
            case "monk":
                var plain = run.Bag.MinBy(s => Taste("stone", s.Kind));
                if (plain is not null) run.Buy(0, plain.Id);
                break;
            case "polisher":
                var best = run.Bag.Where(s => s.Edition is null).MaxBy(s => Taste("stone", s.Kind));
                if (best is not null) run.Buy(run.Shop.FindIndex(o => o.Id == "shiny"), best.Id);
                break;
        }
        for (var pass = 0; pass < 3; pass++)
        {
            var buy = run.Shop.Select((o, i) => (o, i)).Where(x => !x.o.Sold && x.o.Price <= run.Coins && x.o.Kind is "stone" or "charm")
                .Where(x => x.o.Kind == "stone" ? Taste("stone", x.o.Id) >= 5 : run.Charms.Count < Run.CharmSlots)
                .OrderByDescending(x => Taste(x.o.Kind, x.o.Id) + (x.o.Kind == "charm" ? 2 : 0)).FirstOrDefault();
            if (buy.o is null) break;
            run.Buy(buy.i);
        }
    }
}
