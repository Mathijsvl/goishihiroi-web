using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Roguelite;

/// <summary>A stone you own. It goes from your bag to the board or your hand, and back.</summary>
public sealed class BagStone
{
    public required int Id { get; init; }
    public required string Kind { get; init; }
    public string? Edition { get; set; }   // shiny or gold, from the polisher
    public int Growth { get; set; }        // how much a Sprout has grown
}

/// <summary>A stone on the board: one of yours (with its id in your bag) or one of the board's own.</summary>
public sealed record Piece(string Kind, int? Stone = null)
{
    public bool Trouble => Catalog.Stone(Kind)?.Family == "trouble";
    public bool Yours => Stone is not null;
}

/// <summary>
/// One board of a run. Pebbles and trouble stones stand on it; you place your own stones from your
/// hand, then walk one path, Goishi Hiroi style. Every walk scores chips × mult, like a hand in
/// Balatro; reach the target within your walks to beat the board.
/// </summary>
public sealed class Board
{
    public required int Number { get; init; }        // 1–8; 4 and 8 are masters
    public required int Size { get; init; }
    public required long Target { get; init; }
    public string? Master { get; init; }
    public required Dictionary<Cell, Piece> Layout { get; init; } // the board's stones, and yours where you placed them
    public List<int> Hand { get; init; } = [];        // your stones drawn and not placed (yet)
    public int RedrawsLeft { get; set; }
    public int WalksLeft { get; set; } = 3;
    public int WalksUsed { get; set; }
    public long Total { get; set; }                   // the score of the walks so far
    public long BestWalk { get; set; }
    public int Coins { get; set; }                    // from coin and gold stones, paid when the board is beaten
    public Attempt? Path { get; set; }                // the walk going on, if any

    public bool IsMaster => Master is not null;
}

/// <summary>A walk going on: what it has picked up, and its chips and mult so far.</summary>
public sealed class Attempt
{
    public required Dictionary<Cell, Piece> Left { get; init; }
    public List<Cell> Moves { get; } = [];
    public List<Piece> Picked { get; } = [];
    public double Chips { get; set; }
    public double Mult { get; set; } = 1;
    public int Poison { get; set; }   // adds to mult after every stone
    public int Burn { get; set; }     // adds to chips after every stone
    public int Whet { get; set; }     // extra chips for Blades
    public int Turns { get; set; }
    public int Mirror { get; set; }   // Mirrors waiting: the next stone fires 2× for each
    public bool Webbed { get; set; }  // a Spider webbed the next stone
    public int Guard { get; set; }    // trouble stones an Armour will stop
    public int Pebbles { get; set; }  // pebbles picked up so far
    public int Coins { get; set; }

    public long Score => (long)Math.Min(Math.Floor(Chips * Mult), 1e15);

    /// <summary>A copy to try steps on, for a preview.</summary>
    public Attempt Clone()
    {
        var copy = new Attempt
        {
            Left = new Dictionary<Cell, Piece>(Left),
            Chips = Chips, Mult = Mult, Poison = Poison, Burn = Burn, Whet = Whet, Turns = Turns,
            Mirror = Mirror, Webbed = Webbed, Guard = Guard, Pebbles = Pebbles, Coins = Coins,
        };
        copy.Moves.AddRange(Moves);
        copy.Picked.AddRange(Picked);
        return copy;
    }
}

/// <summary>One thing that happened, for the page to show: "+10" chips, "+3 mult", "×1.5".</summary>
/// <param name="Kind">
/// chips, mult, xmult (the score's two halves); poison, burn (what will add up from now on);
/// turn, mirror (a stone fires more); web (it doesn't fire); coins; clean (a path that picked up
/// everything); none (nothing happened, and why).
/// </param>
/// <param name="Label">Why, when it isn't just the stone: "Poison", "Burn", "Echo", a charm.</param>
public sealed record FightEvent(string Kind, double Amount, int X, int Y, string? Label = null);

/// <summary>What one step did, and the walk's chips and mult after it.</summary>
/// <param name="Ended">"cleared" (every stone picked up), "stuck", "stopped", or null while the walk goes on.</param>
public sealed record StepResult(IReadOnlyList<FightEvent> Events, string? Ended, double Chips, double Mult, long Score)
{
    public long Total { get; set; }        // the board's score after this walk
    public string? Outcome { get; set; }   // when a walk ends: "won", "lost", or "next" (another walk)
}

