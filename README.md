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
| Levels | `Levels/levels.json` | Readable 8×8 grids (`o` = stone). Stored outside `wwwroot`, so the browser only ever gets a level the player has unlocked. |
| Progress | `Progress/ProgressStore.cs` | An encrypted, HttpOnly cookie (ASP.NET Data Protection). No database yet. Swap `IProgressStore` for a database version later. |
| API | `Program.cs` | `GET /api/progress`, `GET /api/levels/{id}`, `POST /api/levels/{id}/solve` |
| Front end | `wwwroot/` | Plain HTML, CSS and one JS file: no framework and no Node build. Minified automatically in Production. |

## Security
- Strict Content-Security-Policy (no inline scripts, no third-party hosts), `X-Frame-Options: DENY`, `nosniff`, no `Server` header, HSTS in production.
- Rate limit: 120 API calls per minute per IP.
- Cookies: HttpOnly, Secure and SameSite=Strict. A cookie that has been edited is rejected.

## Adding levels
Add an entry to `Levels/levels.json` with the next id. Then run `dotnet test`. The tests fail if a level can't be solved or is a copy of another level.
