// ShopERP Admin Mobile PWA — service worker v1 (SRS van_an_admin_mobile_pwa_srs_v1)
// Blazor Server = online-only (G1): SW chỉ cache STATIC SHELL — KHÔNG offline nghiệp vụ.
//   - Navigation (HTML) → network-first → fallback /offline.html khi mất mạng
//   - Static assets (css/js/icons/_framework) GET → cache-first
//   - /api/* + POST/PUT/DELETE → KHÔNG bao giờ cache (G5)
//   - manifest.json + icons → bypass SW (bài học icon-poisoning v25)

// v3 (2026-11-07): bump — realtime.js CARTO Voyager tiles first (map upgrade);
// purge so clients re-fetch.
// v4 (2026-11-08): bump — tenant-map.js + onboarding-wizard.js switched to the
// shared tile chain via vananMap.attachTiles (realtime.js); purge cached JS.
// v5 (2026-11-08): bump — JS/CSS static assets → stale-while-revalidate
// (cùng fix "old JS after deploy" như KhachLink v33).
// v6 (2026-12-17): PR2B — push + notificationclick handlers mở /priority/inbox.
const CACHE_NAME = 'shoperp-pwa-v6';
const STATIC_ASSETS = [
  '/offline.html',
  '/app.css',
  '/favicon.png',
  '/manifest.json',
];

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches.open(CACHE_NAME)
      .then((cache) => cache.addAll(STATIC_ASSETS))
      .then(() => self.skipWaiting())
  );
});

self.addEventListener('activate', (event) => {
  event.waitUntil(
    caches.keys().then((keys) =>
      Promise.all(keys.filter((k) => k !== CACHE_NAME).map((k) => caches.delete(k)))
    ).then(() => self.clients.claim())
  );
});

self.addEventListener('fetch', (event) => {
  const req = event.request;
  if (req.method !== 'GET') return;

  const url = new URL(req.url);
  if (url.origin !== self.location.origin) return;

  // Never intercept: manifest + icons + API (G5) + SignalR endpoints.
  if (url.pathname === '/manifest.json' || url.pathname.startsWith('/icons/')
    || url.pathname.startsWith('/api/') || url.pathname.startsWith('/_blazor')
    || url.pathname.startsWith('/_framework/aspnetcore-browser-refresh')) {
    return;
  }

  // Navigation → network-first → offline.html fallback.
  if (req.mode === 'navigate') {
    event.respondWith(
      fetch(req).catch(() => caches.match('/offline.html'))
    );
    return;
  }

  // Static JS/CSS (non-fingerprinted: /js/, /css/, /_content/ scripts|styles,
  // app.css) → stale-while-revalidate. 2026-11-08: cùng root cause "old JS after
  // deploy" như KhachLink — cache-first giữ realtime.js/tenant-map.js cũ trên
  // thiết bị đã cài app. SWR tự heal mỗi load.
  const isScriptOrStyle = req.destination === 'script' || req.destination === 'style';
  if ((isScriptOrStyle && (url.pathname.startsWith('/css/') || url.pathname.startsWith('/js/')
      || url.pathname.startsWith('/_content/')))
    || url.pathname === '/app.css') {
    event.respondWith(
      caches.match(req).then((cached) => {
        const fetchPromise = fetch(req).then((resp) => {
          if (resp.ok && (resp.headers.get('content-type') || '').indexOf('text/html') === -1) {
            const clone = resp.clone();
            caches.open(CACHE_NAME).then((cache) => cache.put(req, clone));
          }
          return resp;
        }).catch(() => cached || Response.error());
        return cached || fetchPromise;
      })
    );
    return;
  }

  // Static assets khác (fingerprinted _framework, bootstrap, images, offline
  // shell) → cache-first, chỉ cache response hợp lệ (không phải HTML —
  // bài học v25: SPA fallback trả text/html cho file thiếu → poison cache).
  if (url.pathname.startsWith('/css/') || url.pathname.startsWith('/js/')
    || url.pathname.startsWith('/_framework/') || url.pathname.startsWith('/bootstrap/')
    || url.pathname.startsWith('/_content/')
    || url.pathname === '/app.css' || url.pathname === '/favicon.png'
    || url.pathname === '/favicon.ico' || url.pathname === '/offline.html') {
    event.respondWith(
      caches.match(req).then((cached) => {
        if (cached) return cached;
        return fetch(req).then((resp) => {
          if (resp.ok && (resp.headers.get('content-type') || '').indexOf('text/html') === -1) {
            const clone = resp.clone();
            caches.open(CACHE_NAME).then((cache) => cache.put(req, clone));
          }
          return resp;
        });
      })
    );
    return;
  }

  // Mọi request khác → network passthrough (không cache).
});

// PR2B: staff push — payload không PII (title/body/actionUrl do server gửi).
self.addEventListener('push', (event) => {
  let data = {};
  try { data = event.data ? event.data.json() : {}; } catch (e) { data = {}; }
  const title = data.title || 'Khách ưu tiên';
  const body = data.body || 'Mở Priority Inbox để xem thông tin được chia sẻ';
  const actionUrl = (data.data && data.data.actionUrl) || data.actionUrl || '/priority/inbox';
  event.waitUntil(
    self.registration.showNotification(title, {
      body: body,
      icon: '/icons/icon-192x192.png',
      badge: '/icons/icon-96x96.png',
      data: { actionUrl: actionUrl, sessionId: data.data && data.data.sessionId }
    })
  );
});

// PR2B: click notification → mở (hoặc focus) /priority/inbox.
self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const url = (event.notification.data && event.notification.data.actionUrl) || '/priority/inbox';
  event.waitUntil(
    self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((clients) => {
      for (const client of clients) {
        if (client.url.indexOf(url) !== -1 && 'focus' in client) return client.focus();
      }
      return self.clients.openWindow(url);
    })
  );
});
