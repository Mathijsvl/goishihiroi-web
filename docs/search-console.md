# Google Search Console

Search Console shows whether Google has found the site, what people search for to get there,
and any problems it has with the pages. Free; takes about ten minutes.

## 1. Prove the site is yours

The site is added as a **URL prefix** property, `https://www.goishihiroi.com/`, verified with an
HTML tag: the line `<meta name="google-site-verification" …>` in `wwwroot/index.html`. Leave
that line in, or Search Console loses access.

(A **Domain** property would also cover the address without www, but needs a TXT record on `@`,
and TransIP allows only one there, already used by the mail setup. Not needed: the address
without www sends everyone on to www.)

To set it up again from scratch:

1. Go to <https://search.google.com/search-console> and sign in with your Google account.
2. **Add property** → **URL prefix** (right) → `https://www.goishihiroi.com/` → **Continue**.
3. Choose **HTML tag** and put the line it shows in the `<head>` of `wwwroot/index.html`.
4. Deploy, then click **Verify**.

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
