// LevelLab — a small command-line tool for designing Goishi Hiroi levels. Design time only:
// the website never generates anything; every player gets the same levels from Levels/*.json.
//
//   analyze   <pack.json>
//       Lists every level with its board size and difficulty score.
//
//   generate  <pool.json> --size 6 --count 20 [--score 1-3] [--stones 10-18] [--minutes 3] [--seed 1] [--max-states 250000]
//       Invents new solvable levels of one board size into a "pool" file (created if needed).
//       Skips duplicates, also rotated or mirrored ones.
//
//   score     <pack.json>
//       Works out and stores the difficulty score of every level (shown to players as
//       Easy … Master). Doesn't change the order. 'add' and 'generate' already do this.
//
//   add       <pack.json> --take pool5.json:6[:min-max],pool6.json:10,...
//       Appends levels to the END of a pack, so published level numbers never change.
//       From each pool it takes the given number of levels spread evenly over the pool's
//       difficulty (optionally only within a score range), adds them easy → hard, and
//       removes them from the pool. What stays in a pool is the reserve for later levels.
//       Pool levels with a tutorial tip keep their order and are taken first.

using System.Globalization;
using GoishiHiroi.Web.Game;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 2)
{
    Console.WriteLine("Usage: analyze|generate|add <file.json> [options]  (see the top of Program.cs)");
    return 1;
}

var command = args[0];
var path = Path.GetFullPath(args[1]);
var options = ParseOptions(args.Skip(2).ToArray());

switch (command)
{
    case "analyze":
        Analyze(LevelCatalog.LoadPack(path));
        break;
    case "generate":
        Generate(path, options);
        break;
    case "add":
        Add(path, options["take"]);
        break;
    case "score":
        var scored = LevelCatalog.LoadPack(path);
        LevelCatalog.SavePack(path, scored with { Levels = scored.Levels.Select(WithScore).ToList() });
        Analyze(LevelCatalog.LoadPack(path));
        break;
    default:
        Console.WriteLine($"Unknown command '{command}'.");
        return 1;
}
return 0;

static void Analyze(LevelPack pack)
{
    Console.WriteLine($"{pack.Name} — {pack.Count} levels");
    Console.WriteLine("  #   board  stones  starts  solutions     score  label");
    foreach (var level in pack.Levels)
    {
        var d = Difficulty.Analyse(level);
        var bar = new string('█', (int)Math.Min(40, Math.Round(d.Score * 3)));
        var label = level.IsTutorial ? "Tutorial" : Difficulty.Label(d.Score);
        Console.WriteLine($"{level.Id,3}  {level.Size + "×" + level.Size,6}  {d.Stones,6}  {d.WinningStarts,6}  {d.Solutions,9}  {d.Score,8:0.00}  {label,-8}  {bar}");
    }
}

static void Add(string path, string take)
{
    var pack = File.Exists(path) ? LevelCatalog.LoadPack(path) : new LevelPack(Path.GetFileNameWithoutExtension(path), "Levels", []);
    var levels = pack.Levels.ToList();
    var seen = levels.Select(l => l.ShapeKey()).ToHashSet();

    foreach (var part in take.Split(',', StringSplitOptions.RemoveEmptyEntries))
    {
        var bits = part.Split(':');
        var poolPath = Path.GetFullPath(bits[0]);
        var count = int.Parse(bits[1]);
        var (minScore, maxScore) = bits.Length > 2 ? RangeD(bits[2]) : (0, double.MaxValue);

        var pool = LevelCatalog.LoadPack(poolPath);
        var tutorials = pool.Levels.Where(l => l.IsTutorial).Take(count).ToList();
        var candidates = pool.Levels
            .Where(l => !l.IsTutorial && !seen.Contains(l.ShapeKey()))
            .Select(l => (Level: l, Score: Difficulty.Analyse(l).Score))
            .Where(x => x.Score >= minScore && x.Score <= maxScore)
            .OrderBy(x => x.Score).ThenBy(x => x.Level.Stones.Count)
            .ToList();

        var wanted = count - tutorials.Count;
        if (candidates.Count < wanted)
            throw new InvalidOperationException($"{Path.GetFileName(poolPath)} has only {candidates.Count} levels in range; {wanted} needed.");

        // Evenly spread picks: the first is the easiest, the last the hardest in range.
        var picked = Enumerable.Range(0, wanted)
            .Select(i => candidates[wanted == 1 ? 0 : (int)Math.Round(i * (candidates.Count - 1) / (double)(wanted - 1))].Level)
            .ToList();

        foreach (var level in tutorials.Concat(picked))
        {
            levels.Add(WithScore(level) with { Id = levels.Count + 1 });
            seen.Add(level.ShapeKey());
        }

        var left = pool.Levels.Except(tutorials).Except(picked).Select((l, i) => l with { Id = i + 1 }).ToList();
        if (left.Count > 0) LevelCatalog.SavePack(poolPath, pool with { Levels = left });
        else File.Delete(poolPath);
        Console.WriteLine($"Took {tutorials.Count + picked.Count} from {Path.GetFileName(poolPath)}, {left.Count} left in reserve.");
    }

    LevelCatalog.SavePack(path, pack with { Levels = levels });
    Analyze(LevelCatalog.LoadPack(path));
}

