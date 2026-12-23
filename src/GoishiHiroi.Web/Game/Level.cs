namespace GoishiHiroi.Web.Game;

public sealed record Level(int Id, int Size, IReadOnlyList<Cell> Stones)
{
    /// <summary>Builds a level from rows like "..o.o..." where 'o' is a stone.</summary>
    public static Level FromRows(int id, IReadOnlyList<string> rows)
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
        return new Level(id, size, stones);
    }
}
