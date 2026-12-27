using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Web.Roguelite;

public enum RunPhase { Board, Shop, Won, Lost }

/// <summary>Something for sale in the teahouse: a charm or a stone for your bag.</summary>
public sealed record ShopOffer(string Kind, string Id, int Price)
{
    public bool Sold { get; set; }
}

/// <summary>
/// One journey: 8 boards (the 4th and 8th are masters), the teahouse after every board beaten.
/// Every board starts with only enemy stones on it. You place stones from your bag where you like;
/// then one path has to pick up every stone, yours and the enemies', and bring the board's health
/// to 0 on the way. Your stones are never used up: the bag only grows, in the teahouse.
/// Your health carries over from board to board; armour lasts one path.
/// Everything is decided here on the server, from one seed; the page sends swaps and steps.
/// </summary>
public sealed class Run
{
    public const int Boards = 8;
    public const int CharmSlots = 5;
    public const int StartCoins = 4;
    public const int StartHealth = 60;
    public const int HandSize = 5;
    public const int Redraws = 2;
    public const int SmallestBag = 5;
    public const int Breather = 6;     // health back after every board beaten
    public const int SpringHealth = 25; // the hot spring

    private readonly Random _random;
    private int _nextStoneId = 1;

    public Run(int seed, string traveller = "ronin", int heat = 0)
    {
        Seed = seed;
        _random = new Random(seed);
        Coins = StartCoins;
        Health = MaxHealth = StartHealth;
        var who = Catalog.Traveller(traveller) ?? Catalog.Travellers[0];
        Traveller = who.Id;
        Heat = Math.Clamp(heat, 0, Catalog.MaxHeat);
        foreach (var kind in who.Bag) AddStone(kind);
        if (who.Charm is not null) Charms.Add(who.Charm);
        NewBoard();
    }

    public int Seed { get; }
    public string Traveller { get; }
    public int Heat { get; }
    /// <summary>How hard the enemies are: with heat, as if further along the road.</summary>
    public int EnemyLevel => BoardNumber + Heat;
    /// <summary>Every new try on a board makes its enemies angrier: they hit as if one board further on.</summary>
    public int EnemyLevelNow => EnemyLevel + Math.Max(0, (Board?.Tries ?? 1) - 1);
    public bool Recorded { get; set; }   // counted in your records already
    public RunPhase Phase { get; private set; } = RunPhase.Board;
    public int BoardNumber { get; private set; } = 1;
    public int Coins { get; set; }
    public int Health { get; set; }
    public int MaxHealth { get; set; }
    public List<string> Charms { get; } = [];
    public List<BagStone> Bag { get; } = [];       // every stone you own
    public List<int> DrawPile { get; } = [];        // what's left to draw on this board
    public List<int> Discards { get; } = [];        // redrawn away; shuffled back in when the pile runs out
    public Board? Board { get; private set; }

    // the teahouse
    public List<string> Gifts { get; } = [];
    public List<string?> GiftEditions { get; } = [];
    public List<string> Relics { get; } = [];      // after a master: three charms to choose one from, free
    public bool RelicTaken { get; private set; }
    public List<string> Merchants { get; } = [];   // the ones you can visit this stop
    public string? Merchant { get; private set; }   // the one you chose
    public string? LastDeal { get; private set; }   // what the fortune teller's gamble gave
    public bool GiftTaken { get; private set; }
    public List<ShopOffer> Shop { get; } = [];
    public int RerollCost { get; private set; }
    public string? LastReward { get; private set; }

    // for the end of the journey
    public int BoardsWon { get; private set; }
    public int Tries { get; private set; }
    public int FirstTry { get; private set; }

    public BagStone? Stone(int id) => Bag.FirstOrDefault(s => s.Id == id);

    public BagStone AddStone(string kind)
    {
        var stone = new BagStone { Id = _nextStoneId++, Kind = kind };
        Bag.Add(stone);
        return stone;
    }

