namespace GoishiHiroi.Web.Roguelite;

public enum Rarity { Common, Rare, Legendary }

/// <summary>A kind of stone. Yours come from your bag; the board's own stand on the board.</summary>
/// <param name="Family">What it belongs to, for building: blade, poison, fire, lightning, mult, garden, turns, tricks, gold, trouble.</param>
/// <param name="Board">True for the board's stones: pebbles and trouble stones.</param>
public sealed record StoneInfo(string Id, string Name, string Kanji, string Text, string Family, Rarity Rarity, int Price, bool Board = false);

/// <summary>Like a joker in Balatro: always on, from the moment you buy it. At most <see cref="Run.CharmSlots"/>.</summary>
public sealed record CharmInfo(string Id, string Name, string Kanji, string Text, string Family, Rarity Rarity, int Price);

/// <summary>Someone selling things between boards, each with a theme of their own, like in The Bazaar.</summary>
/// <param name="Wares">The stones and charms they can have; none for the stops that do something else.</param>
/// <param name="From">The first board after which they can turn up; the later, the rarer.</param>
public sealed record MerchantInfo(string Id, string Name, string Kanji, string Line, IReadOnlyList<string> Wares, int From);

/// <summary>A finish on one of your stones, from the polisher (or now and then on a free stone).</summary>
public sealed record EditionInfo(string Id, string Name, string Kanji, string Text, int Price);

/// <summary>Who you travel as: a starting bag of your own, unlocked by playing.</summary>
public sealed record TravellerInfo(string Id, string Name, string Kanji, string Text, IReadOnlyList<string> Bag, string? Charm, string Unlock);

/// <summary>The rule a master board adds, like a boss blind.</summary>
public sealed record MasterInfo(string Id, string Name, string Text);

/// <summary>
/// Everything that can turn up in a run. How it all scores is in <see cref="Fight"/>: every walk
/// adds up chips and mult, and scores chips × mult, like a hand in Balatro.
/// </summary>
public static class Catalog
{
    public static readonly IReadOnlyList<StoneInfo> Stones =
    [
        // chips
        new("blade", "Blade", "刃", "+10 chips.", "blade", Rarity.Common, 3),
        new("whet", "Whetstone", "砥", "Every Blade after it in the walk: +6 chips.", "blade", Rarity.Rare, 5),
        new("thorn", "Thorn", "棘", "+3 chips for every stone picked up so far.", "blade", Rarity.Rare, 5),
        new("bomb", "Bomb", "爆", "+8 chips for every stone around it (diagonals too).", "blade", Rarity.Rare, 6),
        new("armour", "Armour", "鎧", "+5 chips, and the next trouble stone does nothing.", "blade", Rarity.Common, 3),
        // mult
        new("bloom", "Bloom", "華", "+3 mult.", "mult", Rarity.Common, 4),
        new("spring", "Spring", "泉", "×1.5 mult.", "mult", Rarity.Rare, 6),
        new("lightning", "Lightning", "雷", "+2 mult, doubled for every Lightning before it: 2, 4, 8…", "lightning", Rarity.Rare, 6),
        // over time
        new("venom", "Venom", "毒", "Poison +1: every stone after it adds your poison to mult.", "poison", Rarity.Common, 4),
        new("wither", "Wither", "枯", "Adds your poison to mult 3 more times, right now.", "poison", Rarity.Rare, 5),
        new("fire", "Fire", "火", "Burn +5, and 5 more for every Fire right before it: every stone after adds your burn to chips. It dies down by 1 after other stones.", "fire", Rarity.Common, 4),
        new("oil", "Oil", "油", "Doubles your burn.", "fire", Rarity.Rare, 5),
        // the garden: stones that grow, and the board's own pebbles
        new("sprout", "Sprout", "芽", "+1 mult, and it grows: +1 more every time it fires, for the rest of the journey.", "garden", Rarity.Rare, 6),
        new("gather", "Gatherer", "集", "+8 chips for every pebble picked up so far.", "garden", Rarity.Common, 4),
        // turns and tricks
        new("drum", "Drum", "鼓", "+2 mult for every turn so far in the walk.", "turns", Rarity.Common, 4),
        new("echo", "Echo", "響", "Fires the stone before it again. Even a trouble stone.", "tricks", Rarity.Rare, 5),
        new("mirror", "Mirror", "鏡", "The stone after it fires twice as often. Careful before trouble.", "tricks", Rarity.Rare, 6),
        new("coin", "Coin stone", "銭", "+3 chips, and +2 文 when the board is beaten.", "gold", Rarity.Common, 3),

        // the board's own stones: their numbers grow from board to board (see BoardText)
        new("pebble", "Pebble", "石", "+5 chips.", "garden", Rarity.Common, 0, Board: true),
        new("oni", "Oni", "鬼", "Takes chips away.", "trouble", Rarity.Common, 0, Board: true),
        new("snake", "Snake", "蛇", "Takes mult away.", "trouble", Rarity.Common, 0, Board: true),
        new("ember", "Ember", "炎", "Puts out your burn.", "trouble", Rarity.Common, 0, Board: true),
        new("spider", "Spider", "蜘", "Webs the next stone: it doesn’t fire.", "trouble", Rarity.Common, 0, Board: true),
        new("kappa", "Kappa", "河", "Washes away your poison.", "trouble", Rarity.Common, 0, Board: true),
    ];