static void Generate(string path, Dictionary<string, string> options)
{
    var pack = File.Exists(path) ? LevelCatalog.LoadPack(path) : new LevelPack(Path.GetFileNameWithoutExtension(path), "Pool", []);
    var size = int.Parse(options["size"]);
    var count = int.Parse(options.GetValueOrDefault("count", "10"));
    var (minStones, maxStones) = Range(options.GetValueOrDefault("stones", $"{size * 2}-{size * 3 + 4}"));
    var (minScore, maxScore) = RangeD(options.GetValueOrDefault("score", "0-99"));
    var seed = int.Parse(options.GetValueOrDefault("seed", Environment.TickCount.ToString()));
    var maxSolutions = long.Parse(options.GetValueOrDefault("max-solutions", "1000000000"));
    var timeLimit = TimeSpan.FromMinutes(double.Parse(options.GetValueOrDefault("minutes", "5")));
    var maxStates = int.Parse(options.GetValueOrDefault("max-states", "250000")); // bigger boards may need more

    var seen = pack.Levels.Select(l => l.ShapeKey()).ToHashSet();
    var added = new List<Level>();
    var gate = new object();
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();
    long tried = 0;
    double best = 0;

    // Hill climbing on every core: start from a random path, then keep regrowing the end of
    // the path and accept the change whenever the level gets (at least as) hard. Once a level
    // lands in the wanted score range it's kept, and the worker starts over for variety.
    Parallel.For(0, Environment.ProcessorCount, worker =>
    {
        var random = new Random(seed * 1000 + worker);
        while (stopwatch.Elapsed < timeLimit)
        {
            lock (gate) if (added.Count >= count) return;

            var path = Generator.Walk(size, random.Next(minStones, maxStones + 1), random);
            if (path is null || Analyse(path) is not { } current) continue;

            for (int step = 0; step < 400 && stopwatch.Elapsed < timeLimit; step++)
            {
                if (current.Score >= minScore && current.Score <= maxScore && current.Solutions <= maxSolutions)
                {
                    var level = new Level(0, size, path, Score: Math.Round(current.Score, 2));
                    lock (gate)
                    {
                        if (added.Count < count && seen.Add(level.ShapeKey()))
                        {
                            added.Add(level with { Id = pack.Count + added.Count + 1 });
                            Console.WriteLine($"  + {current.Stones} stones, score {current.Score:0.00}, {current.Solutions} solutions, {current.WinningStarts} winning starts");
                        }
                    }
                    break;
                }

                var keep = random.Next(1, path.Count);
                var stones = Math.Clamp(path.Count + random.Next(-1, 2), minStones, maxStones);
                var next = Generator.Walk(size, stones, random, path.Take(keep).ToList());
                if (next is null || Analyse(next) is not { } d) continue;
                Interlocked.Increment(ref tried);

                if (d.Score >= current.Score && d.Score <= maxScore)
                {
                    (path, current) = (next, d);
                    lock (gate) best = Math.Max(best, d.Score);
                }
            }
        }

        DifficultyReport? Analyse(List<Cell> cells) =>
            Difficulty.TryAnalyse(new Level(0, size, cells), maxStates);
    });
    Console.WriteLine($"Tried {tried:N0} layouts in {stopwatch.Elapsed.TotalSeconds:0}s. Hardest reached: {best:0.00}.");

    LevelCatalog.SavePack(path, pack with { Levels = pack.Levels.Concat(added).ToList() });
    Console.WriteLine($"Added {added.Count} levels to {Path.GetFileName(path)}. Use 'add' to move levels into the campaign.");
}

