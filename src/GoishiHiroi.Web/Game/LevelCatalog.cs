using System.Text.Json;

namespace GoishiHiroi.Web.Game;

/// <summary>
/// A series of levels, e.g. the main campaign. Level numbers are the order in the file.
/// Every level has its own board size (taken from its rows), so the board can grow as you go.
/// </summary>
public sealed record LevelPack(string Id, string Name, IReadOnlyList<Level> Levels)
{
    public int Count => Levels.Count;

    public Level? Get(int levelId) => levelId >= 1 && levelId <= Levels.Count ? Levels[levelId - 1] : null;
}

/// <summary>
/// Loads every pack file in Levels/ once at startup (Levels/main.json, …).
/// The folder lives outside wwwroot, so players only ever receive a level they've unlocked.
/// </summary>
public sealed class LevelCatalog(IReadOnlyList<LevelPack> packs)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteJson = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep ’ and — readable
    };

    /// <summary>The main campaign first, then the other packs by name.</summary>
    public IReadOnlyList<LevelPack> Packs { get; } = packs
        .OrderBy(p => p.Id.Equals("main", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
        .ThenBy(p => p.Id, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public LevelPack? GetPack(string id) =>
        Packs.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Loads every valid pack in the folder. A file that isn't a valid pack is skipped and reported
    /// through <paramref name="skipped"/> rather than taking the whole site down. (A deployment can
    /// leave old files behind, such as the levels.json from before the campaign.)
    /// </summary>
    public static LevelCatalog LoadFromDirectory(string directory, Action<string, Exception>? skipped = null)
    {
        var packs = new List<LevelPack>();
        foreach (var file in Directory.GetFiles(directory, "*.json"))
        {
            try { packs.Add(LoadPack(file)); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException or NotSupportedException)
            {
                skipped?.Invoke(file, ex);
            }
        }

        if (packs.Count == 0) throw new InvalidDataException($"No valid level packs found in {directory}.");
        return new LevelCatalog(packs);
    }

    public static LevelPack LoadPack(string path)
    {
        var id = Path.GetFileNameWithoutExtension(path);
        PackFile file;
        using (var stream = File.OpenRead(path))
            file = JsonSerializer.Deserialize<PackFile>(stream, Json) ?? throw new InvalidDataException($"{id}: empty file.");

        var levels = file.Levels
            .Select((l, i) => Level.FromRows(i + 1, l.Rows, string.IsNullOrWhiteSpace(l.Tip) ? null : l.Tip, l.Score))
            .ToList();

        if (levels.Count == 0) throw new InvalidDataException($"{id}: no levels.");
        foreach (var level in levels.Where(l => l.Size is < 3 or > Difficulty.MaxSize))
            throw new InvalidDataException($"{id}: level {level.Id} is {level.Size}×{level.Size}; boards from 3×3 to {Difficulty.MaxSize}×{Difficulty.MaxSize} are supported.");

        return new LevelPack(id, file.Name ?? id, levels);
    }

    /// <summary>Writes a pack back in the readable one-row-per-line format.</summary>
    public static void SavePack(string path, LevelPack pack)
    {
        using var w = new StreamWriter(path);
        w.WriteLine("{");
        w.WriteLine($"  \"name\": {JsonSerializer.Serialize(pack.Name, WriteJson)},");
        w.WriteLine("  \"levels\": [");
        for (int i = 0; i < pack.Levels.Count; i++)
        {
            var level = pack.Levels[i];
            w.WriteLine($"    {{ // {level.Id} · {level.Size}×{level.Size}");
            if (level.Tip is not null) w.WriteLine($"      \"tip\": {JsonSerializer.Serialize(level.Tip, WriteJson)},");
            if (level.Score is { } score) w.WriteLine($"      \"score\": {score.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)},");
            w.WriteLine("      \"rows\": [");
            var rows = level.ToRows();
            for (int r = 0; r < rows.Length; r++)
                w.WriteLine($"        \"{rows[r]}\"{(r < rows.Length - 1 ? "," : "")}");
            w.WriteLine("      ]");
            w.WriteLine($"    }}{(i < pack.Levels.Count - 1 ? "," : "")}");
        }
        w.WriteLine("  ]");
        w.WriteLine("}");
    }

    private sealed record PackFile(string? Name, List<LevelEntry> Levels);
    private sealed record LevelEntry(List<string> Rows, string? Tip, double? Score);
}