    public static readonly IReadOnlyList<CharmInfo> Charms =
    [
        // blades
        new("sharp", "Sharp Edge", "鋭", "Blades: +6 chips.", "blade", Rarity.Common, 5),
        new("bulwark", "Bulwark", "砦", "Armour: +20 chips.", "blade", Rarity.Common, 4),
        new("forge", "Hot Iron", "鍛", "Blades also add your burn to chips.", "fire", Rarity.Rare, 7),
        new("conductor", "Conductor", "導", "Blades count as Lightning when Lightning doubles.", "lightning", Rarity.Rare, 7),
        // poison and fire
        new("sac", "Venom Sac", "嚢", "Venom: poison +1 more.", "poison", Rarity.Common, 5),
        new("alchemy", "Alchemy", "錬", "Your poison also adds 4 chips for each, every stone.", "poison", Rarity.Rare, 7),
        new("plague", "Plague", "疫", "Your poison doubles every time it adds up, instead of staying the same.", "poison", Rarity.Legendary, 10),
        new("bellows", "Bellows", "鞴", "Fire: burn +3 more.", "fire", Rarity.Common, 5),
        new("smoke", "Smoke", "煙", "Every time your burn adds up, poison +1.", "fire", Rarity.Rare, 6),
        new("wildfire", "Wildfire", "野", "Your burn never dies down.", "fire", Rarity.Legendary, 9),
        // lightning and mult
        new("thunderhead", "Thunderhead", "雲", "Lightning doubles twice as fast: 2, 8, 32…", "lightning", Rarity.Legendary, 10),
        new("lotus", "Lotus", "蓮", "+5 mult on your last walk of a board.", "mult", Rarity.Common, 5),
        new("hourglass", "Hourglass", "砂", "×1 mult more for every walk already used on this board: ×2, then ×3.", "mult", Rarity.Legendary, 10),
        // the garden
        new("garden", "Stone Garden", "庭", "Pebbles: +10 chips.", "garden", Rarity.Common, 4),
        new("gardener", "Gardener", "園", "Every pebble also gives +1 mult.", "garden", Rarity.Rare, 7),
        new("shell", "Tortoise Shell", "甲", "Every walk starts with +20 chips.", "garden", Rarity.Common, 4),
        // turns and tricks
        new("whirlwind", "Whirlwind", "旋", "Stones reached after a turn fire three times instead of twice.", "turns", Rarity.Rare, 7),
        new("momentum", "Momentum", "勢", "Every turn: +2 mult.", "turns", Rarity.Rare, 6),
        new("taiko", "Great Drum", "太", "×2 mult on a walk with 4 turns or more.", "turns", Rarity.Legendary, 9),
        new("first", "First Strike", "先", "The first stone of a walk fires twice.", "tricks", Rarity.Rare, 6),
        new("last", "Last Word", "終", "The last stone of a walk fires twice.", "tricks", Rarity.Rare, 6),
        new("shadow", "Long Shadow", "影", "Echoes fire the stone before them twice.", "tricks", Rarity.Legendary, 9),
        new("thorns", "Thorny Skin", "茨", "Trouble stones give +3 mult instead of hurting you.", "tricks", Rarity.Rare, 6),
        // hands and walks
        new("pockets", "Deep Pockets", "袋", "One more stone in your hand.", "tricks", Rarity.Common, 5),
        new("sleeves", "Wide Sleeves", "袖", "Two more stones in your hand.", "tricks", Rarity.Rare, 8),
        new("restless", "Restless Hands", "替", "One more redraw on every board.", "tricks", Rarity.Common, 4),
        new("heart", "Big Heart", "心", "One more walk on every board.", "tricks", Rarity.Rare, 8),
        // gold
        new("purse", "Fat Purse", "財", "+1 mult for every 5 文 you hold.", "gold", Rarity.Common, 5),
        new("overkill", "Overkill", "余", "+1 文 for every quarter you score past the target.", "gold", Rarity.Common, 5),
        new("kintsugi", "Kintsugi", "継", "×1.5 mult for every shiny or gold stone in the walk.", "gold", Rarity.Legendary, 10),
    ];