    /// <summary>Each board: its size, how many enemy stones, and its health.</summary>
    public static (int Size, int Enemies, int Health) Spec(int board) => board switch
    {
        1 => (6, 1, 12),
        2 => (6, 2, 28),
        3 => (6, 2, 44),
        4 => (6, 3, 62),
        5 => (6, 3, 100),
        6 => (6, 4, 140),
        7 => (6, 4, 180),
        _ => (6, 5, 225),
    };

    public int HandSizeNow => HandSize + (Charms.Contains("pockets") ? 1 : 0) + (Charms.Contains("sleeves") ? 2 : 0);
    public int RedrawsNow => Redraws + (Charms.Contains("restless") ? 1 : 0);

    // ---------------------------------------------------------------- boards

    /// <summary>For the tests: play on a board laid out by hand.</summary>
    internal void UseBoard(Board board) { Board = board; Phase = RunPhase.Board; }

    private void NewBoard()
    {
        var master = BoardNumber % 4 == 0 ? Catalog.Masters[_random.Next(Catalog.Masters.Count)].Id : null;
        var (size, enemies, health) = Spec(BoardNumber);
        health = (int)Math.Round(health * (1 + 0.15 * Heat));
        if (master == "swarm") enemies += 2;

        // The enemies stand on points of a walk that can be cleared in one path, so there's always
        // a way through them: the walk's other points are where a few of your stones could go.
        List<Cell> walk;
        for (var tries = 0; ; tries++)
            if (LevelGenerator.Walk(size, enemies + 3, _random) is { } w) { walk = w; break; }

        var enemyKinds = Catalog.EnemiesOn(BoardNumber);
        var layout = new Dictionary<Cell, Piece>();
        foreach (var c in walk.OrderBy(_ => _random.Next()).Take(enemies))
            layout[c] = new Piece(enemyKinds[_random.Next(enemyKinds.Count)]);

        Board = new Board
        {
            Number = BoardNumber,
            Size = size,
            MaxHealth = health,
            Master = master,
            Layout = layout,
            RedrawsLeft = RedrawsNow,
        };

        // a hand drawn from the whole bag, shuffled
        DrawPile.Clear();
        Discards.Clear();
        DrawPile.AddRange(Bag.Select(s => s.Id).OrderBy(_ => _random.Next()));
        FillHand();
    }

    /// <summary>Draws until your hand (with what you've placed) is full, or the bag is empty.</summary>
    private void FillHand()
    {
        var board = Board!;
        var placed = board.Layout.Values.Count(p => p.Yours);
        while (board.Hand.Count + placed < HandSizeNow)
        {
            if (DrawPile.Count == 0)
            {
                if (Discards.Count == 0) break;
                DrawPile.AddRange(Discards.OrderBy(_ => _random.Next()));
                Discards.Clear();
            }
            board.Hand.Add(DrawPile[^1]);
            DrawPile.RemoveAt(DrawPile.Count - 1);
        }
    }

    /// <summary>Like a discard in Balatro: the stones in your hand you haven't placed go, new ones come.</summary>
    public string? Redraw()
    {
        if (Phase != RunPhase.Board || Board is not { } board) return "There’s no board.";
        if (board.Path is not null) return "Not while you’re walking a path.";
        if (board.RedrawsLeft <= 0) return "No redraws left on this board.";
        if (board.Hand.Count == 0) return "Nothing in your hand to redraw.";
        if (DrawPile.Count == 0 && Discards.Count == 0) return "Your bag is empty.";
        Discards.AddRange(board.Hand);
        board.Hand.Clear();
        board.RedrawsLeft--;
        FillHand();
        return null;
    }

    // ---------------------------------------------------------------- arranging

