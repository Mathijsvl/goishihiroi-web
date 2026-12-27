using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Roguelite;

/// <summary>A stone you own. It goes from your bag to the board or your hand, and back.</summary>
public sealed class BagStone
{
    public required int Id { get; init; }
    public required string Kind { get; init; }
    public string? Edition { get; set; }   // shiny or gold, from the polisher
}

/// <summary>A stone on the board: one of yours (with its id in your bag) or an enemy stone.</summary>
public sealed record Piece(string Kind, int? Stone = null)
{
    public bool Enemy => Catalog.Stone(Kind)?.Enemy == true;
    public bool Yours => Stone is not null;
}

/// <summary>
/// One board of a run. Enemy stones stand on it; you place your own stones from your hand. To beat
/// it, clear every stone in one path, Goishi Hiroi style, and bring its health to 0 along the way.
/// </summary>
public sealed class Board
{
    public required int Number { get; init; }        // 1–8; 4 and 8 are masters
    public required int Size { get; init; }
    public required int MaxHealth { get; init; }
    public string? Master { get; init; }
    public required Dictionary<Cell, Piece> Layout { get; init; } // the enemies, and your stones where you placed them
    public List<int> Hand { get; init; } = [];        // your stones drawn and not placed (yet)
    public int RedrawsLeft { get; set; }
    public Attempt? Path { get; set; }                 // the path being walked, if any
    public int Tries { get; set; } = 1;

    public bool IsMaster => Master is not null;
}

/// <summary>A path being walked: the fight so far.</summary>
public sealed class Attempt
{
    public required Dictionary<Cell, Piece> Left { get; init; }
    public List<Cell> Moves { get; } = [];
    public List<Piece> Picked { get; } = [];
    public int BoardHealth { get; set; }
    public int BoardArmour { get; set; }
    public int BoardPoison { get; set; }
    public int BoardBurn { get; set; }
    public int Armour { get; set; }
    public int Poison { get; set; }   // on you
    public int Burn { get; set; }     // on you
    public int Whet { get; set; }     // extra damage for Blades from Whetstones
    public int Coins { get; set; }    // paid out only if the board is beaten
    public int Overkill { get; set; } // damage past 0, for the Overkill charm
    public int Turns { get; set; }    // turns so far, for the Momentum charm
    public int Mirror { get; set; }   // Mirrors waiting: the next stone fires 2× for each
    public bool Webbed { get; set; }  // a Spider webbed the next stone

    /// <summary>A copy to try steps on, for a preview.</summary>
    public Attempt Clone()
    {
        var copy = new Attempt
        {
            Left = new Dictionary<Cell, Piece>(Left),
            BoardHealth = BoardHealth, BoardArmour = BoardArmour, BoardPoison = BoardPoison, BoardBurn = BoardBurn,
            Armour = Armour, Poison = Poison, Burn = Burn, Whet = Whet, Coins = Coins, Overkill = Overkill,
            Turns = Turns, Mirror = Mirror, Webbed = Webbed,
        };
        copy.Moves.AddRange(Moves);
        copy.Picked.AddRange(Picked);
        return copy;
    }
}

/// <summary>One thing that happened, for the page to show: "−5" on the board, "+5 armour" on you.</summary>
/// <param name="Kind">
/// damage, board-armour, board-heal, board-poison, board-burn (on the board);
/// board-cleanse (a Kappa); hurt, armour, heal, poison, burn, cleanse (on you); coins;
/// turn, mirror (a stone fires more), web (it doesn't fire); none (nothing happened, and why).
/// </param>
/// <param name="Label">Why, when it isn't just the stone: "Poison", "Burn", "Echo", a charm.</param>
public sealed record FightEvent(string Kind, int Amount, int X, int Y, string? Label = null);

/// <summary>What one step did. Ended: "won", "lost" (your health ran out), "stuck" or "survived" (cleared, but the board lives).</summary>
public sealed record StepResult(IReadOnlyList<FightEvent> Events, string? Ended);

