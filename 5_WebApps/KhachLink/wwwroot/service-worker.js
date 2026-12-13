// ============================================================================
// VanAn KhachLink PWA Service Worker — Phase 3 + SRI Hotfix + Silent Update (v34-app-badge)
//
// v34-app-badge (2026-12-13):
//   - BADGE-01: push handler now calls navigator.setAppBadge(unreadCount) so
//     the installed PWA icon shows the unread count (Zalo-style badge).
//     Backend payloads carry unreadCount (top-level + data.unreadCount).
//   - Cache bump v33 → v34 so every client re-fetches this SW.
//
// v33-js-swr (2026-11-08):
//   - Static JS/CSS: cache-first → stale-while-revalidate. Fixes recurring
//     "old JS after deploy" on installed PWAs (user report: checkout pin map
//     on Android still OSM-ugly because stale realtime.js was served from
//     STATIC_CACHE). SWR self-heals every load — no more SW bump needed to
//     propagate JS changes. Images/nav/precache keep cache-first.
//
// v32-map-chain (2026-11-08):
//   - realtime.js: tile chain extracted to window.vananMap.attachTiles(map) so
//     maps created outside initMap reuse the same Voyager→Esri→OSM fallback.
//   - js/leaflet.js (legacy): tiles switched to shared chain / Voyager fallback.
//   - Static JS is cache-first with NO expiry → bump v31 → v32.
//
// v31-map-upgrade (2026-11-07):
//   - realtime.js: CARTO Voyager tiles now FIRST in provider chain (prettier +
//     more reliable on VN networks than OSM standard).
//   - appsettings.json: NEVER intercept — deploy-time config (GoogleMaps
//     EmbedKey) must rotate without a SW bump.
//   - Static JS is cache-first with NO expiry → bump v30 → v31.
//
// v30-voice-input (2026-11-07):
//   - SF-W3: vananVoiceInput (voice-input.js) + realtime.js scrollToTop.
//     Static JS is cache-first with NO expiry → bump v29 → v30 so every client
//     re-fetches the updated scripts (same lesson as v20→v29).
//
// v29-gesture-install (2026-10-24):
//   - pwa.js: drop the no-gesture auto-prompt (Chrome rejects prompt()
//     without transient user activation — it failed on real devices and
//     spammed a red "Không mở được hộp thoại" toast on every entry).
//     Now: gesture-based — surface the button + a green "App sẵn sàng để
//     cài đặt" hint; the user's tap opens the native dialog.
//   - Static JS is cache-first with NO expiry → bump v28 → v29 so every
//     client re-fetches the updated pwa.js (same lesson as v20→v28).
//
// v28-install-identity-fix (2026-10-24):
//   - pwa.js: D2 already-installed WebAPK detection (getInstalledRelatedApps —
//     manifest now serves related_applications), D3 in-app browser guard
//     (Zalo/Messenger "open in Chrome" toast), D6 diag line in blocked toast.
//   - PWAInstallPrompt banner is now iOS-only (D5) — Android uses the header
//     "Cài app" button as the single install entry point.
//   - Static JS is cache-first with NO expiry → bump v27 → v28 so every client
//     re-fetches the updated pwa.js (same lesson as v20→v27).
//
// v27-explicit-install-feedback (2026-10-24):
//   - pwa.js: every terminal state of the install flow now shows an explicit
//     toast — pending ("Đang cài đặt"), success ("Cài đặt thành công" on the
//     appinstalled event, all install paths), dismissed, blocked/error, and
//     already-installed. Previously dismissed/blocked/appinstalled were silent
//     (Blazor's OS-notification path needs Notification permission — usually
//     not granted → invisible).
//   - Static JS is cache-first with NO expiry → bump v26 → v27 so every client
//     re-fetches the updated pwa.js (same lesson as v20→v26).
//
// v26-install-flag-fix (2026-10-24):
//   - pwa.js install flow hardening: the install_requested flag is now
//     consumed ONLY inside showInstallPrompt (on accepted/dismissed) — a
//     silently-blocked auto-prompt (no user gesture) restores the flag and
//     the Blazor install button stays as a gesture fallback. Repeat taps with
//     no beforeinstallprompt show a "already installed / suppressed" guidance
//     toast instead of looping "App đang chuẩn bị cài đặt" forever.
//   - Static JS is cache-first with NO expiry → bump v25 → v26 so every client
//     re-fetches the fixed pwa.js (same lesson as v20/v21/v23/v24/v25).
// ============================================================================
//
// v25-icon-guard (2026-10-24):

