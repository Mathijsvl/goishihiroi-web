# Player statistics: Azure setup

The site records anonymous play events (a random player id, no name or IP) and shows them on
**https://www.goishihiroi.com/stats**, behind a password. Without the settings below the site works
exactly as before, just without statistics.

Cost: the **Azure SQL Database free offer** is €0. It includes 32 GB of storage and a monthly
compute allowance. The site saves events in one batch every 6 hours, so the database is
asleep most of the time and stays well within the allowance.

## 1. Create the database (portal)

1. **Create a resource → SQL Database**.
2. Resource group: `rg-goishihiroi`. Database name: `goishihiroi`.
3. Server: **Create new**, e.g. `sql-goishihiroi`. Location: **North Europe** (or Sweden Central /
   Germany West Central). West Europe often refuses new SQL servers ("Your subscription does not have
   access to create a server in the selected region"). The distance doesn't matter: the site only
   writes every few hours.
   Authentication: **Use Microsoft Entra-only authentication**, and set yourself as the Entra admin.
4. Apply the **free database offer** (the banner at the top), and choose
   **"Auto-pause the database until next month"** when the free limit is used up, so it can never bill.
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

Save (the app restarts). The tables are created with the first batch of events.

## Good to know

- **Delay:** the stats page runs up to 6 hours behind (setting `Stats__SaveEveryMinutes`, default 360).
  Lower is fresher but wakes the database more often.
- **First open of /stats** may say the database is waking up: refresh after a minute.
- **Deploys and restarts** don't lose events: unsaved ones are kept in a file on the app's disk and
  picked up again at the next start.
- **Locally** the site uses SQL Server LocalDB (see `appsettings.Development.json`), saves every
  6 seconds, and the /stats password is `dev`.