/// <summary>Walks a path one stone at a time; every stone fires as it's picked up, then poison and burn tick.</summary>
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
            BoardHealth = board.MaxHealth,
            BoardArmour = board.Master == "iron" ? 15 : 0,
            Armour = has("shell") ? 4 : 0,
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
        void Event(string kind, int amount, string? label = null) => events.Add(new(kind, amount, cell.X, cell.Y, label));
        var bloodmoon = run.Board!.Master == "bloodmoon" ? 2 : 1;
        var power = Catalog.EnemyPower(run.EnemyLevelNow);

        // Damage and burn hit the armour first; poison goes straight to health. The same on both
        // sides. Health stops at 0, so healing after that starts from 0.
        void Damage(int n, string? label = null, bool poison = false)
        {
            var blocked = poison ? 0 : Math.Min(path.BoardArmour, n);
            path.BoardArmour -= blocked;
            var dealt = n - blocked;
            path.Overkill += Math.Max(0, dealt - path.BoardHealth);
            path.BoardHealth = Math.Max(0, path.BoardHealth - dealt);
            Event("damage", dealt, blocked > 0 ? $"{label ?? ""}{(label is null ? "" : ", ")}{blocked} blocked by armour" : label);
        }

        void HurtYou(int n, string? label = null, bool poison = false)
        {
            var blocked = poison ? 0 : Math.Min(path.Armour, n);
            path.Armour -= blocked;
            run.Health = Math.Max(0, run.Health - (n - blocked));
            Event("hurt", n - blocked, blocked > 0 ? $"{label ?? ""}{(label is null ? "" : ", ")}{blocked} blocked by your armour" : label);
        }

        void Hurt(int n)
        {
            HurtYou(n * bloodmoon);
            if (has("thorns")) Damage(3, "Thorny Skin");
        }

        // How many of this kind came right before it, in a row: for burn that builds up.
        int InARow(string kind)
        {
            var count = 0;
            for (var i = path.Picked.Count - 2; i >= 0 && path.Picked[i].Kind == kind; i--) count++;
            return count;
        }

        // poison on the board hurts it; with Plague it doubles every time
        void TickPoison(string label)
        {
            Damage(path.BoardPoison, label, poison: true);
            if (has("plague")) path.BoardPoison = Math.Min(path.BoardPoison * 2, 100_000);
        }

        // Momentum: your damage stones hit harder after every turn
        var bonus = has("momentum") ? 2 * path.Turns : 0;

        // fires the stone at index i of the path (an Echo fires the one before it)
        var fires = 0;
        void Fire(int i, string? label)
        {
            if (++fires > 200) return;
            var p = path.Picked[i];
            if (p.Stone is { } own && run.Stone(own)?.Edition == "gold")
            {
                path.Coins++;
                Event("coins", 1, "Gold");
            }
            switch (p.Kind)
            {
                case "blade": Damage(5 + (has("sharp") ? 2 : 0) + path.Whet + bonus, label); break;
                case "lightning":
                    var before = path.Picked.Take(i).Count(q => q.Kind == "lightning") * (has("thunderhead") ? 2 : 1);
                    Damage((3 << Math.Min(before, 20)) + bonus, label);
                    break;
                case "bomb": Damage(4 * Around(path.Left, path.Moves[i]) + bonus, label); break;
                case "thorn": Damage(path.Picked.Count + bonus, label); break;
                case "oil":
                    Event("board-burn", path.BoardBurn, label ?? "Oil");
                    path.BoardBurn = Math.Min(path.BoardBurn * 2, 100_000);
                    break;
                case "wither":
                    if (path.BoardPoison == 0) { Event("none", 0, "No poison to wither"); break; }
                    for (var r = 0; r < 3; r++) TickPoison("Wither");
                    break;
                case "mirror": path.Mirror++; Event("none", 0, "Next stone: 2×"); break;
                case "venom":
                    var venom = 2 + (has("sac") ? 1 : 0);
                    path.BoardPoison += venom;
                    Event("board-poison", venom, label);
                    break;
                case "fire":
                    var fire = (4 + (has("bellows") ? 2 : 0)) * (1 + InARow("fire"));
                    path.BoardBurn += fire;
                    Event("board-burn", fire, label);
                    break;
                case "armour":
                    var armour = 5 + (has("bulwark") ? 3 : 0);
                    path.Armour += armour;
                    Event("armour", armour, label);
                    break;
                case "heal": Heal(5, label); break;
                case "whet": path.Whet += 3; Event("none", 0, "Blades after this: +3"); break;
                case "cleanse": path.Poison = 0; path.Burn = 0; Event("cleanse", 0, label); break;
                case "coin": path.Coins += 2; Event("coins", 2, label); break;
                case "echo":
                    if (i == 0) { Event("none", 0, "Nothing to echo"); break; }
                    for (var r = 0; r < (has("shadow") ? 2 : 1); r++) Fire(i - 1, "Echo");
                    break;
                case "oni": Hurt(power.Oni); break;
                case "snake": path.Poison += power.Snake * bloodmoon; Event("poison", power.Snake * bloodmoon, label); break;
                case "ember":
                    var ember = power.Ember * bloodmoon * (1 + InARow("ember"));
                    path.Burn += ember;
                    Event("burn", ember, label);
                    break;
                case "guard": path.BoardArmour += power.Guard; Event("board-armour", power.Guard, label); break;
                case "spider": path.Webbed = true; Event("none", 0, "Webs the next stone"); break;
                case "kappa": path.BoardPoison = 0; path.BoardBurn = 0; Event("board-cleanse", 0, label); break;
                case "priest":
                    var healed = Math.Min(power.Priest, board.MaxHealth - path.BoardHealth);
                    path.BoardHealth += healed;
                    Event("board-heal", healed, label);
                    break;
                default: Event("none", 0, "Nothing"); break;
            }
        }

        void Heal(int n, string? label)
        {
            var healed = Math.Min(n, run.MaxHealth - run.Health);
            run.Health += healed;
            Event("heal", healed, label);
        }

        // Regrowth heals the board before the stone fires, so the last stone can still finish it
        if (board.Master == "regrowth" && !first && path.BoardHealth < board.MaxHealth)
        {
            var healed = Math.Min(2, board.MaxHealth - path.BoardHealth);
            path.BoardHealth += healed;
            Event("board-heal", healed, "Regrowth");
        }

        // A stone reached after a turn fires twice (three times with Whirlwind), yours or the enemy's.
        // A Mirror before it doubles that; a Spider's web stops it.
        var index = path.Picked.Count - 1;
        var times = 1;
        if (path.Moves.Count >= 3)
        {
            var (a, b, c) = (path.Moves[^3], path.Moves[^2], path.Moves[^1]);
            if ((Math.Sign(b.X - a.X), Math.Sign(b.Y - a.Y)) != (Math.Sign(c.X - b.X), Math.Sign(c.Y - b.Y)))
            {
                path.Turns++;
                if (has("momentum")) bonus = 2 * path.Turns;
                times = has("whirlwind") ? 3 : 2;
                Event("turn", times, $"Turn: fires {times}×");
            }
        }
        var (mirrors, webbed) = (path.Mirror, path.Webbed);
        (path.Mirror, path.Webbed) = (0, false);
        if (webbed)
        {
            times = 0;
            Event("web", 0, "Webbed: doesn’t fire");
        }
        else if (mirrors > 0)
        {
            times <<= Math.Min(mirrors, 6);
            Event("mirror", times, $"Mirror: fires {times}×");
        }
        if (!webbed && piece.Stone is { } mine && run.Stone(mine)?.Edition == "shiny")
        {
            times++;
            Event("mirror", times, $"Shiny: fires {times}×");
        }
        for (var t = 0; t < times; t++) Fire(index, t == 0 ? null : "Again");
        if (!webbed && first && has("first")) Fire(index, "First Strike");
        var cleared = path.Left.Count == 0;
        if (!webbed && cleared && has("last")) Fire(index, "Last Word");

        if (board.Master == "tide")
        {
            path.BoardArmour += 3;
            Event("board-armour", 3, "Rising Tide");
        }

        // ---- then poison and burn tick, on both sides
        if (path.BoardPoison > 0) TickPoison("Poison");
        if (path.BoardBurn > 0)
        {
            Damage(path.BoardBurn, "Burn");
            if (has("smoke"))
            {
                path.BoardPoison++;
                Event("board-poison", 1, "Smoke");
            }
            if (piece.Kind != "fire" && !has("wildfire")) path.BoardBurn--;
        }
        if (path.Poison > 0) HurtYou(path.Poison, "Poison", poison: true);
        if (path.Burn > 0)
        {
            HurtYou(path.Burn, "Burn");
            if (piece.Kind != "ember") path.Burn--;
        }

        // ---- while enemy stones are still on the board, they hit you for 1 every time a stone is picked up
        var waiting = path.Left.Values.Count(p => p.Enemy);
        if (waiting > 0 && run.Health > 0)
            HurtYou(bloodmoon, waiting == 1 ? "An enemy waiting" : $"{waiting} enemies waiting");

        // ---- how it ends
        string? ended = null;
        if (run.Health <= 0) ended = "lost";
        else if (cleared) ended = path.BoardHealth <= 0 ? "won" : "survived";
        else if (!CanMove(path, board.Size)) ended = "stuck";
        return (new StepResult(events, ended), null);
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
