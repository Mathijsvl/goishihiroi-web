using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Roguelite;

/// <summary>A stone you own. It goes from your bag to the board or your hand, and back.</summary>
public sealed class BagStone
{
    public required int Id { get; init; }
    public required string Kind { get; init; }
    public int Grow { get; set; } // a Snowball's extra points, for the rest of the run
}

/// <summary>A stone from your hand put on an empty point.</summary>
public sealed record Placement(int Stone, Cell Cell);

/// <summary>
/// One turn, as the player sends it: first stones lifted off the board into the hand, then stones
/// placed from the hand, then the path walked over the board as it is then.
/// </summary>
public sealed record Turn(IReadOnlyList<Cell> Lifts, IReadOnlyList<Placement> Places, IReadOnlyList<Cell> Moves);

/// <summary>One board of a run: 8 × 8, dealt from your bag, with a target to reach in a few paths.</summary>
public sealed class Board
{
    public required int Number { get; init; }       // 1–8; 4 and 8 are masters
    public required int Size { get; init; }
    public required long Target { get; init; }
    public string? Master { get; init; }
    public required int Deal { get; init; }          // the board is filled up to this many stones after every path
    public Dictionary<Cell, int> Stones { get; set; } = []; // stone ids
    public HashSet<Cell> Rocks { get; init; } = [];
    public List<int> Hand { get; set; } = [];
    public int PathsLeft { get; set; }
    public int PathsTotal { get; set; }
    public int LiftsLeft { get; set; }
    public long Score { get; set; }

    public bool IsMaster => Master is not null;
    public bool Inside(Cell c) => c.X >= 0 && c.Y >= 0 && c.X < Size && c.Y < Size;
}

/// <summary>
/// One step of the score, for the page to show one by one: "+10", "+2 mult", "×2".
/// </summary>
/// <param name="Kind">points, mult, times, coins, or none (a stone that did nothing, and why).</param>
/// <param name="Label">Why, when it isn't just the stone: "Turn", "Echo", a charm's name.</param>
/// <param name="Step">Which stone of the path it belongs to (0 is the first); null for what counts at the end.</param>
public sealed record ScoreEvent(string Kind, double Amount, int? X = null, int? Y = null, string? Label = null, int? Step = null);

public sealed record PathResult(IReadOnlyList<ScoreEvent> Events, long Points, double Mult, long Total, int Coins, bool Cleared);

/// <summary>Checks a turn against the rules and scores the path: every stone fires in the order it's picked up.</summary>
public static class PathPlay
{
    private const int MaxFires = 2_000; // echoes of echoes can multiply; enough is enough