    /// <summary>Puts a stone from your hand on an empty point (or moves one already on the board there).</summary>
    public string? Place(int stone, Cell cell)
    {
        if (Phase != RunPhase.Board || Board is not { } board) return "There’s no board.";
        if (board.Path is not null) return "Not while you’re walking a path.";
        if (cell.X < 0 || cell.Y < 0 || cell.X >= board.Size || cell.Y >= board.Size || board.Layout.ContainsKey(cell))
            return "That point is taken.";
        var from = board.Layout.FirstOrDefault(kv => kv.Value.Stone == stone).Key;
        if (board.Hand.Remove(stone)) { }
        else if (board.Layout.TryGetValue(from, out var p) && p.Stone == stone) board.Layout.Remove(from);
        else return "That stone isn’t yours to place.";
        board.Layout[cell] = new Piece(Stone(stone)!.Kind, stone);
        return null;
    }

    /// <summary>Takes one of your stones off the board, back into your hand.</summary>
    public string? Take(Cell cell)
    {
        if (Phase != RunPhase.Board || Board is not { } board) return "There’s no board.";
        if (board.Path is not null) return "Not while you’re walking a path.";
        if (!board.Layout.TryGetValue(cell, out var p) || p.Stone is not { } id) return "Only your own stones can be taken back.";
        board.Layout.Remove(cell);
        board.Hand.Add(id);
        return null;
    }

    /// <summary>
    /// What walking on would do, without doing it: the stones placed as given (on top of the board
    /// as it is), then the steps, from the path being walked if there is one. Nothing is kept.
    /// </summary>
    public (List<StepResult> Steps, int Health, string? Error) Preview(IReadOnlyList<(int Stone, Cell Cell)> place, IReadOnlyList<Cell> cells)
    {
        if (Phase != RunPhase.Board || Board is not { } board) return ([], Health, "There’s no board.");
        if (place.Count > 0 && board.Path is not null) return ([], Health, "Not while you’re walking a path.");
        var (layout, hand, path, health) = (new Dictionary<Cell, Piece>(board.Layout), board.Hand.ToList(), board.Path, Health);
        board.Path = path?.Clone();
        var steps = new List<StepResult>();
        string? error = null;
        try
        {
            foreach (var (stone, cell) in place)
                if (Place(stone, cell) is { } e) { error = e; break; }
            if (error is null)
                foreach (var cell in cells)
                {
                    var (result, e) = Fight.Step(this, cell);
                    if (result is null) { error = e; break; }
                    steps.Add(result);
                    if (result.Ended is not null) break;
                }
            return (steps, Health, error);
        }
        finally
        {
            board.Layout.Clear();
            foreach (var kv in layout) board.Layout[kv.Key] = kv.Value;
            board.Hand.Clear();
            board.Hand.AddRange(hand);
            board.Path = path;
            Health = health;
        }
    }

    // ---------------------------------------------------------------- walking

    public (StepResult? Result, string? Error) Step(Cell cell)
    {
        if (Phase != RunPhase.Board || Board is not { } board) return (null, "There’s no board to play.");
        var (result, error) = Fight.Step(this, cell);
        if (result is null) return (null, error);

        switch (result.Ended)
        {
            case "won": WinBoard(); break;
            case "lost": Health = 0; Phase = RunPhase.Lost; break;
            case "stuck" or "survived": GiveUp(); break;
        }
        return (result, null);
    }

    /// <summary>Ends the path being walked. The board is set up again as you arranged it; your wounds stay.</summary>
    public string? GiveUp()
    {
        if (Phase != RunPhase.Board || Board?.Path is null) return "You’re not walking a path.";
        Board.Path = null;
        Board.Tries++;
        // a failed path always leaves you one redraw, so a bad hand can't trap you on a board
        if (Board.RedrawsLeft == 0) Board.RedrawsLeft = 1;
        return null;
    }

