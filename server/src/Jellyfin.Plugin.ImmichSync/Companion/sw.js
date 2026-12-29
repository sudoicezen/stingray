/* Stingray Web's service worker: makes it installable as an app. It keeps no copies of pages or data: everything
   comes from the server as usual (the page's files carry the version, so updates show at once). When the server
   can't be reached, the app says so instead of the browser's error page. */
self.addEventListener('install', function () { self.skipWaiting(); });
self.addEventListener('activate', function (e) { e.waitUntil(self.clients.claim()); });
self.addEventListener('fetch', function (e) {
  if (e.request.mode !== 'navigate') return;
  e.respondWith(fetch(e.request).catch(function () {
    return new Response('<!DOCTYPE html><meta name="viewport" content="width=device-width,initial-scale=1"><title>Stingray</title>' +
      '<body style="background:#101318;color:#fff;font:16px system-ui;display:grid;place-items:center;min-height:90vh;text-align:center">' +
      '<div><h2>Can\u2019t reach your server</h2><p style="color:#9aa3ae">Check your connection, then try again.</p>' +
      '<button onclick="location.reload()" style="background:#12a6dc;color:#fff;border:0;border-radius:8px;padding:10px 18px;font:inherit">Try again</button></div>',
      { headers: { 'Content-Type': 'text/html; charset=utf-8' } });
  }));
});
