# Player statistics: Azure setup

The site records anonymous play events (a random player id, no name or IP) and shows them on
**https://www.goishihiroi.com/stats**, behind a password. Without the settings below the site works
exactly as before, just without statistics.

Cost: the database runs on the **Basic tier** (5 DTU, 2 GB): about €4–5 a month, always on, never
pauses. (The free serverless offer also works, at €0, but it sleeps when idle; then leave
`Stats__SaveEveryMinutes` at its default of 6 hours so it isn't woken all day.)

## 1. Create the database (portal)

1. **Create a resource → SQL Database**.
2. Resource group: `rg-goishihiroi`. Database name: `goishihiroi`.
3. Server: **Create new**, e.g. `sql-goishihiroi`. Location: **North Europe** (or Sweden Central /
   Germany West Central). West Europe often refuses new SQL servers ("Your subscription does not have
   access to create a server in the selected region"). The distance doesn't matter: the site only
   writes every few hours.
   Authentication: **Use Microsoft Entra-only authentication**, and set yourself as the Entra admin.
4. **Compute + storage → Configure database**: service tier **Basic** (DTU-based), 2 GB.
   (Don't apply the free offer banner for this setup.)
5. Networking: **Public endpoint**, **Allow Azure services and resources to access this server: Yes**.
   Add your current client IP too (for the query editor). Create.

## 2. Let the website sign in without a password (managed identity)

1. App Service `app-goishihiroi` → **Identity** → System assigned → **On** → Save.
2. Database `goishihiroi` → **Query editor** (sign in with Entra) and run:

   ```sql
   CREATE USER [app-goishihiroi] FROM EXTERNAL PROVIDER;
   ALTER ROLE db_owner ADD MEMBER [app-goishihiroi]; -- the site creates/updates its own tables
   ```

## 3. Settings on the App Service

App Service → **Settings → Environment variables**:

| Tab | Name | Value |
|---|---|---|
| Connection strings | `Game` (type **SQLAzure**) | `Server=tcp:sql-goishihiroi.database.windows.net,1433;Database=goishihiroi;Authentication=Active Directory Managed Identity;Encrypt=True;` |
| App settings | `Stats__Password` | a long password of your choice, for the /stats page |
| App settings | `Stats__SaveEveryMinutes` | `5` (Basic tier never sleeps, so save often) |

Save (the app restarts). The tables are created with the first batch of events.

## Good to know

- **Delay:** the stats page runs up to `Stats__SaveEveryMinutes` behind (default 360 = 6 hours).
- **Username** for /stats: anything; only the password is checked.
- **Deploys and restarts** don't lose events: unsaved ones are kept in a file on the app's disk and
  picked up again at the next start.
- **Locally** the site uses SQL Server LocalDB (see `appsettings.Development.json`), saves every
  6 seconds, and the /stats password is `dev`.

## If /stats shows an error

The page shows the database's own error message. The usual ones:

| Message contains | Fix |
|---|---|
| `Login failed for user '<token-identified principal>'` | Step 2: the `CREATE USER [app-goishihiroi] FROM EXTERNAL PROVIDER` wasn't run, or not in the `goishihiroi` database (the query editor must be on that database, not `master`). |
| `Cannot open server ... requested by the login. Client with IP address ... is not allowed` | SQL server → **Networking**: tick **Allow Azure services and resources to access this server**, and save. |
| `ManagedIdentityCredential authentication unavailable` | Step 2.1: the App Service's **system-assigned identity** isn't switched on. |
| `A network-related or instance-specific error` / `server was not found` | The server name in the `Game` connection string is wrong. |
| `CREATE TABLE permission denied` | Step 2: the `ALTER ROLE db_owner ADD MEMBER ...` line wasn't run. |
