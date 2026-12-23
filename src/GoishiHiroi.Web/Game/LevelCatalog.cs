using System.Text.Json;

namespace GoishiHiroi.Web.Game;

/// <summary>
/// Loads Levels/levels.json once at startup. The file lives outside wwwroot,
/// so players only ever receive the single level they're allowed to play.
/// </summary>
public sealed class LevelCatalog
{
    private readonly Dictionary<int, Level> _levels;

    public LevelCatalog(IReadOnlyList<Level> levels)
    {
        _levels = levels.ToDictionary(l => l.Id);
        Count = levels.Count;
    }

    public int Count { get; }

    public Level? Get(int id) => _levels.GetValueOrDefault(id);

    public IEnumerable<Level> All => _levels.Values.OrderBy(l => l.Id);

    public static LevelCatalog LoadFromFile(string path)
    {
        using var stream = File.OpenRead(path);
        var raw = JsonSerializer.Deserialize<List<LevelFile>>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                  ?? throw new InvalidDataException("levels.json is empty.");

        var levels = raw.Select(r => Level.FromRows(r.Id, r.Rows)).OrderBy(l => l.Id).ToList();

        for (int i = 0; i < levels.Count; i++)
            if (levels[i].Id != i + 1)
                throw new InvalidDataException($"Level ids must run 1..n without gaps (found {levels[i].Id} at position {i + 1}).");

        return new LevelCatalog(levels);
    }

    private sealed record LevelFile(int Id, List<string> Rows);
}
