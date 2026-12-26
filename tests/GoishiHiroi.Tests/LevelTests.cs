using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Tests;

public class LevelTests
{
    private static readonly LevelCatalog Catalog = LevelCatalog.LoadFromDirectory(
        Path.Combine(AppContext.BaseDirectory, "Levels"));

    public static TheoryData<string, int> AllLevels()
    {
        var data = new TheoryData<string, int>();
        foreach (var pack in Catalog.Packs)
            foreach (var level in pack.Levels)
                data.Add(pack.Id, level.Id);
        return data;
    }

    public static TheoryData<string> AllPacks()
    {
        var data = new TheoryData<string>();
        foreach (var pack in Catalog.Packs) data.Add(pack.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllLevels))]
    public void Every_level_can_be_solved(string packId, int levelId)
    {
        var level = Catalog.GetPack(packId)!.Get(levelId)!;
        var solution = Solver.Solve(level);

        Assert.NotNull(solution);
        Assert.True(Rules.IsValidSolution(level, solution));
    }

    [Theory]
    [MemberData(nameof(AllLevels))]
    public void The_hint_is_a_start_from_which_the_level_can_be_solved(string packId, int levelId)
    {
        var level = Catalog.GetPack(packId)!.Get(levelId)!;
        var start = new Hints().Start(packId, levelId, level);

        Assert.NotNull(start);
        var solution = Solver.Solve(level, from: start);
        Assert.NotNull(solution);
        Assert.Equal(start, solution[0]);
        Assert.True(Rules.IsValidSolution(level, solution));
    }

    [Fact]
    public void Solving_from_a_cell_without_a_stone_finds_nothing()
    {
        var level = Catalog.Packs[0].Levels[0];
        var empty = Enumerable.Range(0, level.Size).SelectMany(x => Enumerable.Range(0, level.Size).Select(y => new Cell(x, y)))
            .First(c => !level.Stones.Contains(c));
        Assert.Null(Solver.Solve(level, from: empty));
    }

    [Theory]
    [MemberData(nameof(AllPacks))]
    public void No_level_repeats_another_even_rotated_or_mirrored(string packId)
    {
        var duplicates = Catalog.GetPack(packId)!.Levels
            .GroupBy(l => l.ShapeKey())
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(" = ", g.Select(l => l.Id)))
            .ToList();

        Assert.True(duplicates.Count == 0, "Same puzzle: " + string.Join(", ", duplicates));
    }

    [Theory]
    [MemberData(nameof(AllPacks))]
    public void Tutorial_levels_come_first(string packId)
    {
        var levels = Catalog.GetPack(packId)!.Levels;
        var tutorials = levels.TakeWhile(l => l.IsTutorial).Count();

        Assert.All(levels.Skip(tutorials), l => Assert.False(l.IsTutorial, $"Level {l.Id} is a tutorial after normal levels."));
    }

    [Theory]
    [MemberData(nameof(AllPacks))]
    public void Levels_get_harder_within_each_board_size(string packId)
    {
        // The campaign is a series of chapters (5×5, 6×6, …). Each chapter goes from easy to
        // hard; a new, bigger board may start a little easier again. LevelLab 'add' keeps this order.
        var levels = Catalog.GetPack(packId)!.Levels.Where(l => !l.IsTutorial).ToList();

        for (int i = 1; i < levels.Count; i++)
        {
            if (levels[i].Size != levels[i - 1].Size) continue;
            var (before, now) = (levels[i - 1].Score, levels[i].Score);
            Assert.True(now >= before, $"Level {levels[i].Id} (score {now}) is easier than level {levels[i - 1].Id} (score {before}).");
        }
    }

    [Theory]
    [MemberData(nameof(AllLevels))]
    public void Stored_difficulty_score_is_correct(string packId, int levelId)
    {
        // Players see a label (Easy … Master) based on this score. Run `LevelLab score` to fix it.
        var level = Catalog.GetPack(packId)!.Get(levelId)!;

        Assert.NotNull(level.Score);
        Assert.Equal(Math.Round(Difficulty.Analyse(level).Score, 2), level.Score!.Value, precision: 2);
    }
}

public class CatalogTests
{
    [Fact]
    public void A_left_over_file_in_the_old_format_is_skipped_not_fatal()
    {
        var dir = Directory.CreateTempSubdirectory("levels").FullName;
        try
        {
            File.Copy(Path.Combine(AppContext.BaseDirectory, "Levels", "main.json"), Path.Combine(dir, "main.json"));
            File.WriteAllText(Path.Combine(dir, "levels.json"), """[ { "id": 1, "rows": [ "o.o", "...", "..." ] } ]""");

            var skipped = new List<string>();
            var catalog = LevelCatalog.LoadFromDirectory(dir, (file, _) => skipped.Add(Path.GetFileName(file)));

            Assert.Equal(["main"], catalog.Packs.Select(p => p.Id));
            Assert.Equal(["levels.json"], skipped);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}

public class RuleTests
{
    // o . o . o   (a single row of three stones)
    private static readonly Level Row = Level.FromRows(1, ["o.o.o", ".....", ".....", ".....", "....."]);

    [Fact]
    public void Walking_the_row_from_one_end_solves_it() =>
        Assert.True(Rules.IsValidSolution(Row, [new(0, 0), new(2, 0), new(4, 0)]));

    [Fact]
    public void Cannot_jump_over_a_stone() =>
        Assert.False(Rules.IsValidSolution(Row, [new(0, 0), new(4, 0), new(2, 0)]));

    [Fact]
    public void Cannot_reverse_direction() =>
        Assert.False(Rules.IsValidSolution(Row, [new(2, 0), new(4, 0), new(0, 0)]));

    [Fact]
    public void Must_pick_up_every_stone() =>
        Assert.False(Rules.IsValidSolution(Row, [new(0, 0), new(2, 0)]));

    [Fact]
    public void Cannot_move_diagonally()
    {
        var level = Level.FromRows(1, ["o..", ".o.", "..."]);
        Assert.False(Rules.IsValidSolution(level, [new(0, 0), new(1, 1)]));
    }

    [Theory]
    [InlineData(0.0, "Easy")]
    [InlineData(1.49, "Easy")]
    [InlineData(1.5, "Medium")]
    [InlineData(2.5, "Hard")]
    [InlineData(3.5, "Expert")]
    [InlineData(4.5, "Master")]
    [InlineData(9.0, "Master")]
    public void Scores_map_to_labels(double score, string label) =>
        Assert.Equal(label, Difficulty.Label(score));

    [Fact]
    public void Rotated_and_mirrored_layouts_count_as_the_same_puzzle()
    {
        var a = Level.FromRows(1, ["oo.", "...", "..o"]);
        var b = Level.FromRows(2, ["o..", "...", ".oo"]); // a rotated 180°
        var c = Level.FromRows(3, ["o.o", "...", "..o"]);
        Assert.Equal(a.ShapeKey(), b.ShapeKey());
        Assert.NotEqual(a.ShapeKey(), c.ShapeKey());
    }
}