// v25-icon-guard (2026-10-24):
//   - Chrome installability failure on Android: "Error while trying to use the
//     following icon from the Manifest ... (Download error or resource isn't a
//     valid image)". Server verified OK (200 image/png, decodable 512x512).
//     Root cause: STATIC_CACHE is cache-first with NO expiry and cached ANY 200
//     response — the SPA fallback (try_files → index.html) returns 200 text/html
//     for missing files (incl. khachlink-icons/*.png during deploy gaps).
//     Poisoned HTML entries were served forever → icon fetch got HTML.
//   - Fix: never cache text/html for non-document requests (isHtmlResponse
//     guard on all cache writes) + manifest.json/khachlink-icons bypass the SW
//     entirely (always fresh — dynamic per-instance metadata) + cache bump
//     v24 → v25 to purge poisoned entries on every device.

// v24-pwa-frictionless (2026-10-16):
//   - pwa.js changed: install flow is now frictionless — tapping "Cài app" when
//     Chrome isn't ready persists an install-requested flag; the native prompt
//     AUTO-FIRES on the next visit (no chrome://settings data-clearing steps).
//   - Static JS is cache-first with NO expiry → returning users would keep the
//     OLD pwa.js (clear-data toast) forever. Fix: bump ALL cache names v23 → v24
//     so the activate handler deletes stale caches and every client re-fetches
//     the current static assets (same lesson as v20/v21/v23).
// ============================================================================

// v23-khachlink-icon (2026-10-14):
//   - Storefront /store/{slug} + /store/by-id/{tenantId}: thêm section "Đặt Lịch Hẹn"
//     (entry point booking — CTA link + QR). WASM là network-first nên tự cập nhật,
//     nhưng static JS (vanan-interop.js...) cache-first với NO expiry → user cũ giữ
//     cache cũ vô thời hạn (lesson v20/v21). Bump ALL cache names v21 → v22 để activate
//     handler xóa cache cũ + mọi client re-fetch assets hiện tại.
// ============================================================================
//
// v23-khachlink-icon (2026-09-25):
//   - Wallet withdraw modal: added vananAttachCurrencyFormatter/vananFormatCurrencyInput to
//     vanan-interop.js (vi-VN amount formatting). Static JS is cache-first with NO expiry →
//     returning users would keep the OLD vanan-interop.js (no formatter) forever.
//   - Fix: bump ALL cache names v20 → v21 so the activate handler deletes the stale caches
//     and every client re-fetches the current static assets (same lesson as v20-delivery-pin).
// ============================================================================
//
// v20-delivery-pin (2026-09-21):
//   - Static assets are CACHE-FIRST with NO expiry → users keep old JS forever after
//     a deploy. The 2026-09-20 checkout delivery-pin feature added `vananMap.pinLocation`
//     to realtime.js — returning users still ran the OLD cached realtime.js (no pinLocation),
//     the Blazor catch swallowed the error, and the pin map never rendered.
//   - Fix: bump ALL cache names v19 → v20 so the activate handler deletes the stale caches
//     and every client re-fetches the current static assets (network-first fallback for JS).
//
// Cache strategy:
//   - _framework/*.wasm/.dll/.js → network-first + cache fallback (WASM_CACHE)
//     · Was cache-first — caused SRI mismatch after deploys (stale cached wasm
//       vs fresh blazor.boot.json integrity hashes). Network-first ensures wasm
//       always matches the fresh boot.json. Offline: cached fallback (same deploy
//       as cached boot.json → SRI passes).
//   - blazor.boot.json → network-first + cache fallback (detect updates)
//   - Static assets (CSS/JS/icons) → cache-first (STATIC_CACHE)
//   - API GETs (whitelisted) → network-first + cache fallback (DYNAMIC_CACHE)
//     · catalog/campaigns → stale-while-revalidate (show cached, refresh bg)
//     · 24h cache expiration via x-sw-cached-at header
//   - Navigation → network-first → cache → offline shell
//
// Phase 3 changes:
//   - dynamicCachePatterns is now ACTUALLY USED (was dead code in Phase 2)
//   - Whitelist approach: only cache listed endpoints (not all /api/* GETs)
//   - Corrected endpoints: /api/public/orders/, /api/customerorders (was /api/orders)
//   - Removed dead /api/menu pattern (endpoint does not exist)
//   - Stale-while-revalidate for /api/catalog/ and /api/campaigns/
//   - 24h cache expiration (x-sw-cached-at header, evict on retrieval)
//   - Cache version bumped v10-batched → v11-phase3
//
// SRI Hotfix (v12-sri-fix, 2026-07-22):
//   - WASM/DLL assets changed from cache-first → network-first + cache fallback
//     (cache-first caused SRI integrity mismatch after deploys: stale cached wasm
//     vs fresh blazor.boot.json integrity hashes → browser blocked wasm load)
//   - Added activate event to delete stale caches from old SW versions
//     (caches.match() checks ALL caches — old entries caused SRI mismatches)
//   - Cache version bumped v11-phase3 → v12-sri-fix
//
// Silent Update (v13-silent-update, 2026-07-23):
//   - Removed auto-reload on controllerchange (was causing disruptive 60s reload loop
//     on Home page after deploys). Now shows subtle toast instead.
//   - Cache version bumped v12-sri-fix → v13-silent-update
//
// Install Prompt Fix (v14-install-fix, 2026-07-23):
//   - PWA install prompt: replaced static alert() with actionable toast that includes
//     "Tải lại trang" button. Chrome 120+ removed menu ⋮ → "Install app" option when
//     beforeinstallprompt is suppressed — old instructions no longer work.
//   - Clear deferredPrompt after prompt() consumed (Chrome only allows 1 call per event).
//   - Cache version bumped v13-silent-update → v14-install-fix
//
// Install Prompt Fix v2 (v15-install-fix2, 2026-07-23):
//   - "Tải lại trang" toast caused infinite loop — reload doesn't re-fire
//     beforeinstallprompt when Chrome has suppressed it.
//   - Replaced with clear-site-data instructions: chrome://settings/content/all
//     → search "diemthuong" → Delete data → reload. This is the ONLY way to reset
//     Chrome's install prompt suppression.
//   - Added debug logging: console.log when beforeinstallprompt fires + diagnostic
//     log after 5s if it didn't fire (helps user diagnose via DevTools console).
//   - Cache version bumped v14-install-fix → v15-install-fix2
//
// SRI Deadlock Fix (v17-sri-deadlock-fix, 2026-08-05):
//   - Problem: Users with old SW (pre-v12 or stale cache entries) get SRI integrity
//     check failure after deploys — old SW serves stale cached wasm while fresh
//     blazor.boot.json has new hashes → Blazor blocked → page stuck on loading
//     screen. The controllerchange toast was shown but user couldn't interact
//     (page never booted). User had to manually clear cache to recover.
//   - Fix: pwa.js controllerchange handler now auto-reloads when Blazor hasn't
//     booted (loading screen still visible) instead of showing a toast. This
//     breaks the deadlock: new SW (network-first for _framework/*) serves fresh
//     wasm → SRI passes → Blazor boots. Loop guard via sessionStorage prevents
//     infinite reload if new SW is also broken.
//   - Cache version bumped v16-push-alerts → v17-sri-deadlock-fix
//
// Instance Disable Fix (v18-instance-disable, 2026-08-17):
//   - Problem: KhachLinkInstanceHttpService cached instance config in localStorage
//     with old format (no IsActive field). New code deserializes IsActive=true
//     (default) → disabled instances still render FullCommerce layout.
//   - Fix: SW activate event now clears stale khachlink_instance_config localStorage
//     keys via postMessage to all clients. Cache key changed to _v2.
//   - Cache version bumped v17-sri-deadlock-fix → v18-instance-disable
// ============================================================================

