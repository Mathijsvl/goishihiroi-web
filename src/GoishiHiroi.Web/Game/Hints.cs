using System.Collections.Concurrent;

namespace GoishiHiroi.Web.Game;

/// <summary>
/// The hint for a level: a starting stone from which the board can be cleared. Worked out by
/// the solver the first time someone asks, then remembered. Only this one stone is ever sent
/// to the browser, never the rest of the solution.
/// </summary>
public sealed class Hints
{
    private readonly ConcurrentDictionary<(string Pack, int Id), Cell?> _starts = new();

    public Cell? Start(string pack, int id, Level level) =>
        _starts.GetOrAdd((pack, id), _ => Solver.Solve(level) is [var first, ..] ? first : null);
}
