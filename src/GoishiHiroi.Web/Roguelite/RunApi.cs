using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using GoishiHiroi.Web.Dev;
using GoishiHiroi.Web.Game;
using GoishiHiroi.Web.Progress;

namespace GoishiHiroi.Web.Roguelite;

/// <summary>
/// The runs in progress, one per player, in memory. Fine while it's dev only: a restart (deploy)
/// ends the runs, which just means starting a new one. For real players this moves to the database.
/// </summary>
public sealed class RunStore(IDataProtectionProvider dataProtection, IHostEnvironment env)
{
    private const string RecordsCookie = "gh_dochu";
    private readonly IDataProtector _protector = dataProtection.CreateProtector("GoishiHiroi.Dochu.Records.v1");
    private readonly ConcurrentDictionary<Guid, Run> _runs = new();
    private readonly ConcurrentDictionary<Guid, Records> _records = new();

    public Run? Get(Guid player) => _runs.GetValueOrDefault(player);
    public Run Start(Guid player, string traveller = "ronin", int heat = 0) =>
        _runs[player] = new Run(RandomNumberGenerator.GetInt32(int.MaxValue), traveller, heat);
    public void End(Guid player) => _runs.TryRemove(player, out _);

    /// <summary>What you've done over all your journeys. Kept in memory, and in an encrypted cookie so a restart keeps it.</summary>
    public Records RecordsOf(Guid player) => _records.GetOrAdd(player, _ => new Records());

    public Records RecordsOf(HttpContext http, Guid player) => _records.GetOrAdd(player, _ =>
    {
        if (!http.Request.Cookies.TryGetValue(RecordsCookie, out var value) || string.IsNullOrEmpty(value)) return new Records();
        try { return JsonSerializer.Deserialize<Records>(_protector.Unprotect(value)) ?? new Records(); }
        catch { return new Records(); } // tampered with, or an old key: start fresh
    });

    public void SaveRecords(HttpContext http, Records records) =>
        http.Response.Cookies.Append(RecordsCookie, _protector.Protect(JsonSerializer.Serialize(records)), new CookieOptions
        {
            HttpOnly = true,
            Secure = !env.IsDevelopment() || http.Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            MaxAge = TimeSpan.FromDays(400),
            Path = "/",
        });
}

public sealed record JourneyEntry(string Traveller, int Heat, int Board, bool Won);

/// <summary>Between journeys: how far you got, what's unlocked, the last few journeys.</summary>
public sealed class Records
{
    public int Journeys { get; set; }
    public int Wins { get; set; }
    public int BestBoard { get; set; }
    public int HeatUnlocked { get; set; }   // the highest heat you may choose
    public List<JourneyEntry> History { get; set; } = [];

    /// <summary>Counts a journey that's over (or a board reached), once.</summary>
    public void Note(Run run)
    {
        BestBoard = Math.Max(BestBoard, run.Phase == RunPhase.Won ? Run.Boards + 1 : run.BoardNumber);
        if (run.Recorded || run.Phase is not (RunPhase.Won or RunPhase.Lost)) return;
        run.Recorded = true;
        Journeys++;
        if (run.Phase == RunPhase.Won)
        {
            Wins++;
            HeatUnlocked = Math.Max(HeatUnlocked, Math.Min(run.Heat + 1, Catalog.MaxHeat));
        }
        History.Insert(0, new JourneyEntry(run.Traveller, run.Heat, run.BoardNumber, run.Phase == RunPhase.Won));
        if (History.Count > 8) History.RemoveAt(History.Count - 1);
    }

    public bool Unlocked(string traveller) => traveller switch
    {
        "herbalist" => BestBoard >= 3,
        "firewalker" => BestBoard >= 5,
        "trickster" => Wins >= 1,
        _ => true,
    };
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
        // POST /api/run/place        → puts one of your stones on an empty point: { stone, x, y }
        // POST /api/run/take         → takes one of your stones off the board, back into your hand: { x, y }
        // POST /api/run/step         → picks up the stone at { x, y }: what it did, and how the path ended (if it did)
        // POST /api/run/redraw       → swaps the stones in your hand you haven't placed for new ones
        // POST /api/run/giveup       → ends the path being walked (your wounds stay)
        // POST /api/run/gift         → takes one of the free stones in the teahouse: { slot }
        // POST /api/run/visit        → choose one of the three stops: { id }
        // POST /api/run/buy          → { slot, stone? } (the stone for the polisher and the monk)
        // POST /api/run/preview      → what placing and stepping would do, without doing it: { place, path }
        // POST /api/run/sell         → a charm: { id }
        // POST /api/run/reroll       → new things for sale
        // POST /api/run/continue     → leave the teahouse for the next board
        // POST /api/run/abandon      → ends the run

