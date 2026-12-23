namespace GoishiHiroi.Web.Game;

/// <param name="Solutions">Number of distinct winning move sequences (capped at <see cref="Difficulty.SolutionCap"/>).</param>
/// <param name="WinningStarts">How many stones you can start on and still win.</param>
/// <param name="RandomWinChance">Chance a player wins by choosing every move at random.</param>
/// <param name="Score">The difficulty: -log10(RandomWinChance). Higher is harder.
/// Each point is 10× harder: 2 means about 1 in 100 random games wins. See <see cref="Difficulty.Label"/>.</param>
public sealed record DifficultyReport(int Stones, long Solutions, int WinningStarts, double RandomWinChance, double Score);

/// <summary>
/// Measures how hard a level is by exploring every possible game.
/// The core idea: imagine a player who picks a random legal move each time.
/// The lower their chance of clearing the board, the harder the level — it captures
/// stone count, dead ends, and how few correct choices there are, all in one number.
/// </summary>
public static class Difficulty
{
    public const long SolutionCap = 1_000_000_000;
    private static readonly Direction[] Directions = [Direction.Up, Direction.Right, Direction.Down, Direction.Left];

    /// <summary>The biggest board the analysis handles: 11×11 = 121 cells fit in a 128-bit mask.</summary>
    public const int MaxSize = 11;

    /// <summary>The name players see for a score.</summary>
    public static string Label(double score) => score switch
    {
        < 1.5 => "Easy",
        < 2.5 => "Medium",
        < 3.5 => "Hard",
        < 4.5 => "Expert",
        _ => "Master",
    };

    /// <summary>Like <see cref="Analyse"/>, but gives up (returns null) on levels with an enormous number of game states.</summary>
    public static DifficultyReport? TryAnalyse(Level level, int maxStates)
    {
        try { return Analyse(level, maxStates); }
        catch (TooComplexException) { return null; }
    }

    public static DifficultyReport Analyse(Level level) => Analyse(level, int.MaxValue);

    private static DifficultyReport Analyse(Level level, int maxStates)
    {
        if (level.Size > MaxSize) throw new NotSupportedException($"Boards up to {MaxSize}×{MaxSize} are supported.");

        var search = new Search(level.Size, maxStates);
        UInt128 all = 0;
        foreach (var s in level.Stones) all |= Bit(level.Size, s);

        double chance = 0;
        long solutions = 0;
        int winningStarts = 0;

        foreach (var start in level.Stones)
        {
            var (p, count) = search.Evaluate(all & ~Bit(level.Size, start), start, Direction.None);
            chance += p;
            solutions = Math.Min(SolutionCap, solutions + count);
            if (count > 0) winningStarts++;
        }

        chance /= level.Stones.Count;
        var score = chance <= 0 ? double.PositiveInfinity : Math.Max(0, -Math.Log10(chance));
        return new DifficultyReport(level.Stones.Count, solutions, winningStarts, chance, Math.Round(score, 2));
    }

    private static UInt128 Bit(int size, Cell c) => UInt128.One << (c.Y * size + c.X);

    private sealed class TooComplexException : Exception;

    private sealed class Search(int size, int maxStates)
    {
        private readonly Dictionary<(UInt128, int, Direction), (double, long)> _memo = new();

        public (double chance, long solutions) Evaluate(UInt128 remaining, Cell at, Direction last)
        {
            if (remaining == 0) return (1, 1);

            var key = (remaining, at.Y * size + at.X, last);
            if (_memo.TryGetValue(key, out var cached)) return cached;

            double chance = 0;
            long solutions = 0;
            int moves = 0;

            foreach (var dir in Directions)
            {
                if (Rules.IsReverse(last, dir)) continue;
                if (NextStone(remaining, at, dir) is not { } next) continue;

                moves++;
                var (p, n) = Evaluate(remaining & ~Bit(size, next), next, dir);
                chance += p;
                solutions = Math.Min(SolutionCap, solutions + n);
            }

            var result = moves == 0 ? (0d, 0L) : (chance / moves, solutions);
            _memo[key] = result;
            if (_memo.Count > maxStates) throw new TooComplexException();
            return result;
        }

        private Cell? NextStone(UInt128 remaining, Cell from, Direction dir)
        {
            var (dx, dy) = Rules.Step(dir);
            for (int x = from.X + dx, y = from.Y + dy; x >= 0 && y >= 0 && x < size && y < size; x += dx, y += dy)
                if ((remaining & (UInt128.One << (y * size + x))) != 0) return new Cell(x, y);
            return null;
        }
    }
}