    /// <summary>
    /// Null with a reason when the turn isn't allowed. With <paramref name="commit"/> false nothing
    /// changes: that's the live score while a path is being walked.
    /// </summary>
    public static (PathResult? Result, string? Error) Play(Run run, Turn turn, bool commit = true)
    {
        var board = run.Board!;
        if (board.PathsLeft <= 0) return (null, "No paths left.");
        if (turn.Moves.Count == 0 || turn.Moves.Count > board.Size * board.Size) return (null, "A path needs at least one stone.");
        if (turn.Lifts.Count > board.LiftsLeft) return (null, "No lifts left.");
        var has = (string charm) => run.Charms.Contains(charm);

        // ---- lift, then place
        var stones = new Dictionary<Cell, int>(board.Stones);
        var hand = new List<int>(board.Hand);
        foreach (var c in turn.Lifts)
        {
            if (!stones.Remove(c, out var id)) return (null, "Only a stone on the board can be lifted.");
            hand.Add(id);
        }
        foreach (var p in turn.Places)
        {
            if (!hand.Remove(p.Stone)) return (null, "That stone isn’t in your hand.");
            if (!board.Inside(p.Cell) || stones.ContainsKey(p.Cell) || board.Rocks.Contains(p.Cell)) return (null, "That point is taken.");
            stones[p.Cell] = p.Stone;
        }

        // ---- walk
        var moves = turn.Moves;
        if (!stones.ContainsKey(moves[0])) return (null, "A path starts on a stone.");
        var picked = new List<BagStone>();
        var vectors = new List<(int dx, int dy)> { (0, 0) };
        var around = new List<int>(); // for Lanterns: the stones around each one when it's picked up
        for (var i = 0; i < moves.Count; i++)
        {
            var c = moves[i];
            if (i > 0)
            {
                var at = moves[i - 1];
                var (dx, dy) = (Math.Sign(c.X - at.X), Math.Sign(c.Y - at.Y));
                if ((dx != 0) == (dy != 0)) return (null, "Only up, down, left or right.");
                var previous = vectors[^1];
                if (previous != (0, 0) && (dx, dy) == (-previous.dx, -previous.dy)) return (null, "You can’t turn back.");
                if (board.Master == "mountain" && previous != (0, 0) && (dx, dy) != previous && (dx, dy) != (previous.dy, -previous.dx))
                    return (null, "On the mountain pass you may only go straight on or turn left.");
                if (Landing(stones, board.Rocks, board.Size, at, dx, dy) != c) return (null, "That isn’t the next stone in that line.");
                vectors.Add((dx, dy));
            }
            if (!stones.TryGetValue(c, out var stoneId)) return (null, "That isn’t the next stone in that line.");
            around.Add(Around(stones, board.Rocks, c));
            picked.Add(run.Stone(stoneId)!);
            stones.Remove(c);
        }

        // ---- score: every stone fires in order
        var events = new List<ScoreEvent>();
        long points = 0;
        double mult = 1;
        var coins = 0;
        var fires = 0;
        int? step = 0;
        var n = picked.Count;
        var turned = Enumerable.Range(0, n).Select(i => i >= 2 && vectors[i] != vectors[i - 1]).ToArray();

        void Event(string kind, double amount, Cell at, string? label) => events.Add(new(kind, amount, at.X, at.Y, label, step));
        void Points(long p, Cell at, string? label = null) { points += p; Event("points", p, at, label); }
        void Add(double m, Cell at, string? label = null) { mult += m; Event("mult", m, at, label); }
        void Times(double m, Cell at, string? label = null) { mult *= m; Event("times", m, at, label); }
        void Nothing(Cell at, string why) => Event("none", 0, at, why);

        // Fires stone i; an Echo fires the one before it, shown where the Echo is.
        void Fire(int i, Cell at, string? label)
        {
            if (++fires > MaxFires) return;
            var s = picked[i];
            switch (s.Kind)
            {
                case "white": Points(10 + (has("heavy") ? 10 : 0), at, label); break;
                case "black": Add(2, at, label); break;
                case "snow": Points(5 + s.Grow, at, label); break;
                case "red": Times(1.5, at, label); break;
                case "lantern": Points(5 * around[i], at, label); break;
                case "coin": coins += 2; Event("coins", 2, at, label); break;
                case "gold":
                    if (i == n - 1 || has("cat")) Times(2, at, label);
                    else Nothing(at, "Gold only counts last");
                    break;
                case "kado":
                    if (turned[i]) Times(2, at, label);
                    else Nothing(at, "Only after a turn");
                    break;
                case "echo":
                    if (i == 0) { Nothing(at, "Nothing to echo"); break; }
                    for (var r = 0; r < (has("shadow") ? 2 : 1); r++) Fire(i - 1, at, "Echo");
                    break;
            }
        }

        var turnMult = board.Master == "thin" ? 0 : has("crane") ? 2 : 1;
        for (var i = 0; i < n; i++)
        {
            step = i;
            var at = moves[i];
            if (i == 0 && has("abacus") && run.Coins >= 5) Add(run.Coins / 5, at, "Abacus");
            if (turned[i] && turnMult > 0) Add(turnMult, at, "Turn");
            Fire(i, at, null);
            if (i == 0 && has("first")) Fire(i, at, "First Step");
            if (i == n - 1 && has("last")) Fire(i, at, "Last Light");
        }

        step = null;
        var end = moves[^1];
        if (n >= 10 && has("long")) Times(2, end, "Long Walk");
        var cleared = stones.Count == 0;
        if (cleared)
        {
            Times(has("zen") ? 10 : 5, end, "Board cleared!");
            coins += 5;
            Event("coins", 5, end, "Clear bonus");
        }

        var total = (long)Math.Min(Math.Round(points * mult), 1e15);
        var result = new PathResult(events, points, Math.Round(mult, 2), total, coins, cleared);
        if (!commit) return (result, null);

        // ---- it counts
        board.Stones = stones;
        board.Hand = hand;
        board.LiftsLeft -= turn.Lifts.Count;
        board.PathsLeft--;
        board.Score += total;
        foreach (var s in picked.Where(s => s.Kind == "snow")) s.Grow += has("avalanche") ? 10 : 5;
        run.Coins += coins;
        run.ReturnToBag(picked.Select(s => s.Id));
        return (result, null);
    }

    /// <summary>Where a move from <paramref name="from"/> lands: the first stone in that line. Null for a rock or none.</summary>
    public static Cell? Landing(IReadOnlyDictionary<Cell, int> stones, IReadOnlySet<Cell> rocks, int size, Cell from, int dx, int dy)
    {
        for (int x = from.X + dx, y = from.Y + dy; x >= 0 && y >= 0 && x < size && y < size; x += dx, y += dy)
        {
            var c = new Cell(x, y);
            if (rocks.Contains(c)) return null;
            if (stones.ContainsKey(c)) return c;
        }
        return null;
    }

    /// <summary>The stones and rocks on the 8 points around a point.</summary>
    private static int Around(IReadOnlyDictionary<Cell, int> stones, IReadOnlySet<Cell> rocks, Cell c)
    {
        var count = 0;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                var o = new Cell(c.X + dx, c.Y + dy);
                if ((dx, dy) != (0, 0) && (stones.ContainsKey(o) || rocks.Contains(o))) count++;
            }
        return count;
    }
}
