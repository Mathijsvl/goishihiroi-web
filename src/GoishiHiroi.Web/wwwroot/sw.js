// Service worker: makes Goishi Hiroi installable and lets it open without internet.
//
// Network first, always: online, players get exactly what the server sends (no stale files,
// ever). Every successful GET is also kept in a cache, which is only used when offline: then
// the game, and the levels a player has opened before, still load. Solving needs the server,
// so offline the game says the solution couldn't be saved and offers to try again.

const CACHE = 'goishi-v1';

self.addEventListener('install', () => self.skipWaiting());

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    for (const name of await caches.keys()) if (name !== CACHE) await caches.delete(name);
    await self.clients.claim();
  })());
});

self.addEventListener('fetch', (event) => {
  const request = event.request;
  const url = new URL(request.url);
  if (request.method !== 'GET' || url.origin !== self.location.origin) return;
  if (url.pathname.startsWith('/stats')) return; // private, never cached

  event.respondWith((async () => {
    try {
      const response = await fetch(request);
      if (response.ok) {
        const copy = response.clone();
        event.waitUntil(remember(request, copy));
      }
      return response;
    } catch (offline) {
      const cache = await caches.open(CACHE);
      const cached = await cache.match(request, { ignoreSearch: isAsset(url) });
      if (cached) return cached;
      if (request.mode === 'navigate') return (await cache.match('/')) || Response.error();
      return Response.error();
    }
  })());
});

// Scripts and styles have "?v=<hash>" addresses that change with every update: keep only the
// newest copy of each (offline, any version beats none).
const isAsset = (url) => /^\/(js|css)\//.test(url.pathname);

async function remember(request, response) {
  const cache = await caches.open(CACHE);
  const url = new URL(request.url);
  if (isAsset(url)) {
    for (const old of await cache.keys()) {
      const o = new URL(old.url);
      if (o.pathname === url.pathname && o.search !== url.search) await cache.delete(old);
    }
  }
  await cache.put(request, response);
}