    public static readonly IReadOnlyList<MasterInfo> Masters =
    [
        new("swarm", "Swarm", "Two more trouble stones."),
        new("calm", "Still Water", "Turns don’t make stones fire twice."),
        new("tide", "Short Day", "One walk fewer."),
        new("bloodmoon", "Blood Moon", "Trouble stones hurt twice as much."),
        new("iron", "Dead Stones", "Pebbles give nothing."),
    ];

    public static readonly IReadOnlyList<MerchantInfo> Merchants =
    [
        // the simple stops: a free stone, a level, a lighter bag
        new("gift", "A Gift", "贈", "Choose one of three stones. Free.", [], 1),
        new("temple", "The Temple", "寺", "Level up a kind of stone: its numbers grow for good.", [], 1),
        new("monk", "The Monk", "僧", "Let one stone go. A thinner bag draws your best more often.", [], 2),
        // merchants, each of a family or two
        new("blades", "The Swordsmith", "刀", "Chips: blades and what sharpens them.", ["blade", "whet", "thorn", "bomb", "armour", "sharp", "bulwark", "forge", "conductor"], 1),
        new("poison", "The Herbalist", "毒", "Poison: mult that grows with every stone.", ["venom", "wither", "bloom", "sac", "alchemy", "plague", "smoke"], 1),
        new("garden", "The Gardener", "庭", "Pebbles and stones that grow.", ["sprout", "gather", "bloom", "garden", "gardener", "shell", "lotus"], 1),
        new("fire", "The Fire Seller", "火", "Burn: chips that grow with every stone.", ["fire", "oil", "bomb", "bellows", "smoke", "wildfire", "forge"], 2),
        new("storm", "The Storm Priest", "雷", "Lightning and big mult.", ["lightning", "spring", "bloom", "thunderhead", "conductor", "hourglass", "lotus"], 2),
        new("tricks", "The Trickster", "奇", "Turns, echoes, a bigger hand.", ["echo", "mirror", "drum", "coin", "first", "last", "whirlwind", "momentum", "taiko", "shadow", "pockets", "sleeves", "restless", "heart"], 2),
        new("polisher", "The Stone Polisher", "磨", "Makes one of your stones shine.", ["kintsugi"], 2),
        new("shrine", "The Shrine", "社", "Pray, or leave an offering.", [], 2),
        new("fortune", "The Fortune Teller", "占", "A gamble, or a price to pay.", [], 3),
        new("wanderer", "The Wanderer", "旅", "A stranger with a trade in mind.", [], 3),
    ];

    public static readonly IReadOnlyList<EditionInfo> Editions =
    [
        new("shiny", "Shiny", "光", "Fires one more time.", 6),
        new("gold", "Gold", "金", "+1 文 every time it fires.", 4),
    ];

    /// <summary>The deals of the stops that sell no wares: little events, each a risk or a trade.</summary>
    public static readonly IReadOnlyList<(string Merchant, string Id, string Name, string Kanji, string Text, int Price)> Deals =
    [
        ("fortune", "blood", "A price to pay", "血", "One walk fewer on the next board. Get a rare stone, shiny.", 0),
        ("fortune", "gamble", "The gamble", "賭", "Half the time a legendary charm. Otherwise nothing.", 4),
        ("shrine", "pray", "Pray", "祈", "One of your stones, by chance, turns shiny.", 3),
        ("shrine", "offering", "An offering", "供", "One more redraw on every board, for good.", 6),
        ("wanderer", "swap", "Trade stones", "換", "Give one of your common stones, by chance. Get a rare one.", 0),
        ("wanderer", "dice", "A game of dice", "賽", "Bet 5 文. Half the time you win 12.", 5),
    ];

    /// <summary>The stops that only make deals.</summary>
    public static bool DealsOnly(string? merchant) => merchant is "fortune" or "shrine" or "wanderer";

