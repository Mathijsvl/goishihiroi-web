namespace GoishiHiroi.Web.Game;

/// <param name="Id">1-based position within its pack.</param>
/// <param name="Tip">Tutorial text shown above the board; null for normal levels.</param>
/// <param name="Score">Difficulty score, worked out once by LevelLab and stored in the level file
/// (analysing big boards is too slow to do at startup). Tests check it's still correct.</param>
public sealed record Level(int Id, int Size, IReadOnlyList<Cell> Stones, string? Tip = null, double? Score = null)
{
    public bool IsTutorial => Tip is not null;

    /// <summary>"Easy" … "Master", or "Tutorial"; null if the score hasn't been worked out.</summary>
    public string? Label => IsTutorial ? "Tutorial" : Score is { } s ? Difficulty.Label(s) : null;

    /// <summary>Builds a level from rows like "..o.o..." where 'o' is a stone.</summary>
    public static Level FromRows(int id, IReadOnlyList<string> rows, string? tip = null, double? score = null)
    {
        var size = rows.Count;
        var stones = new List<Cell>();

        for (int y = 0; y < size; y++)
        {
            if (rows[y].Length != size)
                throw new InvalidDataException($"Level {id}: row {y + 1} has {rows[y].Length} cells, expected {size}.");

            for (int x = 0; x < size; x++)
                if (rows[y][x] is 'o' or 'O' or '●') stones.Add(new Cell(x, y));
        }

        if (stones.Count == 0) throw new InvalidDataException($"Level {id} has no stones.");
        return new Level(id, size, stones, tip, score);
    }

    /// <summary>The level as rows of '.' and 'o' — the format used in the level files.</summary>
    public string[] ToRows()
    {
        var set = Stones.ToHashSet();
        return Enumerable.Range(0, Size)
            .Select(y => new string(Enumerable.Range(0, Size).Select(x => set.Contains(new Cell(x, y)) ? 'o' : '.').ToArray()))
            .ToArray();
    }

    /// <summary>
    /// The same layout under all 8 rotations/mirrors is the same puzzle.
    /// This key is identical for all of them, so it detects disguised duplicates.
    /// </summary>
    public string ShapeKey()
    {
        var n = Size - 1;
        Func<Cell, Cell>[] transforms =
        [
            c => c,
            c => new(n - c.X, c.Y),
            c => new(c.X, n - c.Y),
            c => new(n - c.X, n - c.Y),
            c => new(c.Y, c.X),
            c => new(n - c.Y, c.X),
            c => new(c.Y, n - c.X),
            c => new(n - c.Y, n - c.X),
        ];

        return transforms
            .Select(t => string.Join(';', Stones.Select(t).OrderBy(c => c.Y).ThenBy(c => c.X).Select(c => $"{c.X},{c.Y}")))
            .Min(StringComparer.Ordinal)!;
    }
}
