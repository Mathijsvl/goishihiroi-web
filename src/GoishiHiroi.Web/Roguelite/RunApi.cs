using System.Collections.Concurrent;
using System.Security.Cryptography;
using GoishiHiroi.Web.Dev;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;

namespace GoishiHiroi.Web.Roguelite;

/// <summary>
/// The runs in progress, one per player, in memory. Fine while it's dev only: a restart (deploy)
/// ends the runs, which just means starting a new one. For real players this moves to the database.
/// </summary>
public sealed class RunStore
{
    private readonly ConcurrentDictionary<Guid, Run> _runs = new();

    public Run? Get(Guid player) => _runs.GetValueOrDefault(player);
    public Run Start(Guid player) => _runs[player] = new Run(RandomNumberGenerator.GetInt32(int.MaxValue));
    public void End(Guid player) => _runs.TryRemove(player, out _);
}

/// <summary>
/// The roguelite's API, under /api/run. Only answers in dev mode (anyone else gets 404, as if it
/// doesn't exist). Every answer is the whole run as the page should show it.
/// </summary>
public static class RunApi
{
    public static void MapRunApi(this IEndpointRouteBuilder app)
    {
        var run = app.MapGroup("/api/run").RequireRateLimiting("run").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            return http.RequestServices.GetRequiredService<DevMode>().IsOn(http) ? await next(context) : Results.NotFound();
        });

        // GET  /api/run              → the run in progress, or { run: null }
        // POST /api/run/start        → a new journey
        // POST /api/run/preview      → the score a turn would get, without playing it (the live score)
        // POST /api/run/play         → plays a turn: { lifts: [{x,y}], places: [{stone,x,y}], moves: [{x,y}] }
        // POST /api/run/gift         → takes one of the free stones in the teahouse: { slot }
        // POST /api/run/buy          → { slot }
        // POST /api/run/sell         → a charm: { id }
        // POST /api/run/remove       → a stone out of the bag: { stone }
        // POST /api/run/reroll       → new offers in the teahouse
        // POST /api/run/continue     → leave the teahouse for the next board
        // POST /api/run/abandon      → ends the run

        run.MapGet("/", (HttpContext http, RunStore runs, IProgressStore store) =>
            Results.Ok(new { run = Dto(runs.Get(store.Load(http).PlayerId)) }));

        run.MapPost("/start", (HttpContext http, RunStore runs, IProgressStore store) =>
            Results.Ok(new { run = Dto(runs.Start(store.Load(http).PlayerId)) }));

        run.MapPost("/abandon", (HttpContext http, RunStore runs, IProgressStore store) =>
        {
            runs.End(store.Load(http).PlayerId);
            return Results.Ok(new { run = (RunDto?)null });
        });

        run.MapPost("/preview", (TurnRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r =>
            {
                var (result, error) = r.Preview(body.ToTurn());
                return result is null ? Fail(error!) : Results.Ok(new { result });
            }));

        run.MapPost("/play", (TurnRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r =>
            {
                var (result, error) = r.Play(body.ToTurn());
                return result is null ? Fail(error!) : Results.Ok(new { result, run = Dto(r) });
            }));

        run.MapPost("/gift", (SlotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.TakeGift(body.Slot))));

        run.MapPost("/buy", (SlotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Buy(body.Slot))));

        run.MapPost("/sell", (SellRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Sell(body.Id ?? ""))));

        run.MapPost("/remove", (RemoveRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.RemoveStone(body.Stone))));

        run.MapPost("/reroll", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Reroll())));

        run.MapPost("/continue", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Continue())));
    }

    /// <summary>Runs an action on the player's run, one request at a time.</summary>
    private static IResult With(HttpContext http, RunStore runs, IProgressStore store, Func<Run, IResult> action)
    {
        if (runs.Get(store.Load(http).PlayerId) is not { } r) return Results.NotFound(new { error = "No journey in progress." });
        lock (r) return action(r);
    }

    private static IResult Answer(Run r, string? error) => error is null ? Results.Ok(new { run = Dto(r) }) : Fail(error);
    private static IResult Fail(string error) => Results.BadRequest(new { error });

    // ---------------------------------------------------------------- what the page gets

    private static RunDto? Dto(Run? r)
    {
        if (r is null) return null;
        var b = r.Board!;
        var master = Catalog.Master(b.Master);
        StoneDto Stone(int id, int? x = null, int? y = null)
        {
            var s = r.Stone(id)!;
            return new StoneDto(s.Id, s.Kind, s.Grow, x, y);
        }

        return new RunDto(
            r.Phase.ToString().ToLowerInvariant(), r.BoardNumber, Run.Boards, r.Coins, r.Seed,
            r.Charms.Select(id => Charm(id, Run.SellPrice(id))).ToArray(), Run.CharmSlots,
            r.Bag.Select(s => new StoneDto(s.Id, s.Kind, s.Grow, null, null)).OrderBy(s => s.Kind).ToArray(), r.DrawPile.Count,
            new BoardDto(
                b.Number, b.Size, b.Target, b.Score, b.PathsLeft, b.PathsTotal, b.LiftsLeft,
                b.Stones.Select(kv => Stone(kv.Value, kv.Key.X, kv.Key.Y))
                    .Concat(b.Rocks.Select(c => new StoneDto(0, Catalog.Rock, 0, c.X, c.Y))).ToArray(),
                b.Hand.Select(id => Stone(id)).ToArray(),
                master is null ? null : new MasterDto(master.Name, master.Text),
                b.Master == "mountain", b.Master == "thin"),
            r.Phase == RunPhase.Shop
                ? new ShopDto(
                    r.Gifts.Select((id, i) => new OfferDto(i, "stone", StoneItem(id), 0, r.GiftTaken)).ToArray(),
                    r.Shop.Select((o, i) => new OfferDto(i, o.Kind, o.Kind == "charm" ? Charm(o.Id, o.Price) : StoneItem(o.Id), o.Price, o.Sold)).ToArray(),
                    r.RerollCost, Run.RemoveCost, r.RemovedThisVisit, r.LastReward)
                : null,
            new SummaryDto(r.TotalScore, r.BestPath, r.BoardsWon, r.Clears),
            Kinds);

        static ItemDto StoneItem(string id)
        {
            var s = Catalog.Stone(id)!;
            return new ItemDto(s.Id, s.Name, s.Kanji, s.Text, s.Rarity.ToString().ToLowerInvariant(), s.Price);
        }
    }

    private static ItemDto Charm(string id, int price)
    {
        var c = Catalog.Charm(id)!;
        return new ItemDto(c.Id, c.Name, c.Kanji, c.Text, c.Rarity.ToString().ToLowerInvariant(), price);
    }

    /// <summary>What every kind of stone is, for the page to draw and explain.</summary>
    private static readonly Dictionary<string, KindDto> Kinds = Catalog.Stones
        .Select(s => new KindDto(s.Id, s.Name, s.Kanji, s.Text))
        .Append(new KindDto(Catalog.Rock, "Rock", "岩", "Can’t be picked up, and blocks the line."))
        .ToDictionary(k => k.Id);

    private sealed record Spot(int X, int Y);
    private sealed record PlaceRequest(int Stone, int X, int Y);
    private sealed record TurnRequest(Spot[]? Lifts, PlaceRequest[]? Places, Spot[]? Moves)
    {
        public Turn ToTurn() => new(
            (Lifts ?? []).Select(s => new Cell(s.X, s.Y)).ToArray(),
            (Places ?? []).Select(p => new Placement(p.Stone, new Cell(p.X, p.Y))).ToArray(),
            (Moves ?? []).Select(s => new Cell(s.X, s.Y)).ToArray());
    }
    private sealed record SlotRequest(int Slot);
    private sealed record SellRequest(string? Id);
    private sealed record RemoveRequest(int Stone);

    // Phase: board, shop, won or lost.
    private sealed record RunDto(string Phase, int Board, int Boards, int Coins, int Seed,
        ItemDto[] Charms, int CharmSlots, StoneDto[] Bag, int InBag, BoardDto Field, ShopDto? Shop, SummaryDto Summary,
        Dictionary<string, KindDto> Kinds);
    private sealed record BoardDto(int Number, int Size, long Target, long Score, int PathsLeft, int PathsTotal, int LiftsLeft,
        StoneDto[] Stones, StoneDto[] Hand, MasterDto? Master, bool OnlyLeft, bool NoTurnMult);
    // A stone you own (id, kind, a Snowball's growth), with where it is on the board. Rocks have id 0.
    private sealed record StoneDto(int Id, string Kind, int Grow, int? X, int? Y);
    private sealed record KindDto(string Id, string Name, string Kanji, string Text);
    private sealed record MasterDto(string Name, string Text);
    // Tag: the rarity.
    private sealed record ItemDto(string Id, string Name, string Kanji, string Text, string Tag, int Price);
    private sealed record ShopDto(OfferDto[] Gifts, OfferDto[] Offers, int RerollCost, int RemoveCost, bool Removed, string? Reward);
    private sealed record OfferDto(int Slot, string Kind, ItemDto Item, int Price, bool Sold);
    private sealed record SummaryDto(long TotalScore, long BestPath, int BoardsWon, int Clears);
}