static Level WithScore(Level level) => level with { Score = Math.Round(Difficulty.Analyse(level).Score, 2) };

static Dictionary<string, string> ParseOptions(string[] a)
{
    var result = new Dictionary<string, string>();
    for (int i = 0; i + 1 < a.Length; i += 2) result[a[i].TrimStart('-')] = a[i + 1];
    return result;
}

static (int, int) Range(string s) { var p = s.Split('-'); return (int.Parse(p[0]), int.Parse(p[^1])); }
static (double, double) RangeD(string s) { var p = s.Split('-'); return (double.Parse(p[0]), double.Parse(p[^1])); }


/// <summary>
/// Builds a level by walking a legal path: every new stone is reached from the previous one
/// in a straight line, turning but never reversing. Stones are never placed on a stretch the
/// path has already crossed (that stone would block the earlier move). So every generated
/// level has at least one solution by construction — the walk itself.
/// </summary>
static class Generator
{
    private static readonly Direction[] Directions = [Direction.Up, Direction.Right, Direction.Down, Direction.Left];

    /// <summary>
    /// Returns the stones in solving order (a valid solution), or null if the walk got stuck.
    /// With a <paramref name="prefix"/> (the start of an earlier walk) it continues from there.
    /// </summary>
    public static List<Cell>? Walk(int size, int stones, Random random, List<Cell>? prefix = null)
    {
        var path = new List<Cell>();
        var placed = new HashSet<Cell>();
        var crossed = new HashSet<Cell>(); // cells a move passed over; no stone may go there later
        var last = Direction.None;

        if (prefix is { Count: > 0 })
        {
            path.Add(prefix[0]);
            placed.Add(prefix[0]);
            for (int i = 1; i < prefix.Count; i++)
            {
                last = Rules.DirectionBetween(prefix[i - 1], prefix[i]);
                Cross(prefix[i - 1], prefix[i], last, crossed);
                path.Add(prefix[i]);
                placed.Add(prefix[i]);
            }
        }
        else
        {
            var first = new Cell(random.Next(size), random.Next(size));
            path.Add(first);
            placed.Add(first);
        }

        var at = path[^1];
        while (path.Count < stones)
        {
            var options = new List<(Cell Target, Direction Dir)>();
            foreach (var dir in Directions)
            {
                if (Rules.IsReverse(last, dir)) continue;
                var (dx, dy) = Rules.Step(dir);
                for (int x = at.X + dx, y = at.Y + dy; x >= 0 && y >= 0 && x < size && y < size; x += dx, y += dy)
                {
                    var c = new Cell(x, y);
                    if (!placed.Contains(c) && !crossed.Contains(c)) options.Add((c, dir));
                }
            }
            if (options.Count == 0) return null;

            // Prefer short hops: they create tight clusters with many tempting wrong turns,
            // which is what makes hand-made levels hard. Long jumps stay possible.
            var weights = options.Select(o => 1.0 / Math.Pow(Math.Abs(o.Target.X - at.X) + Math.Abs(o.Target.Y - at.Y), 1.6)).ToArray();
            var roll = random.NextDouble() * weights.Sum();
            var pickIndex = 0;
            while (pickIndex < weights.Length - 1 && (roll -= weights[pickIndex]) > 0) pickIndex++;

            var (target, d) = options[pickIndex];
            Cross(at, target, d, crossed);
            path.Add(target);
            placed.Add(target);
            at = target;
            last = d;
        }

        return path;
    }

    private static void Cross(Cell from, Cell to, Direction dir, HashSet<Cell> crossed)
    {
        var (sx, sy) = Rules.Step(dir);
        for (int x = from.X + sx, y = from.Y + sy; (x, y) != (to.X, to.Y); x += sx, y += sy)
            crossed.Add(new Cell(x, y));
    }
}