// Load auto-generated asset manifest (Blazor WASM SDK generates this with
// hashes + URLs for all _framework/* assets). Used in install event to precache.
importScripts('/service-worker-assets.js');

const CACHE_NAME = 'vanan-khachlink-v34-app-badge';
const STATIC_CACHE = 'vanan-static-v34-app-badge';
const DYNAMIC_CACHE = 'vanan-dynamic-v34-app-badge';
const WASM_CACHE = 'vanan-wasm-v34-app-badge';

// Core static assets to cache (must all return 200 — addAll fails on any 404)
const staticUrlsToCache = [
  '/',
  '/index.html',
  '/manifest.json',
  '/app.css',
  '/js/pwa.js',
  '/js/qr-scanner.js',
  '/js/cart-animation.js',
  '/favicon.png',
  '/icons/icon-192x192.png',
  '/icons/icon-512x512.png'
];

// Dynamic API content that can be cached (Option C endpoints — verified against
// Gateway controllers + KhachLink pages/services on 2026-07-22).
// Whitelist approach: only listed prefixes are cacheable. Auth/user-specific
// GET endpoints (/api/customers/me, /api/loyalty/my, /api/customer-identity/me)
// are intentionally EXCLUDED to avoid cross-user cache leaks on shared devices.
const dynamicCachePatterns = [
  '/api/tenants/search',
  '/api/tenants/nearby',
  '/api/tenants/by-slug/',
  '/api/tenants/',            // covers /{id}/store-info, /{id}/feature-settings
  '/api/catalog/',            // /api/catalog/recommended
  '/api/campaigns/',          // /api/campaigns/by-tenant/{id}, /{trackingCode}, /{id}
  '/api/products/',           // /api/products/recommended, /grouped-by-tenant, /{id}/qr
  '/api/public/orders/',      // OrderTracking: /api/public/orders/{id}
  '/api/customerorders'       // OrderHistory: /api/customerorders?page=... (auth-scoped, same-device only)
];

