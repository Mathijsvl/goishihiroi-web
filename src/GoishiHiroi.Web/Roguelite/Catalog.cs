namespace GoishiHiroi.Web.Roguelite;

public enum Rarity { Common, Rare, Legendary }

/// <summary>A kind of stone you can have in your bag. Each one fires when you pick it up.</summary>
public sealed record StoneInfo(string Id, string Name, string Kanji, string Text, Rarity Rarity, int Price);

/// <summary>Always on, from the moment you buy it. At most <see cref="Run.CharmSlots"/>.</summary>
public sealed record CharmInfo(string Id, string Name, string Kanji, string Text, Rarity Rarity, int Price);

/// <summary>The rule a master board adds.</summary>
public sealed record MasterInfo(string Id, string Name, string Text);

/// <summary>Everything that can turn up in a run. The rules for each are in <see cref="PathPlay"/> and <see cref="Run"/>.</summary>
public static class Catalog
{
    /// <summary>Rocks only come with a master board: they can't be picked up and block the line.</summary>
    public const string Rock = "rock";

    public static readonly IReadOnlyList<StoneInfo> Stones =
    [
        new("white", "White stone", "白", "+10 points.", Rarity.Common, 2),
        new("black", "Black stone", "黒", "+2 mult.", Rarity.Common, 3),
        new("echo", "Echo", "響", "Fires the stone before it again.", Rarity.Rare, 5),
        new("snow", "Snowball", "雪", "+5 points. Grows by 5 for the rest of the run each time you pick it up.", Rarity.Rare, 5),
        new("gold", "Gold stone", "金", "×2 mult, but only as the last stone of a path.", Rarity.Rare, 5),
        new("red", "Vermilion stone", "朱", "×1.5 mult.", Rarity.Rare, 6),
        new("lantern", "Lantern", "灯", "+5 points for every stone around it (diagonals too) when you pick it up.", Rarity.Common, 4),
        new("kado", "Corner stone", "角", "×2 mult when your path turned to reach it.", Rarity.Rare, 6),
        new("coin", "Coin stone", "銭", "+2 coins.", Rarity.Common, 3),
    ];

    public static readonly IReadOnlyList<CharmInfo> Charms =
    [
        new("crane", "Crane’s Neck", "鶴", "Every turn in a path gives +2 mult instead of +1.", Rarity.Common, 5),
        new("heavy", "Heavy Stones", "重", "White stones give +10 more points.", Rarity.Common, 5),
        new("hand", "Open Hand", "手", "Two more stones in your hand.", Rarity.Common, 5),
        new("mason", "Stonemason", "石", "Two more lifts on every board.", Rarity.Common, 4),
        new("avalanche", "Avalanche", "崩", "Snowballs grow twice as fast.", Rarity.Common, 4),
        new("first", "First Step", "始", "The first stone of a path fires twice.", Rarity.Rare, 7),
        new("last", "Last Light", "終", "The last stone of a path fires twice.", Rarity.Rare, 7),
        new("long", "Long Walk", "長", "×2 mult for a path of 10 stones or more.", Rarity.Rare, 6),
        new("cat", "Lucky Cat", "猫", "Gold stones work anywhere in a path, not only last.", Rarity.Rare, 7),
        new("abacus", "Abacus", "算", "+1 mult for every 5 coins you have.", Rarity.Rare, 6),
        new("bell", "Temple Bell", "鐘", "One more path on every board.", Rarity.Legendary, 9),
        new("zen", "Zen Garden", "禅", "Clearing the board gives ×10 instead of ×5.", Rarity.Legendary, 9),
        new("shadow", "Long Shadow", "影", "Echoes fire the stone before them twice.", Rarity.Legendary, 10),
    ];

    public static readonly IReadOnlyList<MasterInfo> Masters =
    [
        new("narrow", "Narrow Road", "One path fewer."),
        new("mountain", "Mountain Pass", "Your path may only go straight on or turn left."),
        new("thin", "Thin Air", "Turns give no mult."),
        new("rockfall", "Rockfall", "Six rocks on the board. They can’t be picked up and block the line."),
        new("fog", "Fog", "Only two stones in your hand."),
    ];

    /// <summary>The bag every run starts with: 24 stones.</summary>
    public static readonly IReadOnlyList<string> StartingBag =
        [.. Enumerable.Repeat("white", 10), .. Enumerable.Repeat("black", 8), "echo", "echo", "snow", "snow", "gold", "gold"];

    public static StoneInfo? Stone(string id) => Stones.FirstOrDefault(s => s.Id == id);
    public static CharmInfo? Charm(string id) => Charms.FirstOrDefault(c => c.Id == id);
    public static MasterInfo? Master(string? id) => Masters.FirstOrDefault(m => m.Id == id);
}
