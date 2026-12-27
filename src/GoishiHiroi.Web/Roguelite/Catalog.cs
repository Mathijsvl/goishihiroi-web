namespace GoishiHiroi.Web.Roguelite;

public enum Rarity { Common, Rare, Legendary }

/// <summary>A kind of stone. Yours come from your bag; enemy stones stand on the board.</summary>
/// <param name="Enemy">True for the board's own stones: they hurt you when you pick them up.</param>
public sealed record StoneInfo(string Id, string Name, string Kanji, string Text, Rarity Rarity, int Price, bool Enemy = false);

/// <summary>Always on, from the moment you buy it. At most <see cref="Run.CharmSlots"/>.</summary>
public sealed record CharmInfo(string Id, string Name, string Kanji, string Text, Rarity Rarity, int Price);

/// <summary>Someone selling things between boards, each with a theme of their own, like in The Bazaar.</summary>
/// <param name="Wares">The stones and charms they can have; none for the polisher and the fortune teller.</param>
/// <param name="From">The first board after which they can turn up.</param>
public sealed record MerchantInfo(string Id, string Name, string Kanji, string Line, IReadOnlyList<string> Wares, int From);

/// <summary>A finish on one of your stones, from the polisher (or now and then on a free stone).</summary>
public sealed record EditionInfo(string Id, string Name, string Kanji, string Text, int Price);

/// <summary>Who you travel as: a starting bag of your own, unlocked by playing.</summary>
/// <param name="Unlock">How to unlock it, for the page; empty for the first.</param>
public sealed record TravellerInfo(string Id, string Name, string Kanji, string Text, IReadOnlyList<string> Bag, string? Charm, string Unlock);

/// <summary>The rule a master board adds.</summary>
public sealed record MasterInfo(string Id, string Name, string Text);

/// <summary>
/// Everything that can turn up in a run. What each stone does is in <see cref="Fight"/>.
/// Poison and burn work the same both ways. Poison hurts again every time any stone is picked up,
/// so poison early is worth the most. Burn hurts every time too, grows with fire picked up in a
/// row, and dies down by 1 after every other stone.
/// </summary>
public static class Catalog
{
    public static readonly IReadOnlyList<StoneInfo> Stones =
    [
        new("blade", "Blade", "刃", "5 damage to the board.", Rarity.Common, 3),
        new("venom", "Venom", "毒", "Poisons the board for 2: it takes 2 damage every time a stone is picked up, for the rest of the path. Poison goes straight past armour.", Rarity.Common, 4),
        new("fire", "Fire", "火", "Burns the board for 4, and 4 more for every Fire right before it. Burn hurts every time a stone is picked up; it only dies down (1 a stone) after stones that aren’t Fire.", Rarity.Common, 4),
        new("armour", "Armour", "鎧", "+5 armour for you: it takes damage and burn before your health does (not poison). Lasts this path.", Rarity.Common, 3),
        new("heal", "Healing stone", "癒", "+5 health for you.", Rarity.Common, 4),
        new("echo", "Echo", "響", "Fires the stone picked up before it again. Even an enemy stone.", Rarity.Rare, 5),
        new("whet", "Whetstone", "砥", "Every Blade after it in the path does +3 damage.", Rarity.Rare, 5),
        new("cleanse", "Cleansing stone", "清", "Takes away all poison and burn on you.", Rarity.Rare, 4),
        new("coin", "Coin stone", "銭", "+2 coins.", Rarity.Common, 3),
        new("lightning", "Lightning", "雷", "3 damage, doubled for every Lightning before it in the path: 3, 6, 12, 24…", Rarity.Rare, 6),
        new("bomb", "Bomb", "爆", "4 damage for every stone around it (diagonals too) when you pick it up.", Rarity.Rare, 6),
        new("thorn", "Thorn", "棘", "Damage equal to the stones picked up so far in this path.", Rarity.Rare, 6),
        new("oil", "Oil", "油", "Doubles the burn on the board.", Rarity.Rare, 5),
        new("wither", "Wither", "枯", "The poison on the board ticks 3 more times, right now.", Rarity.Rare, 6),
        new("mirror", "Mirror", "鏡", "The stone picked up after it fires twice as often. Careful before an enemy.", Rarity.Rare, 6),

        // the board's own stones: their numbers grow from board to board (see EnemyText)
        new("oni", "Oni", "鬼", "Hits you when you pick it up.", Rarity.Common, 0, Enemy: true),
        new("snake", "Snake", "蛇", "Poisons you when you pick it up.", Rarity.Common, 0, Enemy: true),
        new("ember", "Ember", "炎", "Burns you when you pick it up.", Rarity.Common, 0, Enemy: true),
        new("guard", "Guard", "衛", "Gives the board armour when you pick it up.", Rarity.Common, 0, Enemy: true),
        new("priest", "Priest", "祈", "Heals the board when you pick it up.", Rarity.Common, 0, Enemy: true),
        new("spider", "Spider", "蜘", "Webs the next stone: it doesn’t fire at all.", Rarity.Common, 0, Enemy: true),
        new("kappa", "Kappa", "河", "Washes the board clean: takes away its poison and burn.", Rarity.Common, 0, Enemy: true),
    ];