/// <summary>Walks a path one stone at a time; every stone fires as it's picked up, then poison and burn add up.</summary>
public static class Fight
{
    public static (StepResult? Result, string? Error) Step(Run run, Cell cell)
    {
        var board = run.Board!;
        var has = (string charm) => run.Charms.Contains(charm);
        var first = board.Path is null;
        var path = board.Path ??= new Attempt
        {
            Left = new Dictionary<Cell, Piece>(board.Layout),
            Chips = has("shell") ? 20 : 0,
        };

        if (!path.Left.TryGetValue(cell, out var piece))
        {
            if (first) board.Path = null;
            return (null, "That isn’t a stone.");
        }
        if (!first)
        {
            var at = path.Moves[^1];
            var (dx, dy) = (Math.Sign(cell.X - at.X), Math.Sign(cell.Y - at.Y));
            if ((dx != 0) == (dy != 0)) return (null, "Only up, down, left or right.");
            if (path.Moves.Count > 1)
            {
                var before = path.Moves[^2];
                if ((dx, dy) == (-Math.Sign(at.X - before.X), -Math.Sign(at.Y - before.Y))) return (null, "You can’t turn back.");
            }
            if (Landing(path.Left, board.Size, at, dx, dy) != cell) return (null, "Only the first stone in a line can be picked up.");
        }

        path.Left.Remove(cell);
        path.Moves.Add(cell);
        path.Picked.Add(piece);

        var events = new List<FightEvent>();
        var scoring = new Scoring(run, path, events, cell);

        // A stone reached after a turn fires twice (three times with Whirlwind), yours or the board's.
        // A Mirror before it doubles that; a Spider's web stops it; a shiny stone fires once more.
        var index = path.Picked.Count - 1;
        var times = 1;
        if (path.Moves.Count >= 3)
        {
            var (a, b, c) = (path.Moves[^3], path.Moves[^2], path.Moves[^1]);
            if ((Math.Sign(b.X - a.X), Math.Sign(b.Y - a.Y)) != (Math.Sign(c.X - b.X), Math.Sign(c.Y - b.Y)))
            {
                path.Turns++;
                if (has("momentum")) scoring.Mult(2, "Momentum");
                if (board.Master == "calm") scoring.Event("none", 0, "Still Water: a turn, but no more");
                else
                {
                    times = has("whirlwind") ? 3 : 2;
                    scoring.Event("turn", times, $"Turn: fires {times}×");
                }
            }
        }
        var (mirrors, webbed) = (path.Mirror, path.Webbed);
        (path.Mirror, path.Webbed) = (0, false);
        if (webbed)
        {
            times = 0;
            scoring.Event("web", 0, "Webbed: doesn’t fire");
        }
        else
        {
            if (mirrors > 0)
            {
                times <<= Math.Min(mirrors, 6);
                scoring.Event("mirror", times, $"Mirror: fires {times}×");
            }
            if (piece.Stone is { } mine && run.Stone(mine)?.Edition == "shiny")
            {
                times++;
                scoring.Event("mirror", times, $"Shiny: fires {times}×");
            }
        }
        for (var t = 0; t < times; t++) scoring.Fire(index, t == 0 ? null : "Again");
        if (!webbed && first && has("first")) scoring.Fire(index, "First Strike");
        var cleared = path.Left.Count == 0;
        if (!webbed && cleared && has("last")) scoring.Fire(index, "Last Word");
        if (piece.Kind == "pebble") path.Pebbles++;

        // ---- then poison and burn add up
        if (path.Poison > 0) scoring.TickPoison("Poison");
        if (path.Burn > 0)
        {
            scoring.Chips(path.Burn, "Burn");
            if (has("smoke"))
            {
                path.Poison++;
                scoring.Event("poison", 1, "Smoke");
            }
            if (piece.Kind != "fire" && !has("wildfire")) path.Burn--;
        }

        // ---- how it ends
        string? ended = cleared ? "cleared" : !CanMove(path, board.Size) ? "stuck" : null;
        if (ended is not null) Finish(run, path, events, cleared, cell);
        return (new StepResult(events, ended, path.Chips, path.Mult, path.Score), null);
    }

