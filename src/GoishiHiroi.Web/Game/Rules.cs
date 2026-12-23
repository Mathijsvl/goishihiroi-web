namespace GoishiHiroi.Web.Game;

/// <summary>A point on the board. X runs left→right, Y runs top→bottom.</summary>
public readonly record struct Cell(int X, int Y);

public enum Direction { None, Up, Down, Left, Right }

/// <summary>
/// The rules of Goishi Hiroi:
///  1. Start on any stone and pick it up.
///  2. Move in a straight line (up/down/left/right) to the next stone and pick it up.
///     You can't jump over a stone that's still on the board.
///  3. You may go straight on or turn 90°, but never reverse (180°).
///  4. The puzzle is solved when every stone has been picked up.
/// </summary>
public static class Rules
{
    public static Direction DirectionBetween(Cell from, Cell to)
    {
        if (from.Y == to.Y && from.X != to.X) return to.X > from.X ? Direction.Right : Direction.Left;
        if (from.X == to.X && from.Y != to.Y) return to.Y > from.Y ? Direction.Down : Direction.Up;
        return Direction.None;
    }

    public static bool IsReverse(Direction previous, Direction next) => (previous, next) switch
    {
        (Direction.Up, Direction.Down) or (Direction.Down, Direction.Up) or
        (Direction.Left, Direction.Right) or (Direction.Right, Direction.Left) => true,
        _ => false,
    };

    public static (int dx, int dy) Step(Direction d) => d switch
    {
        Direction.Up => (0, -1),
        Direction.Down => (0, 1),
        Direction.Left => (-1, 0),
        Direction.Right => (1, 0),
        _ => (0, 0),
    };

    /// <summary>
    /// The stone you'd land on when moving from <paramref name="from"/> in <paramref name="dir"/>,
    /// or null when that direction is empty or not allowed.
    /// </summary>
    public static Cell? NextStone(IReadOnlySet<Cell> remaining, int size, Cell from, Direction dir, Direction previous)
    {
        if (dir == Direction.None || IsReverse(previous, dir)) return null;
        var (dx, dy) = Step(dir);
        for (int x = from.X + dx, y = from.Y + dy; x >= 0 && y >= 0 && x < size && y < size; x += dx, y += dy)
        {
            var c = new Cell(x, y);
            if (remaining.Contains(c)) return c;
        }
        return null;
    }

    /// <summary>Checks a full solution on the server. The client is never trusted.</summary>
    public static bool IsValidSolution(Level level, IReadOnlyList<Cell> moves)
    {
        if (moves.Count != level.Stones.Count) return false;

        var remaining = new HashSet<Cell>(level.Stones);
        if (!remaining.Remove(moves[0])) return false;

        var position = moves[0];
        var previous = Direction.None;

        for (int i = 1; i < moves.Count; i++)
        {
            var dir = DirectionBetween(position, moves[i]);
            if (NextStone(remaining, level.Size, position, dir, previous) != moves[i]) return false;

            remaining.Remove(moves[i]);
            position = moves[i];
            previous = dir;
        }

        return remaining.Count == 0;
    }
}
