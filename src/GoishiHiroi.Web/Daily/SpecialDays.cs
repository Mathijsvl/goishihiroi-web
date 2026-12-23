namespace GoishiHiroi.Web.Daily;

/// <summary>
/// A day that gets a little extra in the daily puzzle: its own kanji on the calendar and on the
/// stamp when solved, a short note above the board, and a greeting instead of "Cleared".
/// </summary>
/// <param name="Name">Shown on the calendar (tooltip / screen readers) and in the note.</param>
/// <param name="Kanji">One character, in the style of the game's 済 stamp.</param>
/// <param name="Note">One line above the board, before solving.</param>
/// <param name="Greeting">The title after solving.</param>
public sealed record SpecialDay(string Name, string Kanji, string Note, string Greeting);

/// <summary>
/// Days celebrated in many countries, plus a few Japanese ones (it's a Japanese game) and some
/// playful calendar oddities. All fixed dates or calculated exactly; holidays that depend on
/// moon sightings (like Eid) are left out because their dates aren't certain in advance.
/// </summary>
public static class SpecialDays
{
    // Lunar New Year (Chinese calendar), first day. Extend this table when it runs out.
    private static readonly HashSet<DateOnly> LunarNewYear =
    [
        new(2027, 2, 6), new(2028, 1, 26), new(2029, 2, 13), new(2030, 2, 3), new(2031, 1, 23),
        new(2032, 2, 11), new(2033, 1, 31), new(2034, 2, 19), new(2035, 2, 8), new(2036, 1, 28),
    ];

    /// <summary>The special day on this date, or null. If two fall together, the first listed wins.</summary>
    public static SpecialDay? For(DateOnly day) => (day.Month, day.Day) switch
    {
        (1, 1) => new("New Year’s Day", "福", "A new year, a fresh board. In Japan, the year’s first things are lucky.", "Happy New Year"),
        (12, 31) => new("New Year’s Eve", "晦", "The last puzzle of the year. In Japan this night is Ōmisoka.", "See you next year"),
        (12, 24) => new("Christmas Eve", "灯", "Christmas Eve. Light the candles, then clear the board.", "Merry Christmas Eve"),
        (12, 25) => new("Christmas", "聖", "Christmas Day. Every stone wrapped up?", "Merry Christmas"),
        (2, 14) => new("Valentine’s Day", "愛", "Valentine’s Day. Some paths, like some hearts, only go one way.", "Happy Valentine’s Day"),
        (2, 29) => new("Leap Day", "閏", "29 February: a day that only exists every four years.", "A rare clear"),
        (3, 8) => new("International Women’s Day", "花", "International Women’s Day.", "Happy Women’s Day"),
        (3, 14) => new("Pi Day", "円", "Pi Day: 3/14, and π ≈ 3.14159… Go stones are round too.", "Happy Pi Day"),
        (4, 1) => new("April Fools’ Day", "笑", "April Fools’ Day. This puzzle is real, we promise.", "No joke: cleared"),
        (4, 22) => new("Earth Day", "地", "Earth Day. Leave the board cleaner than you found it.", "Happy Earth Day"),
        (7, 7) => new("Tanabata", "星", "Tanabata, the Japanese star festival: write a wish on a strip of paper.", "May your wish come true"),
        (9, 21) => new("International Day of Peace", "和", "The International Day of Peace.", "Peace be with you"),
        (10, 31) => new("Halloween", "鬼", "Halloween. Don’t let the stones spook you.", "Happy Halloween"),
        _ when LunarNewYear.Contains(day) => new("Lunar New Year", "春", "Lunar New Year: the start of spring in the old calendar.", "Happy Lunar New Year"),
        _ when day == Easter(day.Year) => new("Easter", "卵", "Easter Sunday. Somewhere on this board an egg is hiding. (It isn’t.)", "Happy Easter"),
        _ when day.Day == 13 && day.DayOfWeek == DayOfWeek.Friday => new("Friday the 13th", "謎", "Friday the 13th. Unlucky? Not for you.", "Luck had nothing to do with it"),
        _ => null,
    };

    /// <summary>Western Easter Sunday (the Anonymous Gregorian algorithm).</summary>
    public static DateOnly Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, dayOfMonth = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, dayOfMonth);
    }
}