    /// <summary>
    /// The end of a walk: the charms that count the whole walk, then ×2 for a clean path (every
    /// stone picked up). After this, the walk scores chips × mult.
    /// </summary>
    public static void Finish(Run run, Attempt path, List<FightEvent> events, bool clean, Cell at)
    {
        var board = run.Board!;
        var has = (string charm) => run.Charms.Contains(charm);
        var scoring = new Scoring(run, path, events, at);
        if (has("lotus") && board.WalksLeft == 1) scoring.Mult(5, "Lotus");
        if (has("purse") && run.Coins >= 5) scoring.Mult(run.Coins / 5, "Fat Purse");
        if (has("taiko") && path.Turns >= 4) scoring.XMult(2, "Great Drum");
        if (has("kintsugi"))
        {
            var polished = path.Picked.Count(p => p.Stone is { } id && run.Stone(id)?.Edition is not null);
            if (polished > 0) scoring.XMult(Math.Pow(1.5, polished), "Kintsugi");
        }
        if (has("hourglass") && board.WalksUsed > 0) scoring.XMult(1 + board.WalksUsed, "Hourglass");
        if (clean) scoring.XMult(2, "Clean path");
    }

    /// <summary>Adds up chips and mult for one step, and says what happened.</summary>
    private sealed class Scoring(Run run, Attempt path, List<FightEvent> events, Cell cell)
    {
        private int _fires;
        private bool Has(string charm) => run.Charms.Contains(charm);
        private int Level(string kind) => run.Levels.GetValueOrDefault(kind);
        private int Hurt => run.Board!.Master == "bloodmoon" ? 2 : 1;

        public void Event(string kind, double amount, string? label = null) => events.Add(new(kind, amount, cell.X, cell.Y, label));

        public void Chips(double n, string? label = null)
        {
            if (n == 0) return;
            var before = path.Chips;
            path.Chips = Math.Min(Math.Max(0, path.Chips + n), 1e15);
            Event("chips", path.Chips - before, label);
        }

        public void Mult(double n, string? label = null)
        {
            if (n == 0) return;
            var before = path.Mult;
            path.Mult = Math.Min(Math.Max(1, path.Mult + n), 1e12);
            Event("mult", path.Mult - before, label);
        }

        public void XMult(double x, string? label = null)
        {
            path.Mult = Math.Min(path.Mult * x, 1e12);
            Event("xmult", x, label);
        }

        public void TickPoison(string label)
        {
            Mult(path.Poison, label);
            if (Has("alchemy")) Chips(4 * path.Poison, "Alchemy");
            if (Has("plague")) path.Poison = Math.Min(path.Poison * 2, 1_000_000);
        }

        /// <summary>Trouble: blocked by Armour, turned around by Thorny Skin.</summary>
        private void Trouble(Action hurt)
        {
            if (Has("thorns")) { Mult(3, "Thorny Skin"); return; }
            if (path.Guard > 0) { path.Guard--; Event("none", 0, "Armour stops it"); return; }
            hurt();
        }

        // How many of this kind came right before it, in a row: for burn that builds up.
        private int InARow(int i, string kind)
        {
            var count = 0;
            for (var j = i - 1; j >= 0 && path.Picked[j].Kind == kind; j--) count++;
            return count;
        }