    public static readonly IReadOnlyList<CharmInfo> Charms =
    [
        new("sharp", "Sharp Edge", "鋭", "Blades do +2 damage.", Rarity.Common, 5),
        new("sac", "Venom Sac", "嚢", "Your Venom poisons for 1 more.", Rarity.Common, 5),
        new("bellows", "Bellows", "鞴", "Your Fire burns for 2 more.", Rarity.Common, 5),
        new("shell", "Tortoise Shell", "甲", "You start every path with 4 armour.", Rarity.Common, 4),
        new("bulwark", "Bulwark", "砦", "Your Armour stones give 3 more armour.", Rarity.Common, 4),
        new("pockets", "Deep Pockets", "袋", "One more stone in your hand.", Rarity.Common, 5),
        new("restless", "Restless Hands", "替", "One more redraw on every board.", Rarity.Common, 4),
        new("sleeves", "Wide Sleeves", "袖", "Two more stones in your hand.", Rarity.Rare, 8),
        new("heart", "Big Heart", "心", "+15 most health, and heals you for 15.", Rarity.Rare, 6),
        new("thorns", "Thorny Skin", "茨", "When an enemy stone hits you, the board takes 3 damage.", Rarity.Rare, 6),
        new("first", "First Strike", "先", "The first stone of a path fires twice.", Rarity.Rare, 7),
        new("last", "Last Word", "終", "The last stone of a path fires twice.", Rarity.Rare, 7),
        new("lotus", "Lotus", "蓮", "Heals you for 4 after every board you beat.", Rarity.Rare, 6),
        new("shadow", "Long Shadow", "影", "Echoes fire the stone before them twice.", Rarity.Legendary, 9),
        new("plague", "Plague", "疫", "Poison on the board doubles every time it ticks, instead of staying the same.", Rarity.Legendary, 10),
        new("wildfire", "Wildfire", "野", "Burn on the board never dies down.", Rarity.Legendary, 9),
        new("whirlwind", "Whirlwind", "旋", "Stones reached after a turn fire three times instead of twice.", Rarity.Rare, 7),
        new("overkill", "Overkill", "余", "Every 5 damage past 0 gives a coin when the board is beaten.", Rarity.Rare, 6),
        new("momentum", "Momentum", "勢", "Every turn in the path gives your damage stones +2 for the rest of it.", Rarity.Rare, 7),
        new("smoke", "Smoke", "煙", "Every time burn on the board ticks, the board is poisoned for 1 more.", Rarity.Rare, 6),
        new("thunderhead", "Thunderhead", "雲", "Lightning doubles twice as fast: 3, 12, 48…", Rarity.Legendary, 10),
    ];

    public static readonly IReadOnlyList<MasterInfo> Masters =
    [
        new("iron", "Iron Skin", "The board starts every path with 15 armour."),
        new("swarm", "Swarm", "Two more enemy stones."),
        new("regrowth", "Regrowth", "The board heals 2 every time a stone is picked up, before the stone fires."),
        new("bloodmoon", "Blood Moon", "Enemy stones hit twice as hard."),
        new("tide", "Rising Tide", "The board gains 3 armour every time a stone is picked up. Poison goes past it."),
    ];