// Stale-while-revalidate patterns: return cached response immediately (if fresh
// enough), then fetch in background to update cache. Used for catalog/campaigns
// where showing slightly stale data is acceptable and perceived latency matters.
const swrPatterns = [
  '/api/catalog/',
  '/api/campaigns/'
];

// Cache expiration: 24h for API responses. Cached responses older than this are
// treated as stale (still returned offline as last resort, but refreshed when
// network is available).
const CACHE_EXPIRY_MS = 24 * 60 * 60 * 1000; // 24 hours
const CACHE_TIMESTAMP_HEADER = 'x-sw-cached-at';

// WASM assets: _framework/* (DLLs, .wasm, .wasm.br, .wasm.gz, blazor.boot.json, blazor.webassembly.js)
const wasmCachePattern = /^\/_framework\//;
// blazor.boot.json: network-first (detect updates), not cache-first
const bootManifestUrl = '/_framework/blazor.boot.json';

// ============================================================================
// Install: precache static assets + WASM assets from SDK manifest
// ============================================================================
self.addEventListener('install', event => {
  event.waitUntil(
    Promise.all([
      // 1. Cache static assets (best-effort, per-URL)
      caches.open(STATIC_CACHE).then(cache => {
        console.log('SW install: caching static assets (best-effort)');
        return Promise.allSettled(
          staticUrlsToCache.map(url =>
            cache.add(url).catch(err => {
              console.warn('SW install: failed to cache static', url, err);
            })
          )
        );
      }),
      // 2. Cache WASM assets from service-worker-assets.js manifest (auto-generated by SDK)
      // Batched to avoid overwhelming nginx rate limiter (burst=20 → 503 on 80 concurrent).
      // Process 5 URLs at a time, sequentially per batch.
      caches.open(WASM_CACHE).then(cache => {
        console.log('SW install: caching WASM assets from manifest');
        // service-worker-assets.js is auto-generated by Blazor WASM SDK
        // It contains self.assetsManifest with { assets: [{ url, hash }] }
        if (self.assetsManifest && self.assetsManifest.assets) {
          const wasmAssets = self.assetsManifest.assets
            .filter(a => a.url.startsWith('_framework/') || a.url === 'service-worker-assets.js')
            .map(a => '/' + a.url.replace(/\\/g, '/'));
          console.log('SW install: precaching', wasmAssets.length, 'WASM assets (batched, 5/batch)');
          const BATCH_SIZE = 5;
          const cacheBatch = (startIndex) => {
            if (startIndex >= wasmAssets.length) return Promise.resolve();
            const batch = wasmAssets.slice(startIndex, startIndex + BATCH_SIZE);
            return Promise.allSettled(
              batch.map(url =>
                cache.add(url).catch(err => {
                  console.warn('SW install: failed to cache WASM asset', url, err);
                })
              )
            ).then(() => cacheBatch(startIndex + BATCH_SIZE));
          };
          return cacheBatch(0);
        }
        // Fallback: cache blazor.boot.json + blazor.webassembly.js if manifest not loaded
        return Promise.allSettled([
          cache.add('/_framework/blazor.boot.json').catch(() => {}),
          cache.add('/_framework/blazor.webassembly.js').catch(() => {})
        ]);
      })
    ]).then(() => {
      console.log('SW install complete — activating');
      return self.skipWaiting(); // Force activation
    })
  );
});

// ============================================================================
// Activate: clean up old cache versions + clear stale instance config + claim clients
// ============================================================================
// Merged v18-instance-disable activate handler into the original one.
// Previously there were TWO activate listeners — the v18 one was missing
// event.waitUntil() causing race conditions (cleanup + clients.claim() not
// awaited before activate completes). Single handler now does all cleanup
// inside one event.waitUntil() promise chain.
self.addEventListener('activate', event => {
  const allowedCaches = [CACHE_NAME, STATIC_CACHE, DYNAMIC_CACHE, WASM_CACHE];
  event.waitUntil(
    caches.keys()
      .then(keys => {
        const staleKeys = keys.filter(key => !allowedCaches.includes(key));
        return Promise.all(staleKeys.map(key => {
          console.log('SW activate: deleting stale cache', key);
          return caches.delete(key);
        }));
      })
      .then(() => {
        // #134-fix: Clear stale localStorage instance config cache from old format
        // (old cache didn't have IsActive field → deserialized as true → disabled
        // instances still rendered). postMessage to all clients to clear it.
        return self.clients.matchAll({ type: 'window', includeUncontrolled: true });
      })
      .then(clients => {
        clients.forEach(client => {
          client.postMessage({ type: 'CLEAR_INSTANCE_CONFIG_CACHE' });
        });
      })
      .then(() => {
        console.log('SW activated — v19-merge-activate (merged duplicate activate handlers)');
        return self.clients.claim(); // Take control of all pages
      })
  );
});

