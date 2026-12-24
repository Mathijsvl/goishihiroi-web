# Google Search Console

Search Console shows whether Google has found the site, what people search for to get there,
and any problems it has with the pages. Free; takes about ten minutes.

## 1. Prove you own the domain

1. Go to <https://search.google.com/search-console> and sign in with your Google account.
2. **Add property** → choose **Domain** (left) → type `goishihiroi.com` → **Continue**.
3. Google shows a TXT record like `google-site-verification=abc123…`. Copy it.
4. In TransIP: **Domains** → goishihiroi.com → **DNS** → add a record:
   - Name: `@`
   - Type: `TXT`
   - Value: the `google-site-verification=…` text
   - TTL: 1 hour
   Leave the existing records (website and mail) as they are.
5. Back in Search Console, click **Verify**. If it says it can't find the record yet, wait
   15–60 minutes and try again.

## 2. Hand Google the sitemap

1. In Search Console, open **Sitemaps** (left menu).
2. Enter `https://www.goishihiroi.com/sitemap.xml` and click **Submit**.

The sitemap lists the game, the How-to-play page in English and Dutch, and the privacy
page. Google picks them up over the next days.

## 3. Check a page

**URL inspection** (top search bar) → paste `https://www.goishihiroi.com/how-to-play` →
**Request indexing**. Do the same for `/nl/spelregels`.

## What to look at later

- **Performance**: which searches show the site, and how often people click.
- **Pages**: which pages are indexed, and why others aren't.
- Problems found by Google arrive by mail at the Google account you signed in with.

Bing (and DuckDuckGo, which uses Bing) has the same thing: <https://www.bing.com/webmasters>.
It can import the site straight from Search Console.
