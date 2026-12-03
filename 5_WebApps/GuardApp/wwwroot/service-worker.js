// F3: GuardApp service worker — cache app shell + _framework để boot offline.
// Versioned cache; activate xoá cache cũ. Không cache request không-GET.
const CACHE = 'vanan-guard-v1';
// Relative paths — SW scope là /guard/ khi deploy (hoặc / khi chạy local).
const PRECACHE = ['./', './index.html', './manifest.json', './icon.svg', './css/app.css',
    './js/guard-auth.js', './js/guard-db.js', './js/guard-qr.js', './js/guard-print.js',
    './js/guard-camera-net.js', './js/guard-device-camera.js', './js/qrcode.js',
    './data/verified-cameras.json', './guides/kiosk-mounting.md'];

self.addEventListener('install', event => {
    event.waitUntil(
        caches.open(CACHE)
            .then(cache => cache.addAll(PRECACHE))
            .then(() => self.skipWaiting()));
});

self.addEventListener('activate', event => {
    event.waitUntil(
        caches.keys()
            .then(keys => Promise.all(keys.filter(k => k !== CACHE).map(k => caches.delete(k))))
            .then(() => self.clients.claim()));
});

self.addEventListener('fetch', event => {
    if (event.request.method !== 'GET') return;

    event.respondWith(
        caches.match(event.request).then(cached => {
            if (cached) return cached;

            return fetch(event.request).then(response => {
                if (!response || response.status !== 200 || response.type === 'opaque') {
                    return response;
                }

                const copy = response.clone();
                caches.open(CACHE).then(cache => cache.put(event.request, copy));
                return response;
            }).catch(() => {
                if (event.request.mode === 'navigate') {
                    return caches.match('./index.html');
                }
                return Response.error();
            });
        }));
});