    private void WinBoard()
    {
        var board = Board!;
        var path = board.Path!;
        BoardsWon++;
        Tries += board.Tries;
        if (board.Tries == 1) FirstTry++;

        var earned = new List<string>();
        var basic = board.IsMaster ? 5 : 3;
        earned.Add($"+{basic} for the board");
        var bonus = board.Tries == 1 ? 2 : 0;
        if (bonus > 0) earned.Add("+2 for the first try");
        if (path.Coins > 0) earned.Add($"+{path.Coins} from coin stones");
        if (Charms.Contains("overkill") && path.Overkill >= 5)
        {
            path.Coins += path.Overkill / 5;
            earned.Add($"+{path.Overkill / 5} from Overkill");
        }
        var interest = Math.Min(Coins / 5, 5);
        if (interest > 0) earned.Add($"+{interest} interest");
        Coins += basic + bonus + path.Coins + interest;
        if (Charms.Contains("lotus")) { Health = Math.Min(MaxHealth, Health + 4); earned.Add("Lotus healed you for 4"); }
        // a breather after every board
        var breath = Math.Min(Breather, MaxHealth - Health);
        if (breath > 0) { Health += breath; earned.Add($"+{breath} health to catch your breath"); }
        LastReward = string.Join(", ", earned);
        board.Path = null;

        if (BoardNumber == Boards) { Phase = RunPhase.Won; return; }
        Phase = RunPhase.Shop;
        RerollCost = 2;
        GiftTaken = false;
        Gifts.Clear();
        GiftEditions.Clear();
        Shop.Clear();
        Merchant = null;
        LastDeal = null;
        // a master leaves a charm behind: three rare ones to choose from
        Relics.Clear();
        RelicTaken = false;
        if (board.IsMaster)
            Relics.AddRange(Catalog.Charms.Where(c => c.Rarity == Rarity.Rare && !Charms.Contains(c.Id))
                .OrderBy(_ => _random.Next()).Take(3).Select(c => c.Id));
        // Like The Bazaar: three stops to choose one from. Always one that sells something; the
        // others anything this far along the road (no hot spring when you're at full health).
        Merchants.Clear();
        var open = Catalog.Merchants.Where(m => m.From <= BoardNumber && (m.Id != "rest" || Health < MaxHealth)).ToList();
        var sellers = open.Where(m => m.Wares.Count > 0).ToList();
        var picked = new List<MerchantInfo> { Weighted(sellers, StopWeight) };
        while (picked.Count < 3 && open.Except(picked).ToList() is { Count: > 0 } left) picked.Add(Weighted(left, StopWeight));
        Merchants.AddRange(picked.OrderBy(_ => _random.Next()).Select(m => m.Id));
    }

    // ---------------------------------------------------------------- the teahouse

