using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Roguelite;

public enum RunPhase { Board, Shop, Won, Lost }

/// <summary>Something for sale in the teahouse: a charm or a stone for your bag.</summary>
public sealed record ShopOffer(string Kind, string Id, int Price)
{
    public bool Sold { get; set; }
}

/// <summary>
/// One journey: 8 boards (the 4th and 8th are masters) with the teahouse after every board won.
/// You own a bag of stones. Each board is dealt from it, you hold a few in your hand to place,
/// and every path you walk scores the stones in the order you pick them up.
/// Everything is decided here on the server, from one seed; the page only shows it and sends turns.
/// </summary>
public sealed class Run
{
    public const int Boards = 8;
    public const int BoardSize = 8;
    public const int CharmSlots = 5;
    public const int StartCoins = 4;
    public const int Dealt = 12;        // stones on the board at the start of every path
    public const int HandSize = 4;
    public const int Lifts = 3;
    public const int Paths = 3;
    public const int RemoveCost = 3;
    public const int SmallestBag = 8;

    private readonly Random _random;
    private int _nextStoneId = 1;

    public Run(int seed)
    {
        Seed = seed;
        _random = new Random(seed);
        Coins = StartCoins;
        foreach (var kind in Catalog.StartingBag) AddStone(kind);
        NewBoard();
    }

    public int Seed { get; }
    public RunPhase Phase { get; private set; } = RunPhase.Board;
    public int BoardNumber { get; private set; } = 1;
    public int Coins { get; set; }
    public List<string> Charms { get; } = [];
    public List<BagStone> Bag { get; } = [];      // every stone you own
    public List<int> DrawPile { get; } = [];      // the ones not on the board or in your hand
    public Board? Board { get; private set; }

    // the teahouse
    public List<string> Gifts { get; } = [];      // pick one of these for free
    public bool GiftTaken { get; private set; }
    public List<ShopOffer> Shop { get; } = [];
    public int RerollCost { get; private set; }
    public bool RemovedThisVisit { get; private set; }
    public string? LastReward { get; private set; }

    // for the end of the journey
    public long TotalScore { get; private set; }
    public long BestPath { get; private set; }
    public int Clears { get; private set; }
    public int BoardsWon { get; private set; }

    public BagStone? Stone(int id) => Bag.FirstOrDefault(s => s.Id == id);

    public BagStone AddStone(string kind)
    {
        var stone = new BagStone { Id = _nextStoneId++, Kind = kind };
        Bag.Add(stone);
        return stone;
    }

    /// <summary>The score needed on each board: it grows fast, so a run needs a build to keep up.</summary>
    public static long TargetFor(int board) => board switch
    {
        1 => 300, 2 => 800, 3 => 1_500, 4 => 2_500,
        5 => 4_000, 6 => 7_000, 7 => 12_000, _ => 20_000,
    };

    public int HandSizeNow => Board?.Master == "fog" ? 2 : HandSize + (Charms.Contains("hand") ? 2 : 0);

    // ---------------------------------------------------------------- boards

    /// <summary>For the tests: play on a board laid out by hand.</summary>
    internal void UseBoard(Board board)
    {
        Board = board;
        Phase = RunPhase.Board;
        var used = board.Stones.Values.Concat(board.Hand).ToHashSet();
        DrawPile.Clear();
        DrawPile.AddRange(Bag.Select(s => s.Id).Where(id => !used.Contains(id)));
    }

    private void NewBoard()
    {
        var master = BoardNumber % 4 == 0 ? Catalog.Masters[_random.Next(Catalog.Masters.Count)].Id : null;
        var paths = Paths + (Charms.Contains("bell") ? 1 : 0) - (master == "narrow" ? 1 : 0);
        var board = new Board
        {
            Number = BoardNumber,
            Size = BoardSize,
            Target = TargetFor(BoardNumber),
            Master = master,
            Deal = Dealt,
            PathsLeft = paths,
            PathsTotal = paths,
            LiftsLeft = Lifts + (Charms.Contains("mason") ? 2 : 0),
        };
        if (master == "rockfall")
            foreach (var c in EmptyPoints(board).Take(6)) board.Rocks.Add(c);
        Board = board;

        DrawPile.Clear();
        DrawPile.AddRange(Bag.Select(s => s.Id).OrderBy(_ => _random.Next()));
        Refill();
    }

    /// <summary>New stones fill the gaps: the board up to its deal, your hand up to its size.</summary>
    private void Refill()
    {
        var board = Board!;
        foreach (var c in EmptyPoints(board).Take(Math.Max(0, board.Deal - board.Stones.Count)))
        {
            if (DrawPile.Count == 0) break;
            board.Stones[c] = Draw();
        }
        while (board.Hand.Count < HandSizeNow && DrawPile.Count > 0) board.Hand.Add(Draw());
    }

    private int Draw()
    {
        var id = DrawPile[^1];
        DrawPile.RemoveAt(DrawPile.Count - 1);
        return id;
    }

    private IEnumerable<Cell> EmptyPoints(Board board) =>
        Enumerable.Range(0, board.Size * board.Size)
            .Select(i => new Cell(i % board.Size, i / board.Size))
            .Where(c => !board.Stones.ContainsKey(c) && !board.Rocks.Contains(c))
            .OrderBy(_ => _random.Next())
            .ToList();

    /// <summary>Stones picked up go back into the bag, shuffled in.</summary>
    internal void ReturnToBag(IEnumerable<int> ids)
    {
        foreach (var id in ids) DrawPile.Insert(_random.Next(DrawPile.Count + 1), id);
    }

    // ---------------------------------------------------------------- playing

