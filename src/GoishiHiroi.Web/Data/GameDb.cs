using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace GoishiHiroi.Web.Data;

/// <summary>
/// The game's database (Azure SQL in production, LocalDB when developing).
/// Holds anonymous play events and the daily puzzles; player profiles and purchases can be added later.
/// Change the model → add a migration:
///   dotnet ef migrations add &lt;Name&gt; --project src/GoishiHiroi.Web --output-dir Data/Migrations
/// Migrations are applied automatically when the site starts.
/// </summary>
public sealed class GameDb(DbContextOptions<GameDb> options) : DbContext(options)
{
    public DbSet<PlayEvent> PlayEvents => Set<PlayEvent>();
    public DbSet<DailyPuzzle> DailyPuzzles => Set<DailyPuzzle>();
    public DbSet<RecoveryCode> RecoveryCodes => Set<RecoveryCode>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        var e = model.Entity<PlayEvent>();
        e.Property(x => x.Pack).HasMaxLength(32);
        e.HasIndex(x => x.At);
        e.HasIndex(x => new { x.Pack, x.Level, x.Kind });
        e.HasIndex(x => x.PlayerId);

        var d = model.Entity<DailyPuzzle>();
        d.HasKey(x => x.Day);
        d.Property(x => x.Rows).HasMaxLength(200).IsRequired();

        var r = model.Entity<RecoveryCode>();
        r.HasKey(x => x.Code);
        r.Property(x => x.Code).HasMaxLength(8);
        r.Property(x => x.Pack).HasMaxLength(32).IsRequired();
    }
}

/// <summary>
/// A code made on the statistics page to give a player their levels back, for example after
/// they cleared their browser data. Works once, until <see cref="ExpiresAt"/>.
/// </summary>
public sealed class RecoveryCode
{
    public string Code { get; set; } = "";
    public string Pack { get; set; } = "";
    /// <summary>Levels 1 up to and including this one count as cleared.</summary>
    public int ClearedUpTo { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? UsedAt { get; set; }
}

public enum PlayEventKind
{
    /// <summary>The game page was opened.</summary>
    Visit = 0,
    /// <summary>A level was loaded.</summary>
    LevelOpened = 1,
    /// <summary>A level was cleared (checked by the server).</summary>
    Solved = 2,
    /// <summary>No legal move left with stones remaining.</summary>
    Stuck = 3,
    /// <summary>The player restarted mid-attempt (not after getting stuck).</summary>
    Restarted = 4,
    /// <summary>The player asked for a hint (a good starting stone).</summary>
    Hint = 5,
}

/// <summary>One thing that happened in the game. Anonymous: only a random player id, no IP or name.</summary>
public sealed class PlayEvent
{
    public long Id { get; set; }
    public DateTime At { get; set; } // UTC
    public Guid PlayerId { get; set; }
    public PlayEventKind Kind { get; set; }
    public string? Pack { get; set; }
    public int? Level { get; set; }
    /// <summary>Stones picked up in this attempt.</summary>
    public int? Moves { get; set; }
    /// <summary>Time since the level was opened, in milliseconds (restarts included).</summary>
    public int? ElapsedMs { get; set; }
}

/// <summary>The puzzle of one day. Once stored it never changes: everyone gets the same one, also later in the archive.</summary>
public sealed class DailyPuzzle
{
    public DateOnly Day { get; set; }
    /// <summary>The board as rows of 'o' (stone) and '.' (empty), joined with '/'.</summary>
    public string Rows { get; set; } = "";
    public double Score { get; set; }
    public DateTime CreatedAt { get; set; } // UTC
}

/// <summary>Lets `dotnet ef` create the context without running the website.</summary>
public sealed class GameDbDesignTimeFactory : IDesignTimeDbContextFactory<GameDb>
{
    public GameDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<GameDb>()
        .UseSqlServer(@"Server=(localdb)\MSSQLLocalDB;Database=GoishiHiroi;Trusted_Connection=True")
        .Options);
}
