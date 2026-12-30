# Goishi Hiroi — 碁石拾い

A web version of the Japanese stone-picking puzzle, for www.goishihiroi.com.

## Run it

```powershell
dotnet run --project src/GoishiHiroi.Web --launch-profile http
```

Open http://localhost:5224. Run the tests with `dotnet test`.

## How it's built

| Part | Where | Notes |
|---|---|---|
| Rules + server check | `src/GoishiHiroi.Web/Game/Rules.cs` | The server re-checks every solution. The browser is never trusted. |
| Solver | `Game/Solver.cs` | Tests use it to prove every level can be solved. |
| Difficulty | `Game/Difficulty.cs` | Scores a level by the chance that random play clears it. Used to order levels from easy to hard. |
| Levels | `Levels/main.json` | The campaign: readable grids (`o` = stone), each level its own board size. Level numbers are the order in the file; levels with a `tip` are the tutorial. Stored outside `wwwroot`, so the browser only ever gets a level the player has unlocked. Extra files in `Levels/` become extra series (e.g. a daily puzzle later). |
| Progress | `Progress/ProgressStore.cs` | Per pack, in an encrypted, HttpOnly cookie (ASP.NET Data Protection). No database yet. Swap `IProgressStore` for a database version later. |
| API | `Program.cs` | `GET /api/progress`, `GET /api/packs/{pack}/levels/{id}`, `POST /api/packs/{pack}/levels/{id}/solve` |
| Statistics | `Stats/`, `Data/`, `Pages/Stats.cshtml` | Anonymous play events (visits, levels opened, stuck, restarts, clears) saved to Azure SQL with EF Core in batches (`Stats__SaveEveryMinutes`). Private page `/stats` behind a password. Setup: [docs/stats-setup.md](docs/stats-setup.md). |
| Daily puzzle | `Daily/` | One generated puzzle per day, the same for everyone, new at midnight Dutch time. Mon Easy 6×6 → Tue/Wed Medium → Thu/Fri Hard → weekend Expert 8×8; never tutorial-easy. Made in the background days ahead (`Daily__DaysAhead`, default 14) and stored in the database, so a day never changes. Past days stay playable from a calendar. Optional `Daily__FirstDay` (e.g. `2026-12-14`) fills the archive back to that date on launch. Preview with `LevelLab daily 2027-01-04 --days 7`. |
| Level tool | `tools/GoishiHiroi.LevelLab` | Design-time only: generate, analyse and add levels. Not part of the website. |
| Front end | `wwwroot/` | Plain HTML, CSS and one JS file: no framework and no Node build. Minified automatically in Production. |

## Security
- Strict Content-Security-Policy (no inline scripts, no third-party hosts), `X-Frame-Options: DENY`, `nosniff`, no `Server` header, HSTS in production.
- Rate limit: 120 API calls per minute per IP.
- Cookies: HttpOnly, Secure and SameSite=Strict. A cookie that has been edited is rejected.

## Levels

The campaign grows the board as you go, in chapters:

| Levels | Board | |
|---|---|---|
| 1–4 | 5 × 5 | Tutorial: each level teaches one rule with a tip above the board |
| 5–10 | 5 × 5 | |
| 11–20 | 6 × 6 | |
| 21–30 | 7 × 7 | |
| 31–50 | 8 × 8 | |
| 51–100 | 9 × 9 | |
| 101+ | 10 × 10, 11 × 11 | Added later (boards up to 11 × 11 work) |

Each chapter runs from easy to hard; a bigger board starts a little easier again. Difficulty is the
chance that someone playing random legal moves clears the level (`Game/Difficulty.cs`).

Players see the score as a label (Easy … Master) next to the level number and in the level list:

| Label | Score | About 1 in … random games wins |
|---|---|---|
| Easy | below 1.5 | 30 or better |
| Medium | 1.5 – 2.5 | 30 – 300 |
| Hard | 2.5 – 3.5 | 300 – 3,000 |
| Expert | 3.5 – 4.5 | 3,000 – 30,000 |
| Master | 4.5 and up | 30,000+ |

The score is stored per level in `main.json` (`"score"`), because analysing big boards is too slow
to do when the site starts. A test checks every stored score; `LevelLab score` recalculates them.

**Published levels never move.** Players' progress is stored by level number, so new levels are only
ever added to the end of `main.json`.

### Making levels (LevelLab)

The tool is for design time only. The site never generates anything, so every player gets the same levels.
Spare levels wait in `tools/GoishiHiroi.LevelLab/pools/` (one file per board size).

```powershell
# invent 10 new 9×9 levels into the 9×9 pool
dotnet run -c Release --project tools/GoishiHiroi.LevelLab -- generate tools/GoishiHiroi.LevelLab/pools/9x9.json --size 9 --count 10 --score 2-4 --minutes 5
```
```powershell
# append 10 of them to the campaign (spread from easy to hard), as levels 51–60
dotnet run -c Release --project tools/GoishiHiroi.LevelLab -- add src/GoishiHiroi.Web/Levels/main.json --take tools/GoishiHiroi.LevelLab/pools/9x9.json:10
```
```powershell
# list the campaign with board sizes and difficulty
dotnet run -c Release --project tools/GoishiHiroi.LevelLab -- analyze src/GoishiHiroi.Web/Levels/main.json
```

Use `-c Release` when the site is running locally (the running site locks the Debug build).
Run `dotnet test` after any change. It fails if a level can't be solved, repeats another (also rotated
or mirrored), or a chapter isn't in easy-to-hard order.