// ============================================================================
// Helpers: cache timestamp + expiration check
// ============================================================================
// Stamp a response with x-sw-cached-at header (ms since epoch) so we can evict
// expired entries on retrieval. Returns a new Response (headers are immutable).
function stampResponse(response) {
  const headers = new Headers(response.headers);
  headers.set(CACHE_TIMESTAMP_HEADER, Date.now().toString());
  return new Response(response.body, {
    status: response.status,
    statusText: response.statusText,
    headers: headers
  });
}

// Poisoning guard: the SPA fallback (try_files → index.html) returns 200
// text/html for ANY missing path — including icons, CSS, JS, wasm. Caching
// such responses poisons the cache permanently (cache-first, no expiry) and
// breaks Chrome installability ("resource isn't a valid image") + SRI checks.
// NEVER cache HTML for non-navigation requests.
function isHtmlResponse(response) {
  const ct = response.headers.get('Content-Type') || '';
  return ct.indexOf('text/html') !== -1;
}

// Check if a cached response is older than CACHE_EXPIRY_MS. Returns true if
// expired (or if timestamp missing — defensive, treat unset as expired).
function isExpired(response) {
  const stamped = response.headers.get(CACHE_TIMESTAMP_HEADER);
  if (!stamped) return true;
  const cachedAt = parseInt(stamped, 10);
  if (isNaN(cachedAt)) return true;
  return (Date.now() - cachedAt) > CACHE_EXPIRY_MS;
}