    /// <summary>Visits one of the merchants on offer: their wares go on the counter.</summary>
    public string? Visit(string merchant)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (Merchant is not null) return "You already chose a merchant.";
        if (!Merchants.Contains(merchant)) return "That merchant isn’t here.";
        Merchant = merchant;
        if (merchant == "gift")
        {
            Gifts.AddRange(Different(3));
            // now and then a free stone comes shiny, from the second stop on
            GiftEditions.AddRange(Gifts.Select(_ => BoardNumber >= 2 && _random.Next(5) == 0 ? "shiny" : null));
        }
        StockShop();
        return null;
    }

    private void StockShop()
    {
        Shop.Clear();
        switch (Merchant)
        {
            case "gift": return;
            case "monk":
                Shop.Add(new ShopOffer("remove", "remove", 0));
                return;
            case "polisher":
                foreach (var e in Catalog.Editions) Shop.Add(new ShopOffer("polish", e.Id, e.Price));
                return;
            case var m when Catalog.DealsOnly(m):
                foreach (var d in Catalog.Deals.Where(d => d.Merchant == m)) Shop.Add(new ShopOffer("deal", d.Id, d.Price));
                return;
        }
        var wares = Catalog.Merchant(Merchant)!.Wares.Where(id => !Charms.Contains(id)).ToList();
        Rarity RarityOf(string id) => Catalog.Stone(id)?.Rarity ?? Catalog.Charm(id)!.Rarity;
        for (var i = 0; i < 4 && wares.Count > 0; i++)
        {
            var id = ByRarity(wares, RarityOf);
            wares.Remove(id);
            Shop.Add(Catalog.Stone(id) is { } s ? new ShopOffer("stone", id, s.Price) : new ShopOffer("charm", id, Catalog.Charm(id)!.Price));
        }
    }

    /// <summary>A few different kinds of stone, the rarer ones less often.</summary>
    private List<string> Different(int count)
    {
        var left = Catalog.ForSale.ToList();
        var picked = new List<string>();
        while (picked.Count < count && left.Count > 0)
        {
            var stone = ByRarity(left, s => s.Rarity);
            left.Remove(stone);
            picked.Add(stone.Id);
        }
        return picked;
    }

    /// <summary>Picks one, the rarer ones less often; further along the road, rare and legendary come more often.</summary>
    private T ByRarity<T>(IReadOnlyList<T> from, Func<T, Rarity> rarity)
    {
        var b = BoardNumber;
        int Weight(Rarity r) => r switch { Rarity.Common => Math.Max(20, 64 - 6 * b), Rarity.Rare => 26 + 3 * b, _ => 4 + 3 * b };
        return Weighted(from, x => Weight(rarity(x)));
    }

    private T Weighted<T>(IReadOnlyList<T> from, Func<T, int> weight)
    {
        var roll = _random.Next(Math.Max(1, from.Sum(weight)));
        foreach (var x in from)
            if ((roll -= weight(x)) < 0) return x;
        return from[^1];
    }

    /// <summary>
    /// How likely a stop is, like the encounters in The Bazaar: the simple ones (a gift, a rest, the
    /// first merchants) are common early on; the rarer ones grow more likely with every board.
    /// </summary>
    private int StopWeight(MerchantInfo m) => m.From switch
    {
        1 => Math.Max(2, 9 - BoardNumber),
        2 => 3 + BoardNumber / 2,
        _ => 1 + BoardNumber,
    };

    public string? TakeRelic(int slot)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (RelicTaken) return "You already took one.";
        if (slot < 0 || slot >= Relics.Count) return "That isn’t on offer.";
        if (Charms.Count >= CharmSlots) return "Your charm slots are full. Sell one first.";
        Charms.Add(Relics[slot]);
        if (Relics[slot] == "heart") { MaxHealth += 15; Health += 15; }
        RelicTaken = true;
        return null;
    }

    public string? TakeGift(int slot)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (GiftTaken) return "You already took one.";
        if (Merchant != "gift") return "Choose the gift first.";
        if (slot < 0 || slot >= Gifts.Count) return "That isn’t on offer.";
        AddStone(Gifts[slot]).Edition = GiftEditions.ElementAtOrDefault(slot);
        GiftTaken = true;
        return null;
    }

    /// <param name="stone">For the polisher: which of your stones to polish.</param>
    public string? Buy(int slot, int? stone = null)
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (slot < 0 || slot >= Shop.Count || Shop[slot].Sold) return "That’s not for sale.";
        var offer = Shop[slot];
        if (Coins < offer.Price) return "Not enough coins.";
        if (offer.Kind == "charm" && Charms.Count >= CharmSlots) return "Your charm slots are full. Sell one first.";

        if (offer.Kind == "polish")
        {
            if (stone is not { } id || Stone(id) is not { } mine) return "Choose one of your stones to polish.";
            if (mine.Edition == offer.Id) return "That stone already has it.";
            Coins -= offer.Price;
            mine.Edition = offer.Id;
            foreach (var o in Shop) o.Sold = true; // one stone per visit
            return null;
        }
        if (offer.Kind == "deal") return Deal(offer);
        if (offer.Kind == "remove")
        {
            if (stone is not { } gone || Stone(gone) is not { } leaving) return "Choose one of your stones to let go.";
            if (Bag.Count <= SmallestBag) return $"Your bag needs at least {SmallestBag} stones.";
            Bag.Remove(leaving);
            offer.Sold = true;
            LastDeal = $"The monk takes your {Catalog.Stone(leaving.Kind)!.Name}. Your bag is lighter.";
            return null;
        }

        Coins -= offer.Price;
        offer.Sold = true;
        if (offer.Kind == "stone") AddStone(offer.Id);
        else
        {
            Charms.Add(offer.Id);
            if (offer.Id == "heart") { MaxHealth += 15; Health += 15; }
        }
        return null;
    }

    private string? Deal(ShopOffer offer)
    {
        if (offer.Id == "soak")
        {
            if (Health >= MaxHealth) return "You’re already at full health.";
            var healed = Math.Min(SpringHealth, MaxHealth - Health);
            Health += healed;
            LastDeal = $"The hot water does you good: +{healed} health.";
        }
        else if (offer.Id == "pray")
        {
            if (Health <= 6) return "You don’t have the health to spare.";
            var plain = Bag.Where(s => s.Edition is null).ToList();
            if (plain.Count == 0) return "All your stones shine already.";
            Health -= 6;
            var blessed = plain[_random.Next(plain.Count)];
            blessed.Edition = "shiny";
            LastDeal = $"Your {Catalog.Stone(blessed.Kind)!.Name} shines now.";
        }
        else if (offer.Id == "offering")
        {
            Coins -= offer.Price;
            MaxHealth += 8;
            Health = Math.Min(MaxHealth, Health + 8);
            LastDeal = "You feel stronger: +8 most health.";
        }
        else if (offer.Id == "swap")
        {
            var commons = Bag.Where(s => Catalog.Stone(s.Kind)!.Rarity == Rarity.Common).ToList();
            if (commons.Count == 0) return "You have no common stone to give.";
            var given = commons[_random.Next(commons.Count)];
            Bag.Remove(given);
            var rares = Catalog.ForSale.Where(s => s.Rarity != Rarity.Common).ToList();
            var got = rares[_random.Next(rares.Count)];
            AddStone(got.Id);
            LastDeal = $"You gave a {Catalog.Stone(given.Kind)!.Name} and got a {got.Name}.";
        }
        else if (offer.Id == "dice")
        {
            Coins -= offer.Price;
            if (_random.Next(2) == 0) { Coins += 12; LastDeal = "The dice like you: +12 文."; }
            else LastDeal = "The dice say no. The 5 文 are gone.";
        }
        else if (offer.Id == "blood")
        {
            if (Health <= 10) return "You don’t have the health to spare.";
            Health -= 10;
            var rares = Catalog.ForSale.Where(s => s.Rarity != Rarity.Common).ToList();
            var got = rares[_random.Next(rares.Count)];
            AddStone(got.Id).Edition = "shiny";
            LastDeal = $"You got a shiny {got.Name}.";
        }
        else
        {
            if (Charms.Count >= CharmSlots) return "Your charm slots are full. Sell one first.";
            var legends = Catalog.Charms.Where(c => c.Rarity == Rarity.Legendary && !Charms.Contains(c.Id)).ToList();
            Coins -= offer.Price;
            if (legends.Count > 0 && _random.Next(2) == 0)
            {
                var got = legends[_random.Next(legends.Count)];
                Charms.Add(got.Id);
                LastDeal = $"The cards say {got.Name}. It’s yours.";
            }
            else LastDeal = "The cards are blank. Nothing this time.";
        }
        offer.Sold = true;
        return null;
    }

    public string? Sell(string charm)
    {
        if (Phase != RunPhase.Shop) return "You can sell in the teahouse.";
        if (!Charms.Remove(charm)) return "You don’t have that charm.";
        if (charm == "heart") { MaxHealth -= 15; Health = Math.Min(Health, MaxHealth); }
        Coins += SellPrice(charm);
        return null;
    }

    public static int SellPrice(string charm) => Math.Max(1, (Catalog.Charm(charm)?.Price ?? 2) / 2);

    public string? Reroll()
    {
        if (Phase != RunPhase.Shop) return "The teahouse is closed.";
        if (!Catalog.Sells(Merchant)) return "Nothing to reroll here.";
        if (Coins < RerollCost) return "Not enough coins.";
        Coins -= RerollCost;
        RerollCost++;
        StockShop();
        return null;
    }

    public string? Continue()
    {
        if (Phase != RunPhase.Shop) return "You’re not in the teahouse.";
        BoardNumber++;
        Phase = RunPhase.Board;
        NewBoard();
        return null;
    }
}
