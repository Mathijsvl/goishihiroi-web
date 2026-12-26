namespace GoishiHiroi.Web.Game;

/// <summary>
/// Depth-first solver. Used by the tests to prove every level can be solved, and for hints:
/// the first stone of a solution is a starting stone that works.
/// </summary>
public static class Solver
{
    private static readonly Direction[] Directions = [Direction.Up, Direction.Right, Direction.Down, Direction.Left];

    /// <summary>A winning path, or null. With <paramref name="from"/>: only paths starting on that stone.</summary>
    public static IReadOnlyList<Cell>? Solve(Level level, Cell? from = null)
    {
        var deadEnds = new HashSet<(string, Cell, Direction)>();

        IEnumerable<Cell> starts = from is { } only ? [only] : level.Stones;
        foreach (var start in starts)
        {
            if (!level.Stones.Contains(start)) continue;
            var remaining = new HashSet<Cell>(level.Stones);
            remaining.Remove(start);
            var path = new List<Cell> { start };
            if (Search(level.Size, remaining, start, Direction.None, path, deadEnds)) return path;
        }
        return null;
    }

    private static bool Search(int size, HashSet<Cell> remaining, Cell position, Direction previous,
                               List<Cell> path, HashSet<(string, Cell, Direction)> deadEnds)
    {
        if (remaining.Count == 0) return true;

        var key = (Key(remaining), position, previous);
        if (deadEnds.Contains(key)) return false;

        foreach (var dir in Directions)
        {
            if (Rules.NextStone(remaining, size, position, dir, previous) is not { } next) continue;

            remaining.Remove(next);
            path.Add(next);
            if (Search(size, remaining, next, dir, path, deadEnds)) return true;
            path.RemoveAt(path.Count - 1);
            remaining.Add(next);
        }

        deadEnds.Add(key);
        return false;
    }

    private static string Key(HashSet<Cell> cells) =>
        string.Join(';', cells.OrderBy(c => c.Y).ThenBy(c => c.X).Select(c => $"{c.X},{c.Y}"));
}
