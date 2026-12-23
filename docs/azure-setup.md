# Deploying to Azure

One-time setup, all in the Azure portal and on GitHub. After this, every push to `main`
is built, tested and deployed by `.github/workflows/deploy.yml`.

GitHub deploys with the web app's **publish profile**, stored as one GitHub secret.
It only grants access to this one web app. Reset it any time from the portal
(web app → Overview → *Reset publish profile*) and update the secret.

Names below are suggestions; use your own if you prefer.

---

## 1. Push the code to GitHub

Create an empty private repo (e.g. `goishihiroi-web`) and push `main`.

## 2. Resource group

Portal → **Resource groups** → Create
- Name: `rg-goishihiroi`
- Region: **West Europe**

## 3. Web App

Portal → **Create a resource** → **Web App**
- Resource group: `rg-goishihiroi`
- Name: `app-goishihiroi`
- Secure unique default hostname: leave **on**. Azure then gives the app a hostname like
  `app-goishihiroi-<random>.<region>-01.azurewebsites.net`. Copy the exact value from the
  web app's **Overview → Default domain**; it is used for the first deploy and the DNS step.
- Publish: **Code**
- Runtime stack: **.NET 10 (LTS)**
- Operating system: **Linux**
- Region: **West Europe**
- Pricing plan: create new `asp-goishihiroi`, size **Basic B1**
  (Free F1 does not support a custom domain with HTTPS)
- Deployment tab: leave GitHub Actions **disabled** (we bring our own workflow)
- Monitoring: Application Insights optional (can add later)

After it's created, open the web app:

**Settings → Configuration → General settings**
- HTTPS Only: **On**
- Minimum TLS version: **1.2**
- HTTP version: **2.0**
- Always on: **On**
- SCM Basic Auth Publishing: **On** (the publish profile needs it)
- FTP Basic Auth Publishing: **Off**
- FTP state: **Disabled**

## 4. Publish profile

Web app → **Overview** → **Download publish profile**. Keep the file private; it's a password
for deploying this app. Delete it from your Downloads folder once it's in GitHub.

## 5. GitHub environment

GitHub repo → **Settings → Environments** → New environment `production`
- Optional: *Required reviewers* = yourself (each deploy then waits for your click)
- Deployment branches: **Selected branches** → `main`

Environment **secret**:
- `AZURE_WEBAPP_PUBLISH_PROFILE` = the full contents of the downloaded `.PublishSettings` file

Environment **variable**:
- `AZURE_WEBAPP_NAME` = `app-goishihiroi`

## 6. First deploy

Push to `main` (or GitHub → Actions → *Build and deploy* → Run workflow).
When it's green, open `https://<default domain>` (the hostname from the web app's Overview page).

## 7. Custom domain (goishihiroi.com at TransIP)

Web app → **Settings → Custom domains** → Add custom domain
- Domain provider: All other domain services
- TLS/SSL certificate: **App Service Managed Certificate**
- Domain: `www.goishihiroi.com`

The portal shows the DNS records to create. In the TransIP control panel → domain → **DNS**:

| Name | Type | Value |
|---|---|---|
| `www` | CNAME | *(the full default domain from Overview, e.g. `app-goishihiroi-abc123.westeurope-01.azurewebsites.net.`)* |
| `asuid.www` | TXT | *(verification ID shown in the portal)* |

Validate and add. Repeat for the bare domain `goishihiroi.com`:

| Name | Type | Value |
|---|---|---|
| `@` | A | *(IP address shown in the portal)* |
| `asuid` | TXT | *(same verification ID)* |

Remove any old `@`/`www` records that point to the TransIP hosting first.
DNS can take from minutes up to a few hours.

## 8. Cost guard

Subscription → **Cost Management → Budgets** → add a monthly budget (e.g. €20) with an e-mail alert.
B1 Linux costs roughly €12–13 per month.

---

## Later
- **Password-less deploys (OIDC):** a managed identity with a GitHub federated credential was tried
  first. Azure kept rejecting GitHub's new ID-based subject
  (`repo:Owner@id/repo@id:environment:production`) with AADSTS7002138, even though the
  client ID, subject, issuer and audience all matched exactly. Retry once that format is handled,
  or with GitHub's ID-only subject template (`repository_owner_id:…:repository_id:…:environment:…`).
- **Scaling out to more than one instance:** move the Data Protection keys from `/home` to Blob Storage + Key Vault.
- **Monitoring:** add Application Insights.
- **Staging slot:** needs the Standard (S1) tier.