    /// <summary>The stops that sell wares from a counter, with a reroll.</summary>
    public static bool Sells(string? merchant) => merchant is not "polisher" && Merchant(merchant)?.Wares.Count > 0;

    /// <summary>What the temple can level up, and what one level adds.</summary>
    public static readonly IReadOnlyDictionary<string, string> LevelUps = new Dictionary<string, string>
    {
        ["blade"] = "+6 chips",
        ["bloom"] = "+2 mult",
        ["venom"] = "+1 poison",
        ["fire"] = "+3 burn",
        ["lightning"] = "+1 mult",
        ["pebble"] = "+4 chips",
        ["gather"] = "+4 chips a pebble",
        ["drum"] = "+1 mult a turn",
        ["armour"] = "+8 chips",
        ["thorn"] = "+2 chips a stone",
    };

    public static readonly IReadOnlyList<TravellerInfo> Travellers =
    [
        new("ronin", "The Ronin", "浪", "Blades and Bloom, a Venom and an Armour. A steady start.",
            ["blade", "blade", "blade", "blade", "bloom", "bloom", "venom", "armour"], null, ""),
        new("herbalist", "The Herbalist", "薬", "Poison first. Three Venom and a Wither.",
            ["venom", "venom", "venom", "wither", "bloom", "bloom", "blade", "blade"], null, "Reach board 3."),
        new("firewalker", "The Fire Walker", "焔", "Burn that builds. Three Fire and a jar of Oil.",
            ["fire", "fire", "fire", "oil", "blade", "blade", "bloom", "bloom"], null, "Beat the master on board 4."),
        new("trickster", "The Trickster", "奇", "Fewer stones, more tricks. Starts with Deep Pockets.",
            ["blade", "blade", "blade", "mirror", "echo", "drum", "bloom"], "pockets", "Finish a journey."),
    ];

    public static TravellerInfo? Traveller(string? id) => Travellers.FirstOrDefault(t => t.Id == id);

    /// <summary>The highest heat: every step up makes targets 25% higher and trouble stones worse.</summary>
    public const int MaxHeat = 5;

    public static MerchantInfo? Merchant(string? id) => Merchants.FirstOrDefault(m => m.Id == id);
    public static EditionInfo? Edition(string? id) => Editions.FirstOrDefault(e => e.Id == id);
    public static StoneInfo? Stone(string id) => Stones.FirstOrDefault(s => s.Id == id);
    public static CharmInfo? Charm(string id) => Charms.FirstOrDefault(c => c.Id == id);
    public static MasterInfo? Master(string? id) => Masters.FirstOrDefault(m => m.Id == id);

    /// <summary>What the shop and the free gifts can offer: your kinds of stone.</summary>
    public static IReadOnlyList<StoneInfo> ForSale => Stones.Where(s => !s.Board).ToList();
    public static IReadOnlyList<string> Trouble => Stones.Where(s => s.Family == "trouble").Select(s => s.Id).ToList();

    /// <summary>The kinds of trouble a board can have: a few at first, more as the journey goes on.</summary>
    public static IReadOnlyList<string> TroubleOn(int board) => board switch
    {
        <= 2 => ["oni"],
        <= 4 => ["oni", "snake", "spider"],
        _ => Trouble,
    };

    /// <summary>How much the trouble stones hurt: more as the journey goes on.</summary>
    public static (int Oni, int Snake) TroublePower(int level) => (6 + 4 * level, 1 + level / 3);

    /// <summary>What a board stone does on this board, with its numbers.</summary>
    public static string BoardText(string kind, int level)
    {
        var p = TroublePower(level);
        return kind switch
        {
            "pebble" => "The board’s own stone: +5 chips.",
            "oni" => $"Trouble: −{p.Oni} chips.",
            "snake" => $"Trouble: −{p.Snake} mult (never below 1).",
            "ember" => "Trouble: puts out your burn.",
            "spider" => "Trouble: the stone after it doesn’t fire.",
            "kappa" => "Trouble: washes away your poison.",
            _ => Stone(kind)?.Text ?? "",
        };
    }

    /// <summary>What a board stone will do, in a word or two, for its tag on the board.</summary>
    public static string BoardIntent(string kind, int level)
    {
        var p = TroublePower(level);
        return kind switch
        {
            "oni" => $"−{p.Oni} chips",
            "snake" => $"−{p.Snake} mult",
            "ember" => "no burn",
            "spider" => "webs next",
            "kappa" => "no poison",
            _ => "",
        };
    }
}