    public static readonly IReadOnlyList<MerchantInfo> Merchants =
    [
        // the simple stops: a free stone, a rest, a lighter bag
        new("gift", "A Gift", "贈", "Choose one of three stones. Free.", [], 1),
        new("rest", "The Hot Spring", "湯", "Rest, and heal 25.", [], 1),
        new("monk", "The Monk", "僧", "Let one stone go. A thinner bag draws your best more often.", [], 2),
        new("blades", "The Swordsmith", "刀", "Stones that hit hard.", ["blade", "whet", "thorn", "lightning", "sharp", "momentum", "overkill", "thunderhead"], 1),
        new("armour", "The Armourer", "鎧", "Stay standing: armour and healing.", ["armour", "heal", "cleanse", "shell", "bulwark", "heart", "lotus", "thorns"], 1),
        new("poison", "The Herbalist", "毒", "Poison that keeps on hurting.", ["venom", "wither", "sac", "plague", "smoke"], 1),
        new("fire", "The Fire Seller", "火", "Burn that grows and grows.", ["fire", "oil", "bomb", "bellows", "wildfire", "smoke"], 2),
        new("tricks", "The Trickster", "奇", "Stones that fire again, and a bigger hand.", ["echo", "mirror", "coin", "first", "last", "whirlwind", "shadow", "pockets", "sleeves", "restless"], 2),
        new("polisher", "The Stone Polisher", "磨", "Makes one of your stones shine.", [], 2),
        new("fortune", "The Fortune Teller", "占", "A gamble, or a price in blood.", [], 3),
        new("shrine", "The Shrine", "社", "Pray, or leave an offering.", [], 2),
        new("wanderer", "The Wanderer", "旅", "A stranger with a trade in mind.", [], 3),
    ];

    public static readonly IReadOnlyList<EditionInfo> Editions =
    [
        new("shiny", "Shiny", "光", "Fires one more time.", 6),
        new("gold", "Gold", "金", "+1 coin every time it fires.", 4),
    ];

    /// <summary>The deals of the merchants who sell no wares: little events, each a risk or a trade.</summary>
    public static readonly IReadOnlyList<(string Merchant, string Id, string Name, string Kanji, string Text, int Price)> Deals =
    [
        ("rest", "soak", "A long soak", "湯", "+25 health.", 0),
        ("fortune", "blood", "A price in blood", "血", "Lose 10 health. Get a rare stone, shiny.", 0),
        ("fortune", "gamble", "The gamble", "賭", "Half the time a legendary charm. Otherwise nothing.", 4),
        ("shrine", "pray", "Pray", "祈", "Lose 6 health. One of your stones, by chance, turns shiny.", 0),
        ("shrine", "offering", "An offering", "供", "+8 most health, and heal 8.", 4),
        ("wanderer", "swap", "Trade stones", "換", "Give one of your common stones, by chance. Get a rare one.", 0),
        ("wanderer", "dice", "A game of dice", "賽", "Bet 5 文. Half the time you win 12.", 5),
    ];

    /// <summary>The merchants who sell no wares, only deals.</summary>
    public static bool DealsOnly(string? merchant) => merchant is "fortune" or "shrine" or "wanderer" or "rest";

    /// <summary>The stops that sell wares from a counter.</summary>
    public static bool Sells(string? merchant) => Merchant(merchant)?.Wares.Count > 0;

    public static readonly IReadOnlyList<TravellerInfo> Travellers =
    [
        new("ronin", "The Ronin", "浪", "Blades and armour, and one Venom. A steady start.",
            ["blade", "blade", "blade", "blade", "armour", "armour", "armour", "venom"], null, ""),
        new("herbalist", "The Herbalist", "薬", "Poison first. Three Venom and a Wither.",
            ["venom", "venom", "venom", "wither", "armour", "armour", "blade", "blade"], null, "Reach board 3."),
        new("firewalker", "The Fire Walker", "焔", "Burn that builds. Three Fire and a jar of Oil.",
            ["fire", "fire", "fire", "oil", "armour", "armour", "blade", "blade"], null, "Beat the master on board 4."),
        new("trickster", "The Trickster", "奇", "Fewer stones, more tricks. Starts with Deep Pockets.",
            ["blade", "blade", "blade", "mirror", "echo", "armour", "armour"], "pockets", "Finish a journey."),
    ];

