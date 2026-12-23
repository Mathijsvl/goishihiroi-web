namespace GoishiHiroi.Web.Game;

/// <summary>
/// Builds a level by walking a legal path: every new stone is reached from the previous one
/// in a straight line, turning but never reversing. Stones are never placed on a stretch the
/// path has already crossed (that stone would block the earlier move). So every generated
/// level has at least one solution by construction — the walk itself.
/// </summary>
public static class LevelGenerator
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

    /// <summary>
    /// Searches for a level of the given size whose difficulty score lies in [minScore, maxScore],
    /// by hill climbing: start from a random walk, then keep regrowing the end of the path and keep
    /// the change whenever the level gets at least as hard. Single-threaded and driven only by
    /// <paramref name="random"/>, so the same seed gives the same level.
    /// </summary>
    /// <param name="isNew">Rejects levels that already exist (e.g. by <see cref="Level.ShapeKey"/>).</param>
    /// <param name="maxTries">How many layouts to analyse before giving up (returns null).</param>
    public static Level? Find(int size, double minScore, double maxScore, Random random, Func<Level, bool> isNew,
        int maxTries = 20_000, int maxStates = 250_000)
    {
        var (minStones, maxStones) = (size * 2, size * 3 + 4);
        var tries = 0;

        while (tries < maxTries)
        {
            var path = Walk(size, random.Next(minStones, maxStones + 1), random);
            if (path is null || Analyse(path) is not { } current) continue;

            for (int step = 0; step < 400 && tries < maxTries; step++)
            {
                if (current.Score >= minScore && current.Score <= maxScore)
                {
                    var level = new Level(0, size, path, Score: Math.Round(current.Score, 2));
                    if (isNew(level)) return level;
                    break; // a duplicate: start over
                }

                var keep = random.Next(1, path.Count);
                var stones = Math.Clamp(path.Count + random.Next(-1, 2), minStones, maxStones);
                var next = Walk(size, stones, random, path.Take(keep).ToList());
                if (next is null || Analyse(next) is not { } d) continue;
                if (d.Score >= current.Score && d.Score <= maxScore) (path, current) = (next, d);
            }
        }
        return null;

        DifficultyReport? Analyse(List<Cell> cells)
        {
            tries++;
            return Difficulty.TryAnalyse(new Level(0, size, cells), maxStates);
        }
    }

    private static void Cross(Cell from, Cell to, Direction dir, HashSet<Cell> crossed)
    {
        var (sx, sy) = Rules.Step(dir);
        for (int x = from.X + sx, y = from.Y + sy; (x, y) != (to.X, to.Y); x += sx, y += sy)
            crossed.Add(new Cell(x, y));
    }
}
