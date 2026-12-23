# Deploying to Azure

One-time setup, all in the Azure portal and on GitHub. After this, every push to `main`
is built, tested and deployed by `.github/workflows/deploy.yml`.

Nothing in this setup stores a password: GitHub logs in to Azure with OpenID Connect,
and its identity may only deploy to this one web app.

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
- Name: `app-goishihiroi` (gives `app-goishihiroi.azurewebsites.net`; must be globally unique)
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
- SCM Basic Auth Publishing: **Off**
- FTP Basic Auth Publishing: **Off**
- FTP state: **Disabled**

(Basic auth stays off because the pipeline uses OIDC, not a publish profile.)

## 4. Identity for GitHub (OIDC)

Portal → **Create a resource** → **User Assigned Managed Identity**
- Resource group: `rg-goishihiroi`
- Name: `id-goishihiroi-github`
- Region: West Europe

Open it → **Settings → Federated credentials** → Add credential
- Scenario: **GitHub Actions deploying Azure resources**
- Organization: your GitHub user (`Mathijsvl`)
- Repository: `goishihiroi-web`
- Entity: **Environment**, name `production`
- Name: `github-production`

Open the **web app** (not the resource group) → **Access control (IAM)** → Add role assignment
- Role: **Website Contributor**
- Assign access to: **Managed identity** → `id-goishihiroi-github`

Write down:
- the identity's **Client ID** (Overview page)
- your **Tenant ID** (Microsoft Entra ID → Overview)
- your **Subscription ID** (Subscriptions)

## 5. GitHub environment

GitHub repo → **Settings → Environments** → New environment `production`
- Optional: *Required reviewers* = yourself (each deploy then waits for your click)
- Deployment branches: **Selected branches** → `main`

Environment **secrets**:
- `AZURE_CLIENT_ID`
- `AZURE_TENANT_ID`
- `AZURE_SUBSCRIPTION_ID`

Environment **variable**:
- `AZURE_WEBAPP_NAME` = `app-goishihiroi`

## 6. First deploy

Push to `main` (or GitHub → Actions → *Build and deploy* → Run workflow).
When it's green, open `https://app-goishihiroi.azurewebsites.net`.

## 7. Custom domain (goishihiroi.com at TransIP)

Web app → **Settings → Custom domains** → Add custom domain
- Domain provider: All other domain services
- TLS/SSL certificate: **App Service Managed Certificate**
- Domain: `www.goishihiroi.com`

The portal shows the DNS records to create. In the TransIP control panel → domain → **DNS**:

| Name | Type | Value |
|---|---|---|
| `www` | CNAME | `app-goishihiroi.azurewebsites.net.` |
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
- **Scaling out to more than one instance:** move the Data Protection keys from `/home` to Blob Storage + Key Vault.
- **Monitoring:** add Application Insights.
- **Staging slot:** needs the Standard (S1) tier.