    public static TravellerInfo? Traveller(string? id) => Travellers.FirstOrDefault(t => t.Id == id);

    /// <summary>The highest heat: every step up makes enemies hit as if one board further on, and boards 15% tougher.</summary>
    public const int MaxHeat = 5;

    public static MerchantInfo? Merchant(string? id) => Merchants.FirstOrDefault(m => m.Id == id);
    public static EditionInfo? Edition(string? id) => Editions.FirstOrDefault(e => e.Id == id);

    /// <summary>The bag every run starts with, like a starting deck: plain Blades and Armour, and one Venom.</summary>
    public static readonly IReadOnlyList<string> StartingBag =
        [.. Enumerable.Repeat("blade", 4), .. Enumerable.Repeat("armour", 3), "venom"];

    /// <summary>How hard the enemy stones hit on a board: they get stronger as the journey goes on.</summary>
    public static (int Oni, int Snake, int Ember, int Guard, int Priest) EnemyPower(int board) =>
        (2 + board, 1 + board / 4, 1 + board / 2, 3 + board, 3 + 2 * board);

    /// <summary>What an enemy stone does on this board, with its numbers.</summary>
    public static string EnemyText(string kind, int board)
    {
        var p = EnemyPower(board);
        return kind switch
        {
            "oni" => $"Hits you for {p.Oni} when you pick it up.",
            "snake" => $"Poisons you for {p.Snake}: you take {p.Snake} every time a stone is picked up, for the rest of the path. Armour doesn’t help.",
            "ember" => $"Burns you for {p.Ember}, and {p.Ember} more for every Ember right before it. Burn hurts every time a stone is picked up, and dies down by 1 after other stones.",
            "guard" => $"+{p.Guard} armour for the board: it takes your damage and burn before the board’s health does (not poison).",
            "priest" => $"Heals the board for {p.Priest}, from 0 if it’s already down.",
            "spider" => "Webs the stone picked up after it: that stone doesn’t fire at all.",
            "kappa" => "Takes away all poison and burn on the board.",
            _ => Stone(kind)?.Text ?? "",
        } + " While enemies wait on the board, you lose 1 health every time a stone is picked up.";
    }

    /// <summary>What an enemy will do, in a word or two, for its badge on the board.</summary>
    public static string EnemyIntent(string kind, int board)
    {
        var p = EnemyPower(board);
        return kind switch
        {
            "oni" => $"hits {p.Oni}",
            "snake" => $"poison {p.Snake}",
            "ember" => $"burn {p.Ember}",
            "guard" => $"armour {p.Guard}",
            "priest" => $"heals {p.Priest}",
            "spider" => "webs next",
            "kappa" => "washes",
            _ => "",
        };
    }

    public static StoneInfo? Stone(string id) => Stones.FirstOrDefault(s => s.Id == id);
    public static CharmInfo? Charm(string id) => Charms.FirstOrDefault(c => c.Id == id);
    public static MasterInfo? Master(string? id) => Masters.FirstOrDefault(m => m.Id == id);

    /// <summary>What the shop and the free gifts can offer: your kinds of stone.</summary>
    public static IReadOnlyList<StoneInfo> ForSale => Stones.Where(s => !s.Enemy).ToList();
    public static IReadOnlyList<string> Enemies => Stones.Where(s => s.Enemy).Select(s => s.Id).ToList();

    /// <summary>The kinds of enemy a board can have: a few at first, more as the journey goes on.</summary>
    public static IReadOnlyList<string> EnemiesOn(int board) => board switch
    {
        1 => ["oni"],
        2 => ["oni", "guard", "snake"],
        <= 4 => ["oni", "guard", "snake", "priest", "ember", "spider"],
        _ => Enemies,
    };
}
