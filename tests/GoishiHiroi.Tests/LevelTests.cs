using GoishiHiroi.Web.Game;

namespace GoishiHiroi.Tests;

public class LevelTests
{
    private static readonly LevelCatalog Catalog = LevelCatalog.LoadFromFile(
        Path.Combine(AppContext.BaseDirectory, "Levels", "levels.json"));

    public static TheoryData<int> LevelIds()
    {
        var data = new TheoryData<int>();
        foreach (var level in Catalog.All) data.Add(level.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(LevelIds))]
    public void Every_level_can_be_solved(int id)
    {
        var level = Catalog.Get(id)!;
        var solution = Solver.Solve(level);

        Assert.NotNull(solution);
        Assert.True(Rules.IsValidSolution(level, solution));
    }

    [Fact]
    public void Levels_are_unique()
    {
        var duplicates = Catalog.All
            .GroupBy(l => string.Join(';', l.Stones.OrderBy(s => s.Y).ThenBy(s => s.X)))
            .Where(g => g.Count() > 1)
            .Select(g => string.Join(" = ", g.Select(l => l.Id)))
            .ToList();

        Assert.True(duplicates.Count == 0, "Duplicate levels: " + string.Join(", ", duplicates));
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
}