// ============================================================================
// Fetch: cache strategy by asset type
// ============================================================================
self.addEventListener('fetch', event => {
  const request = event.request;
  const url = new URL(request.url);

  // Only intercept GET requests — POST/PUT/DELETE go straight to network
  if (request.method !== 'GET') {
    return;
  }

  // Skip cross-origin requests (CDN scripts like html5-qrcode, jsQR)
  if (url.origin !== self.location.origin) {
    return;
  }

  // PWA metadata: NEVER intercept — always fresh from network. These are
  // dynamic per-instance (manifest name/icons) and caching them (especially
  // a poisoned HTML fallback) breaks Chrome installability checks.
  // appsettings.json (v31): deploy-time config (GoogleMaps:EmbedKey etc.) —
  // must rotate without a SW bump.
  if (url.pathname === '/manifest.json' ||
      url.pathname === '/appsettings.json' ||
      url.pathname.startsWith('/khachlink-icons/')) {
    return;
  }

  // --- 1. blazor.boot.json: network-first + cache fallback (detect updates) ---
  if (url.pathname === bootManifestUrl) {
    event.respondWith(
      fetch(request)
        .then(response => {
          if (response && response.status === 200 && !isHtmlResponse(response)) {
            const responseToCache = response.clone();
            caches.open(WASM_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
          }
          return response;
        })
        .catch(() => {
          // Offline: return cached boot manifest
          return caches.match(request).then(cached => {
            if (cached) return cached;
            return new Response(JSON.stringify({ error: 'Offline' }), {
              status: 503,
              headers: { 'Content-Type': 'application/json' }
            });
          });
        })
    );
    return;
  }

  // --- 2. _framework/* (DLLs, .wasm, .wasm.br, .wasm.gz): network-first + cache fallback ---
  // Network-first ensures wasm content always matches the fresh blazor.boot.json
  // integrity hashes. Was cache-first — caused SRI mismatch after deploys because
  // stale cached wasm (old build) was returned with fresh boot.json (new hashes).
  // Offline fallback: cached wasm from same deploy as cached boot.json → SRI passes.
  if (wasmCachePattern.test(url.pathname)) {
    event.respondWith(
      fetch(request)
        .then(response => {
          if (response && response.status === 200 && !isHtmlResponse(response)) {
            const responseToCache = response.clone();
            caches.open(WASM_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
          }
          return response;
        })
        .catch(() => {
          // Offline: return cached wasm (from same deploy as cached boot.json)
          return caches.match(request).then(cached => cached || Response.error());
        })
    );
    return;
  }

  // --- 3a. JS/CSS: stale-while-revalidate ---
  // 2026-11-08 (checkout map "vẫn code cũ" on Android): cache-first NO expiry
  // kept stale realtime.js on installed PWAs — SW bump heals only after the new
  // SW activates, so the first post-deploy session still runs OLD JS (recurring
  // bug — v29/v30/v31/v32 bumps all trace to this). SWR serves cache instantly
  // AND refreshes in background → JS self-heals within one load after deploy.
  if (request.destination === 'style' ||
      (request.destination === 'script' && !wasmCachePattern.test(url.pathname))) {
    event.respondWith(
      caches.match(request).then(cached => {
        const fetchPromise = fetch(request).then(response => {
          if (response && response.status === 200 && !isHtmlResponse(response)) {
            const responseToCache = response.clone();
            caches.open(STATIC_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
          }
          return response;
        }).catch(() => cached || Response.error());
        // Cached copy wins instantly; network refreshes it in background.
        return cached || fetchPromise;
      })
    );
    return;
  }

  // --- 3b. Images + precached shell entries: cache-first ---
  if (request.destination === 'image' ||
      staticUrlsToCache.some(staticUrl => url.pathname === staticUrl)) {
    event.respondWith(
      caches.match(request)
        .then(response => {
          if (response) {
            return response;
          }
          return fetch(request).then(response => {
            if (!response || response.status !== 200) {
              return response;
            }
            // Never cache HTML for non-document requests (SPA fallback poison).
            // Document requests (navigations, precached '/' + '/index.html')
            // legitimately return HTML — those still cache.
            if (isHtmlResponse(response) && request.destination !== 'document') {
              return response;
            }
            const responseToCache = response.clone();
            caches.open(STATIC_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
            return response;
          });
        })
    );
    return;
  }

  // --- 4. API GETs (whitelisted): network-first + cache fallback, SWR for catalog/campaigns ---
  // Phase 3: only cache endpoints in dynamicCachePatterns (whitelist). Auth
  // endpoints (/api/customers/me, /api/loyalty/my) are NOT cached — avoids
  // cross-user leaks on shared devices. 24h expiration via x-sw-cached-at.
  const isCacheable = dynamicCachePatterns.some(p => url.pathname.startsWith(p));
  if (isCacheable) {
    const isSwr = swrPatterns.some(p => url.pathname.startsWith(p));

    if (isSwr) {
      // Stale-while-revalidate: return cached immediately (if any), refresh bg.
      // If cached is still fresh (< 24h), skip background fetch entirely — no
      // network hit. If expired or missing, fetch from network to refresh.
      event.respondWith(
        caches.match(request).then(cachedResponse => {
          const cachedIsFresh = cachedResponse && !isExpired(cachedResponse);

          if (cachedIsFresh) {
            // Fresh cache: return immediately, no background fetch needed.
            return cachedResponse;
          }

          // No cache or expired: fetch from network. If we have stale cache,
          // return it immediately and update in background (true SWR).
          const fetchPromise = fetch(request)
            .then(response => {
              if (response && response.status === 200) {
                const responseToCache = stampResponse(response.clone());
                caches.open(DYNAMIC_CACHE).then(cache => {
                  cache.put(request, responseToCache);
                });
              }
              return response;
            })
            .catch(() => {
              // Network failed — if no cached response, return offline JSON
              if (!cachedResponse) {
                return new Response(
                  JSON.stringify({ error: 'Offline mode', cached: false }),
                  { status: 503, headers: { 'Content-Type': 'application/json' } }
                );
              }
              // Network failed but we have stale cache: return it.
              return cachedResponse;
            });

          if (cachedResponse) {
            // Expired cache: return stale immediately, refresh in background.
            return cachedResponse;
          }
          // No cache at all: wait for network.
          return fetchPromise;
        })
      );
      return;
    }

    // Network-first (non-SWR): try network, fall back to cache if offline.
    event.respondWith(
      fetch(request)
        .then(response => {
          if (response && response.status === 200) {
            const responseToCache = stampResponse(response.clone());
            caches.open(DYNAMIC_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
          }
          return response;
        })
        .catch(() => {
          // Offline: return cached response (stale is better than blank offline).
          // Expiration is enforced on the SWR path; here any cache hit wins.
          return caches.match(request).then(cachedResponse => {
            if (cachedResponse) {
              return cachedResponse;
            }
            // No cached response: return offline error
            return new Response(
              JSON.stringify({ error: 'Offline mode', cached: false }),
              { status: 503, headers: { 'Content-Type': 'application/json' } }
            );
          });
        })
    );
    return;
  }

  // --- 5. Navigation (HTML pages): network-first → cache → offline shell ---
  if (request.mode === 'navigate' || request.destination === 'document') {
    event.respondWith(
      fetch(request)
        .then(response => {
          // Cache successful navigation responses (index.html for SPA routes)
          if (response && response.status === 200) {
            const responseToCache = response.clone();
            caches.open(STATIC_CACHE).then(cache => {
              cache.put(request, responseToCache);
            });
          }
          return response;
        })
        .catch(() => {
          // Offline: try cached navigation
          return caches.match(request).then(cached => {
            if (cached) return cached;
            // Fallback to cached index.html (SPA)
            return caches.match('/index.html').then(indexCached => {
              if (indexCached) return indexCached;
              // Last resort: offline shell
              return new Response(
                OFFLINE_SHELL_HTML,
                { headers: { 'Content-Type': 'text/html; charset=utf-8' } }
              );
            });
          });
        })
    );
    return;
  }

  // --- 6. Default: network-first ---
  event.respondWith(
    fetch(request).catch(() => caches.match(request))
  );
});

// ============================================================================
// Phase 0 quick fix: Beautiful offline shell
// (shown only when ALL fallbacks fail — WASM cached = app loads normally offline)
// ============================================================================
const OFFLINE_SHELL_HTML = `<!DOCTYPE html>
<html lang="vi">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1.0, viewport-fit=cover">
  <title>Vạn An — Ngoại tuyến</title>
  <style>
    * { box-sizing: border-box; margin: 0; padding: 0; }
    body {
      font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif;
      background: linear-gradient(135deg, #8B4513 0%, #A0522D 100%);
      color: #fff;
      min-height: 100vh;
      display: flex;
      align-items: center;
      justify-content: center;
      padding: 20px;
    }
    .offline-card {
      background: rgba(255,255,255,0.1);
      backdrop-filter: blur(10px);
      border-radius: 24px;
      padding: 40px 28px;
      max-width: 420px;
      width: 100%;
      text-align: center;
      box-shadow: 0 20px 60px rgba(0,0,0,0.3);
    }
    .logo {
      width: 96px;
      height: 96px;
      margin: 0 auto 20px;
      background: #fff;
      border-radius: 22px;
      display: flex;
      align-items: center;
      justify-content: center;
      box-shadow: 0 8px 24px rgba(0,0,0,0.2);
    }
    .logo img { width: 72px; height: 72px; border-radius: 16px; }
    h1 { font-size: 22px; font-weight: 700; margin-bottom: 8px; }
    p { font-size: 15px; line-height: 1.6; opacity: 0.92; margin-bottom: 24px; }
    .icon-offline {
      font-size: 56px;
      margin-bottom: 16px;
      display: inline-block;
    }
    .retry-btn {
      background: #fff;
      color: #8B4513;
      border: none;
      padding: 14px 32px;
      border-radius: 30px;
      font-size: 16px;
      font-weight: 600;
      cursor: pointer;
      transition: transform 0.2s, box-shadow 0.2s;
      box-shadow: 0 4px 16px rgba(0,0,0,0.2);
    }
    .retry-btn:hover { transform: translateY(-2px); box-shadow: 0 6px 20px rgba(0,0,0,0.3); }
    .retry-btn:active { transform: translateY(0); }
    .footer { margin-top: 24px; font-size: 12px; opacity: 0.7; }
  </style>
</head>
<body>
  <div class="offline-card">
    <div class="logo">
      <img src="/icons/icon-192x192.png" alt="Vạn An" onerror="this.style.display='none'">
    </div>
    <div class="icon-offline" aria-hidden="true">📡</div>
    <h1>Bạn đang ngoại tuyến</h1>
    <p>App Vạn An cần kết nối internet để đặt hàng và xem cửa hàng.<br>Vui lòng kiểm tra mạng và thử lại.</p>
    <button class="retry-btn" onclick="window.location.reload()">Thử lại</button>
    <div class="footer">Vạn An — Hệ thống đặt hàng thông minh</div>
  </div>
</body>
</html>`;

// ============================================================================
// Push notification handler
// Phase 5 Session 10 (5.10): reads notification prefs (sound + vibrate) from
// Cache API. vibrate: [100,50,100] when ON, [] when OFF. silent: false when
// sound ON (OS default notification sound), silent: true when sound OFF.
// Foreground bell: postMessage({type:'play-bell'}) to all controlled clients
// so the page can play a custom bell via Web Audio API (background = OS sound).
// iOS limitation: vibrate is a no-op on iOS Safari 16.4+ (Apple restriction);
// background custom sound not supported — OS default only.
// ============================================================================
const PREFS_CACHE_NAME = 'vanan-notification-prefs';
const PREFS_CACHE_KEY = 'prefs';

async function getNotificationPrefsFromSW() {
  const defaults = { sound: true, vibrate: true };
  if (!('caches' in self)) return defaults;
  try {
    const cache = await caches.open(PREFS_CACHE_NAME);
    const response = await cache.match(PREFS_CACHE_KEY);
    if (!response) return defaults;
    const prefs = await response.json();
    return {
      sound: prefs.sound !== false,
      vibrate: prefs.vibrate !== false
    };
  } catch (err) {
    console.warn('[SW] Failed to read notification prefs — using defaults:', err);
    return defaults;
  }
}

self.addEventListener('push', event => {
  let notificationData = {
    title: 'Vạn An',
    body: 'Bạn có thông báo mới từ Vạn An',
    icon: '/icons/icon-192x192.png',
    badge: '/icons/icon-192x192.png',
    data: {
      dateOfArrival: Date.now(),
      primaryKey: 1,
    },
  };

  if (event.data) {
    try {
      const parsed = event.data.json();
      notificationData = { ...notificationData, ...parsed };
      if (parsed.data) {
        notificationData.data = { ...notificationData.data, ...parsed.data };
      }
    } catch (e) {
      notificationData.body = event.data.text();
    }
  }

  // BADGE-01: PWA Badging API — đếm số thông báo chưa đọc trên icon app.
  // Backend gửi unreadCount (top-level + data.unreadCount) trong mọi push payload.
  // Hỗ trợ: Chrome/Edge Android+Desktop installed PWA, iOS ≥16.4 installed PWA.
  const badgeCount = typeof notificationData.unreadCount === 'number'
    ? notificationData.unreadCount
    : notificationData.data?.unreadCount;
  if ('setAppBadge' in navigator && typeof badgeCount === 'number') {
    event.waitUntil(
      (badgeCount > 0 ? navigator.setAppBadge(badgeCount) : navigator.clearAppBadge())
        .catch(err => console.warn('[SW] setAppBadge failed:', err))
    );
  }

  // Phase 5 Session 10: apply prefs-driven vibrate + silent, then foreground bell.
  const prefsPromise = getNotificationPrefsFromSW().then(prefs => {
    notificationData.vibrate = prefs.vibrate ? [100, 50, 100] : [];
    notificationData.silent = !prefs.sound; // silent:true suppresses OS default sound

    // Foreground bell: notify all controlled clients so the page can play a
    // custom bell via Web Audio API. Only fires if app is open (foreground).
    // Background push relies on OS default notification sound (silent:false).
    if (prefs.sound) {
      self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then(clientList => {
        for (const client of clientList) {
          client.postMessage({ type: 'play-bell' });
        }
      }).catch(err => console.warn('[SW] postMessage play-bell failed:', err));
    }
  }).catch(err => {
    console.warn('[SW] Prefs read failed — using hardcoded defaults:', err);
    notificationData.vibrate = [100, 50, 100];
    notificationData.silent = false;
  });

  event.waitUntil(
    prefsPromise.then(() => self.registration.showNotification(notificationData.title, notificationData))
  );
});

// Phase 5: Notification click handler — track click + open action URL
self.addEventListener('notificationclick', event => {
  event.notification.close();
  const notificationData = event.notification.data || {};
  const notificationId = notificationData.notificationId;
  const actionUrl = notificationData.actionUrl || '/';

  // Phase 5: Track click via sendBeacon (fire-and-forget, no await needed)
  if (notificationId) {
    try {
      const trackPayload = JSON.stringify({
        notificationId: notificationId,
        actionUrl: actionUrl
      });
      const blob = new Blob([trackPayload], { type: 'application/json' });
      // sendBeacon is ideal for click tracking — survives page navigation
      navigator.sendBeacon('/api/notifications/push/track', blob);
      console.log('[SW] Click tracked for notificationId:', notificationId);
    } catch (err) {
      console.error('[SW] Failed to track click:', err);
    }
  }

  // Open or focus the action URL
  event.waitUntil(
    clients.matchAll({ type: 'window', includeUncontrolled: true }).then(clientList => {
      // Try to focus an existing window with the same URL
      for (const client of clientList) {
        if (client.url.includes(actionUrl) && 'focus' in client) {
          return client.focus();
        }
      }
      // Focus any existing window
      for (const client of clientList) {
        if ('focus' in client) {
          return client.focus();
        }
      }
      // Open new window with action URL
      if (clients.openWindow) {
        return clients.openWindow(actionUrl);
      }
    })
  );
});

// Message handler for skipWaiting
self.addEventListener('message', event => {
  if (event.data && event.data.type === 'SKIP_WAITING') {
    self.skipWaiting();
  }
});
