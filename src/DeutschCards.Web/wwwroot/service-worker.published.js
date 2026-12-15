// ============================================================================
// ФАЙЛ: service-worker.published.js
// ЗАЧЕМ НУЖЕН: Обеспечивает полноценную работу приложения БЕЗ ИНТЕРНЕТА в автобусе!
// Кэширует весь .NET WebAssembly движок, интерфейс и словарь 366+ слов.
// Важно: корректно вычисляет базовый путь (base), чтобы работать и на
// GitHub Pages (/DeutschCards/), и на Cloudflare Pages (/).
// ============================================================================

self.importScripts('./service-worker-assets.js');
self.addEventListener('install', event => event.waitUntil(onInstall(event)));
self.addEventListener('activate', event => event.waitUntil(onActivate(event)));
self.addEventListener('fetch', event => event.respondWith(onFetch(event)));

const cacheNamePrefix = 'deutschcards-cache-';
const cacheName = `${cacheNamePrefix}${self.assetsManifest.version}`;
const offlineAssetsInclude = [/\.dll$/, /\.pdb$/, /\.wasm/, /\.html/, /\.js$/, /\.json$/, /\.css$/, /\.woff$/, /\.png$/, /\.jpe?g$/, /\.gif$/, /\.ico$/, /\.blat$/, /\.dat$/, /\.webmanifest$/];
const offlineAssetsExclude = [/^service-worker\.js$/];

const base = new URL('./', self.location).pathname;

async function onInstall(event) {
  self.skipWaiting();
  const assetsRequests = self.assetsManifest.assets
    .filter(asset => offlineAssetsInclude.some(pattern => pattern.test(asset.url)))
    .filter(asset => !offlineAssetsExclude.some(pattern => pattern.test(asset.url)))
    .map(asset => new Request(new URL(asset.url, self.location).href, { integrity: asset.hash, cache: 'no-cache' }));

  const cache = await caches.open(cacheName);
  await cache.addAll(assetsRequests);
}

async function onActivate(event) {
  const cacheKeys = await caches.keys();
  await Promise.all(
    cacheKeys
      .filter(key => key.startsWith(cacheNamePrefix) && key !== cacheName)
      .map(key => caches.delete(key))
  );
  await self.clients.claim();
}

async function onFetch(event) {
  const reqUrl = new URL(event.request.url);

  // Запросы к Supabase / Gemini всегда идут напрямую в сеть (не кэшируем API)
  if (reqUrl.origin !== self.location.origin) {
    return fetch(event.request);
  }

  if (event.request.method === 'GET') {
    const cache = await caches.open(cacheName);
    const shouldServeIndexHtml =
      event.request.mode === 'navigate' &&
      !reqUrl.pathname.endsWith('.json') &&
      !reqUrl.pathname.endsWith('.js') &&
      !reqUrl.pathname.endsWith('.css');

    const requestToMatch = shouldServeIndexHtml
      ? new Request(new URL('index.html', self.location).href)
      : event.request;

    const cachedResponse = await cache.match(requestToMatch);
    if (cachedResponse) {
      return cachedResponse;
    }
  }

  return fetch(event.request);
}
