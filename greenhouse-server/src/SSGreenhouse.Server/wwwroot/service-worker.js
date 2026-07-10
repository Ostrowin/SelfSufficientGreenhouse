// SSGreenhouse dashboard service worker (plan §W6 — "easy half": installable + offline shell).
// Deliberately minimal: it makes the app installable and gives a friendly offline page.
// It does NOT try to serve live data offline — that's an Interactive Server (SignalR)
// concern and would need WASM components (later part of W6). No Web Push here yet.

const CACHE = 'ssgh-shell-v1';

// App-shell assets safe to precache. We avoid _framework/* and blazor.web.js so Blazor
// can always fetch fresh interactive runtime and we never pin a stale build.
const SHELL = [
    '/offline.html',
    '/manifest.webmanifest',
    '/icon-192.png',
    '/icon-512.png',
    '/app.css',
];

self.addEventListener('install', (event) => {
    event.waitUntil(
        caches.open(CACHE).then((cache) => cache.addAll(SHELL)).then(() => self.skipWaiting())
    );
});

self.addEventListener('activate', (event) => {
    event.waitUntil(
        caches.keys()
            .then((keys) => Promise.all(keys.filter((k) => k !== CACHE).map((k) => caches.delete(k))))
            .then(() => self.clients.claim())
    );
});

self.addEventListener('fetch', (event) => {
    const req = event.request;
    if (req.method !== 'GET') return;

    const url = new URL(req.url);
    if (url.origin !== self.location.origin) return; // never touch cross-origin

    // Navigations: try the network (needed for live SignalR app), fall back to offline page.
    if (req.mode === 'navigate') {
        event.respondWith(
            fetch(req).catch(() => caches.match('/offline.html'))
        );
        return;
    }

    // Our own static shell assets: cache-first for instant load + offline availability.
    if (SHELL.includes(url.pathname)) {
        event.respondWith(
            caches.match(req).then((cached) => cached || fetch(req))
        );
    }
});