        run.MapGet("/", (HttpContext http, RunStore runs, IProgressStore store) =>
        {
            var player = store.Load(http).PlayerId;
            return Results.Ok(new { run = Dto(runs.Get(player)), records = RecordsOf(runs.RecordsOf(http, player)) });
        });

        run.MapPost("/start", (StartRequest? body, HttpContext http, RunStore runs, IProgressStore store) =>
        {
            var player = store.Load(http).PlayerId;
            var records = runs.RecordsOf(http, player);
            var traveller = body?.Traveller ?? "ronin";
            if (Catalog.Traveller(traveller) is null || !records.Unlocked(traveller)) return Fail("That traveller isn’t unlocked yet.");
            var heat = body?.Heat ?? 0;
            if (heat < 0 || heat > records.HeatUnlocked) return Fail("That heat isn’t unlocked yet.");
            return Results.Ok(new { run = Dto(runs.Start(player, traveller, heat)), records = RecordsOf(records) });
        });

        run.MapPost("/abandon", (HttpContext http, RunStore runs, IProgressStore store) =>
        {
            runs.End(store.Load(http).PlayerId);
            return Results.Ok(new { run = (RunDto?)null });
        });

        run.MapPost("/place", (PlaceRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Place(body.Stone, new Cell(body.X, body.Y)))));

        run.MapPost("/take", (SpotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Take(new Cell(body.X ?? -1, body.Y ?? -1)))));

        run.MapPost("/step", (SpotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r =>
            {
                var (result, error) = r.Step(new Cell(body.X ?? -1, body.Y ?? -1));
                return result is null ? Fail(error!) : Results.Ok(new { result, run = Dto(r) });
            }));

        run.MapPost("/redraw", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Redraw())));
        // stop the walk here: it scores what it has
        run.MapPost("/giveup", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r =>
            {
                var (result, error) = r.StopWalk();
                return result is null ? Fail(error!) : Results.Ok(new { result, run = Dto(r) });
            }));
        run.MapPost("/gift", (SlotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.TakeGift(body.Slot))));
        run.MapPost("/buy", (SlotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Buy(body.Slot, body.Stone))));
        // what the next steps would do, without doing them: for the preview while walking
        run.MapPost("/preview", (PreviewRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r =>
            {
                var place = (body.Place ?? []).Select(p => (p.Stone, new Cell(p.X, p.Y))).ToList();
                var cells = (body.Path ?? []).Where(c => c.Length == 2).Select(c => new Cell(c[0], c[1])).ToList();
                var (steps, error) = r.Preview(place, cells);
                if (error is not null && steps.Count == 0) return Fail(error);
                var last = steps[^1];
                return Results.Ok(new
                {
                    chips = last.Chips,
                    mult = last.Mult,
                    score = last.Score,
                    ended = last.Ended,
                    steps = steps.Count,
                    error,
                });
            }));
        run.MapPost("/relic", (SlotRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.TakeRelic(body.Slot))));
        run.MapPost("/visit", (SellRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Visit(body.Id ?? ""))));
        run.MapPost("/sell", (SellRequest body, HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Sell(body.Id ?? ""))));
        run.MapPost("/reroll", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Reroll())));
        run.MapPost("/continue", (HttpContext http, RunStore runs, IProgressStore store) =>
            With(http, runs, store, r => Answer(r, r.Continue())));
    }

    /// <summary>Runs an action on the player's run, one request at a time.</summary>
    private static IResult With(HttpContext http, RunStore runs, IProgressStore store, Func<Run, IResult> action)
    {
        var player = store.Load(http).PlayerId;
        if (runs.Get(player) is not { } r) return Results.NotFound(new { error = "No journey in progress." });
        lock (r)
        {
            var answer = action(r);
            var records = runs.RecordsOf(http, player);
            records.Note(r);
            runs.SaveRecords(http, records);
            return answer;
        }
    }

    private static IResult Answer(Run r, string? error) => error is null ? Results.Ok(new { run = Dto(r) }) : Fail(error);
    private static IResult Fail(string error) => Results.BadRequest(new { error });

    // ---------------------------------------------------------------- what the page gets

    private static RunDto? Dto(Run? r)
    {
        if (r is null) return null;
        var b = r.Board!;
        var master = Catalog.Master(b.Master);
        var p = b.Path;

        return new RunDto(
            r.Phase.ToString().ToLowerInvariant(), r.BoardNumber, Run.Boards, r.Coins, r.Seed,
            r.Charms.Select(id => Charm(id, Run.SellPrice(id))).ToArray(), Run.CharmSlots,
            r.Bag.Select(s => new HandDto(s.Id, s.Kind, s.Edition, s.Growth)).OrderBy(s => s.Kind).ToArray(),
            new BoardDto(
                b.Number, b.Size, b.Target, b.Total, b.WalksLeft, b.WalksUsed, r.HandSizeNow, b.RedrawsLeft, r.DrawPile.Count + r.Discards.Count,
                b.Layout.Select(kv => new PieceDto(kv.Key.X, kv.Key.Y, kv.Value.Kind, kv.Value.Stone, !kv.Value.Yours,
                    kv.Value.Stone is { } id ? r.Stone(id)?.Edition : null)).ToArray(),
                b.Hand.Select(id => new HandDto(id, r.Stone(id)!.Kind, r.Stone(id)!.Edition, r.Stone(id)!.Growth)).ToArray(),
                master is null ? null : new MasterDto(master.Name, master.Text),
                p is null ? null : new PathDto(
                    p.Moves.Select(c => new[] { c.X, c.Y }).ToArray(), p.Chips, p.Mult, p.Poison, p.Burn, p.Score, p.Turns)),
            r.Phase == RunPhase.Shop
                ? new ShopDto(
                    r.Gifts.Select((id, i) => new OfferDto(i, "stone", Stone(id), 0, r.GiftTaken, r.GiftEditions.ElementAtOrDefault(i))).ToArray(),
                    r.Shop.Select((o, i) => new OfferDto(i, o.Kind, Item(o), o.Price, o.Sold, null)).ToArray(),
                    r.RerollCost, Run.SmallestBag, r.LastReward,
                    r.Merchants.Select(MerchantOf).ToArray(), r.Merchant is null ? null : MerchantOf(r.Merchant), r.LastDeal,
                    r.Relics.Select((id, i) => new OfferDto(i, "charm", Charm(id, 0), 0, r.RelicTaken, null)).ToArray())
                : null,
            new SummaryDto(r.BoardsWon, r.BestWalk),
            KindsOn(r.TroubleLevel), r.Heat, Catalog.Traveller(r.Traveller)!.Name, r.Levels);
    }

    private static RecordsDto RecordsOf(Records rec) => new(
        rec.Journeys, rec.Wins, rec.BestBoard, rec.HeatUnlocked,
        Catalog.Travellers.Select(t => new TravellerDto(t.Id, t.Name, t.Kanji, t.Text, rec.Unlocked(t.Id), t.Unlock)).ToArray(),
        rec.History.Select(h => new HistoryDto(Catalog.Traveller(h.Traveller)?.Name ?? h.Traveller, h.Heat, h.Board, h.Won)).ToArray());

    private static MerchantDto MerchantOf(string id)
    {
        var m = Catalog.Merchant(id)!;
        return new MerchantDto(m.Id, m.Name, m.Kanji, m.Line, m.Wares.Count > 0);
    }

    private static ItemDto Item(ShopOffer o)
    {
        switch (o.Kind)
        {
            case "charm": return Charm(o.Id, o.Price);
            case "polish":
                var e = Catalog.Edition(o.Id)!;
                return new ItemDto(e.Id, e.Name, e.Kanji, $"Polish one of your stones: {e.Text.ToLowerInvariant()}", "rare", e.Price, "gold");
            case "remove":
                return new ItemDto("remove", "Let a stone go", "捨", "Choose one of your stones below. The monk takes it out of your bag.", "rare", 0, "tricks");
            case "deal":
                var d = Catalog.Deals.First(x => x.Id == o.Id);
                return new ItemDto(d.Id, d.Name, d.Kanji, d.Text, "legendary", d.Price, "gold");
            case "level":
                var k = Catalog.Stone(o.Id)!;
                return new ItemDto(k.Id, $"{k.Name}, level up", k.Kanji, $"Every {k.Name}: {Catalog.LevelUps[k.Id]}, for good.", "rare", 0, k.Family);
            default: return Stone(o.Id);
        }
    }

    private static ItemDto Stone(string id)
    {
        var s = Catalog.Stone(id)!;
        return new ItemDto(s.Id, s.Name, s.Kanji, s.Text, s.Rarity.ToString().ToLowerInvariant(), s.Price, s.Family);
    }

    private static ItemDto Charm(string id, int price)
    {
        var c = Catalog.Charm(id)!;
        return new ItemDto(c.Id, c.Name, c.Kanji, c.Text, c.Rarity.ToString().ToLowerInvariant(), price, c.Family);
    }

    /// <summary>What every kind of stone is, for the page to draw and explain; trouble numbers as on this board.</summary>
    private static Dictionary<string, KindDto> KindsOn(int level) => Catalog.Stones
        .ToDictionary(s => s.Id, s => new KindDto(s.Id, s.Name, s.Kanji, s.Board ? Catalog.BoardText(s.Id, level) : s.Text, s.Family, s.Board,
            s.Board ? Catalog.BoardIntent(s.Id, level) : null));

    private sealed record StartRequest(string? Traveller, int? Heat);
    private sealed record PreviewRequest(PlaceRequest[]? Place, int[][]? Path);
    private sealed record RecordsDto(int Journeys, int Wins, int BestBoard, int HeatUnlocked, TravellerDto[] Travellers, HistoryDto[] History);
    private sealed record TravellerDto(string Id, string Name, string Kanji, string Text, bool Unlocked, string Unlock);
    private sealed record HistoryDto(string Traveller, int Heat, int Board, bool Won);
    private sealed record SpotRequest(int? X, int? Y);
    private sealed record PlaceRequest(int Stone, int X, int Y);
    private sealed record SlotRequest(int Slot, int? Stone);
    private sealed record SellRequest(string? Id);

    // Phase: board, shop, won or lost.
    private sealed record RunDto(string Phase, int Board, int Boards, int Coins, int Seed,
        ItemDto[] Charms, int CharmSlots, HandDto[] Bag, BoardDto Field, ShopDto? Shop, SummaryDto Summary,
        Dictionary<string, KindDto> Kinds, int Heat, string Traveller, Dictionary<string, int> Levels);
    // InBag: the stones still to draw on this board.
    private sealed record BoardDto(int Number, int Size, long Target, long Total, int Walks, int WalksUsed, int HandSize, int Redraws, int InBag,
        PieceDto[] Pieces, HandDto[] Hand,
        MasterDto? Master, PathDto? Path);
    // A stone on the board: Stone is its id in your bag (null for enemy stones).
    // Enemy: one of the board's own stones (a pebble or trouble).
    private sealed record PieceDto(int X, int Y, string Kind, int? Stone, bool Enemy, string? Edition);
    private sealed record HandDto(int Id, string Kind, string? Edition, int Growth);
    private sealed record PathDto(int[][] Moves, double Chips, double Mult, int Poison, int Burn, long Score, int Turns);
    // Intent: what an enemy will do, in a word or two, shown under it on the board.
    private sealed record KindDto(string Id, string Name, string Kanji, string Text, string Family, bool Enemy, string? Intent);
    private sealed record MerchantDto(string Id, string Name, string Kanji, string Line, bool Sells);
    private sealed record MasterDto(string Name, string Text);
    // Tag: the rarity.
    private sealed record ItemDto(string Id, string Name, string Kanji, string Text, string Tag, int Price, string Family);
    private sealed record ShopDto(OfferDto[] Gifts, OfferDto[] Offers, int RerollCost, int SmallestBag, string? Reward,
        MerchantDto[] Merchants, MerchantDto? Merchant, string? Deal, OfferDto[] Relics);
    // Kind: stone, charm, polish (pick a stone of yours) or deal (the fortune teller's).
    private sealed record OfferDto(int Slot, string Kind, ItemDto Item, int Price, bool Sold, string? Edition);
    private sealed record SummaryDto(int BoardsWon, long BestWalk);
}