    public (PathResult? Result, string? Error) Play(Turn turn)
    {
        if (Phase != RunPhase.Board || Board is null) return (null, "There’s no board to play.");
        var (result, error) = PathPlay.Play(this, turn);
        if (result is null) return (null, error);
        TotalScore += result.Total;
        BestPath = Math.Max(BestPath, result.Total);
        if (result.Cleared) Clears++;
        AfterPath();
        return (result, null);
    }

    /// <summary>The score a turn would get, without playing it: the live score while a path is walked.</summary>
    public (PathResult? Result, string? Error) Preview(Turn turn) =>
        Phase != RunPhase.Board || Board is null ? (null, "There’s no board to play.") : PathPlay.Play(this, turn, commit: false);

    /// <summary>The board is won as soon as the target is reached; lost when the paths run out first.</summary>
    private void AfterPath()
    {
        var board = Board!;
        if (board.Score >= board.Target) { WinBoard(); return; }
        if (board.PathsLeft <= 0) { Phase = RunPhase.Lost; return; }
        Refill();
        if (board.Stones.Count == 0 && board.Hand.Count == 0) Phase = RunPhase.Lost; // nothing left to play
    }

    private void WinBoard()
    {
        var board = Board!;
        BoardsWon++;
        var earned = new List<string>();
        var basic = board.IsMaster ? 5 : 3;
        earned.Add($"+{basic} for the board");
        if (board.PathsLeft > 0) earned.Add($"+{board.PathsLeft} for {board.PathsLeft} unused {(board.PathsLeft == 1 ? "path" : "paths")}");
        var interest = Math.Min(Coins / 5, 5);
        if (interest > 0) earned.Add($"+{interest} interest");
        Coins += basic + board.PathsLeft + interest;
        LastReward = string.Join(", ", earned);

        if (BoardNumber == Boards) { Phase = RunPhase.Won; return; }
        Phase = RunPhase.Shop;
        RerollCost = 2;
        RemovedThisVisit = false;
        GiftTaken = false;
        Gifts.Clear();
        for (var i = 0; i < 3; i++) Gifts.Add(ByRarity(Catalog.Stones, s => s.Rarity).Id);
        StockShop();
    }

    // ---------------------------------------------------------------- the teahouse

    private void StockShop()
    {
        Shop.Clear();
        var charms = Catalog.Charms.Where(c => !Charms.Contains(c.Id)).ToList();
        for (var i = 0; i < 2 && charms.Count > 0; i++)
        {
            var charm = ByRarity(charms, c => c.Rarity);
            charms.Remove(charm);
            Shop.Add(new ShopOffer("charm", charm.Id, charm.Price));
        }
        for (var i = 0; i < 2; i++)
        {
            var stone = ByRarity(Catalog.Stones, s => s.Rarity);
            Shop.Add(new ShopOffer("stone", stone.Id, stone.Price));
        }
    }

    private T ByRarity<T>(IReadOnlyList<T> from, Func<T, Rarity> rarity)
    {
        static int Weight(Rarity r) => r switch { Rarity.Common => 60, Rarity.Rare => 30, _ => 10 };
        var roll = _random.Next(from.Sum(x => Weight(rarity(x))));
        foreach (var x in from)
            if ((roll -= Weight(rarity(x))) < 0) return x;
        return from[^1];
    }

    /// <summary>One of three stones, for free, once per visit.</summary>
    public string? TakeGift(int slot)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (GiftTaken) return "You already took one.";
        if (slot < 0 || slot >= Gifts.Count) return "That isn’t on offer.";
        AddStone(Gifts[slot]);
        GiftTaken = true;
        return null;
    }

    public string? Buy(int slot)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (slot < 0 || slot >= Shop.Count || Shop[slot].Sold) return "That’s not for sale.";
        var offer = Shop[slot];
        if (Coins < offer.Price) return "Not enough coins.";
        if (offer.Kind == "charm" && Charms.Count >= CharmSlots) return "Your charm slots are full. Sell one first.";

        Coins -= offer.Price;
        offer.Sold = true;
        if (offer.Kind == "charm") Charms.Add(offer.Id);
        else AddStone(offer.Id);
        return null;
    }

    public string? Sell(string charm)
    {
        if (Phase != RunPhase.Shop) return "You can sell in the teahouse.";
        if (!Charms.Remove(charm)) return "You don’t have that charm.";
        Coins += SellPrice(charm);
        return null;
    }

    public static int SellPrice(string charm) => Math.Max(1, (Catalog.Charm(charm)?.Price ?? 2) / 2);

    /// <summary>Takes a stone out of your bag for good: a thinner bag deals your best stones more often.</summary>
    public string? RemoveStone(int id)
    {
        if (Phase != RunPhase.Shop) return "You can do that in the teahouse.";
        if (RemovedThisVisit) return "One stone per visit.";
        if (Coins < RemoveCost) return "Not enough coins.";
        if (Bag.Count <= SmallestBag) return $"Your bag needs at least {SmallestBag} stones.";
        if (Stone(id) is not { } stone) return "That stone isn’t in your bag.";
        Bag.Remove(stone);
        Coins -= RemoveCost;
        RemovedThisVisit = true;
        return null;
    }

    public string? Reroll()
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (Coins < RerollCost) return "Not enough coins.";
        Coins -= RerollCost;
        RerollCost++;
        StockShop();
        return null;
    }

    /// <summary>Leaves the teahouse for the next board.</summary>
    public string? Continue()
    {
        if (Phase != RunPhase.Shop) return "You’re not in the teahouse.";
        BoardNumber++;
        Phase = RunPhase.Board;
        NewBoard();
        return null;
    }
}