        /// <summary>Fires the stone at index i of the path (an Echo fires the one before it).</summary>
        public void Fire(int i, string? label)
        {
            if (++_fires > 200) return;
            var p = path.Picked[i];
            var stone = p.Stone is { } id ? run.Stone(id) : null;
            if (stone?.Edition == "gold")
            {
                path.Coins++;
                Event("coins", 1, "Gold");
            }
            var power = Catalog.TroublePower(run.TroubleLevel);
            switch (p.Kind)
            {
                case "pebble":
                    if (run.Board!.Master == "iron") { Event("none", 0, "Dead Stones: nothing"); break; }
                    Chips(5 + 4 * Level("pebble") + (Has("garden") ? 10 : 0), label);
                    if (Has("gardener")) Mult(1, "Gardener");
                    break;
                case "blade":
                    Chips(10 + 6 * Level("blade") + (Has("sharp") ? 6 : 0) + path.Whet, label);
                    if (Has("forge") && path.Burn > 0) Chips(path.Burn, "Hot Iron");
                    break;
                case "whet": path.Whet += 6; Event("none", 0, "Blades after this: +6"); break;
                case "thorn": Chips((3 + 2 * Level("thorn")) * path.Picked.Count, label); break;
                case "bomb": Chips(8 * Around(path.Left, path.Moves[i]), label); break;
                case "armour":
                    Chips(5 + 8 * Level("armour") + (Has("bulwark") ? 20 : 0), label);
                    path.Guard++;
                    break;
                case "bloom": Mult(3 + 2 * Level("bloom"), label); break;
                case "spring": XMult(1.5, label); break;
                case "lightning":
                    var before = path.Picked.Take(i).Count(q => q.Kind == "lightning" || (Has("conductor") && q.Kind == "blade"));
                    var shift = Math.Min(before * (Has("thunderhead") ? 2 : 1), 30);
                    Mult((2 + Level("lightning")) * Math.Pow(2, shift), label);
                    break;
                case "venom":
                    var venom = 1 + (Has("sac") ? 1 : 0) + Level("venom");
                    path.Poison += venom;
                    Event("poison", venom, label);
                    break;
                case "wither":
                    if (path.Poison == 0) { Event("none", 0, "No poison to wither"); break; }
                    for (var r = 0; r < 3; r++) TickPoison("Wither");
                    break;
                case "fire":
                    var fire = (5 + (Has("bellows") ? 3 : 0) + 3 * Level("fire")) * (1 + InARow(i, "fire"));
                    path.Burn += fire;
                    Event("burn", fire, label);
                    break;
                case "oil":
                    Event("burn", path.Burn, label ?? "Oil");
                    path.Burn = Math.Min(path.Burn * 2, 1_000_000);
                    break;
                case "sprout":
                    Mult(1 + (stone?.Growth ?? 0), label);
                    if (stone is not null) stone.Growth++;
                    break;
                case "gather": Chips((8 + 4 * Level("gather")) * path.Pebbles, label); break;
                case "drum": Mult((2 + Level("drum")) * path.Turns, label); break;
                case "echo":
                    if (i == 0) { Event("none", 0, "Nothing to echo"); break; }
                    for (var r = 0; r < (Has("shadow") ? 2 : 1); r++) Fire(i - 1, "Echo");
                    break;
                case "mirror": path.Mirror++; Event("none", 0, "Next stone: 2×"); break;
                case "coin":
                    Chips(3, label);
                    path.Coins += 2;
                    Event("coins", 2, label);
                    break;
                case "oni": Trouble(() => Chips(-power.Oni * Hurt, "Oni")); break;
                case "snake": Trouble(() => Mult(-power.Snake * Hurt, "Snake")); break;
                case "ember": Trouble(() => { path.Burn = 0; Event("none", 0, "Ember: your burn is out"); }); break;
                case "spider": Trouble(() => { path.Webbed = true; Event("none", 0, "Webs the next stone"); }); break;
                case "kappa": Trouble(() => { path.Poison = 0; Event("none", 0, "Kappa: your poison is gone"); }); break;
                default: Event("none", 0, "Nothing"); break;
            }
        }
    }

    /// <summary>Where a move from <paramref name="from"/> lands: the first stone in that line, if any.</summary>
    public static Cell? Landing(IReadOnlyDictionary<Cell, Piece> stones, int size, Cell from, int dx, int dy)
    {
        for (int x = from.X + dx, y = from.Y + dy; x >= 0 && y >= 0 && x < size && y < size; x += dx, y += dy)
            if (stones.ContainsKey(new Cell(x, y))) return new Cell(x, y);
        return null;
    }

    /// <summary>The stones on the 8 points around a point.</summary>
    private static int Around(IReadOnlyDictionary<Cell, Piece> stones, Cell c)
    {
        var count = 0;
        for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
                if ((dx, dy) != (0, 0) && stones.ContainsKey(new Cell(c.X + dx, c.Y + dy))) count++;
        return count;
    }

    private static bool CanMove(Attempt path, int size)
    {
        var at = path.Moves[^1];
        (int, int)? back = path.Moves.Count > 1
            ? (-Math.Sign(at.X - path.Moves[^2].X), -Math.Sign(at.Y - path.Moves[^2].Y))
            : null;
        foreach (var (dx, dy) in new[] { (0, -1), (1, 0), (0, 1), (-1, 0) })
            if ((dx, dy) != back && Landing(path.Left, size, at, dx, dy) is not null) return true;
        return false;
    }
}
