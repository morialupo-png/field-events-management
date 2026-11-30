/*
 * Service Worker for Web Push (Mode B - browser closed).
 * The browser wakes this script when the push service delivers a message, even with no tab open.
 * Kept as plain JS (not bundled) so it is served from the site root with root scope.
 */
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()));

self.addEventListener('push', (event) => {
  let data = { title: 'ניהול אירועי שטח', body: '', url: '/' };
  try { data = { ...data, ...event.data.json() }; } catch { /* non-JSON payload */ }

  event.waitUntil(
    self.registration.showNotification(data.title, {
      body: data.body,
      dir: 'rtl',
      lang: 'he',
      tag: data.url,          // collapse repeated notifications about the same event
      renotify: true,
      requireInteraction: data.type === 'EventCreated' || data.type === 'EventAssigned',
      data: { url: data.url }
    })
  );
});

// Click => focus an existing tab and navigate it, or open a new one, directly on the relevant screen.
self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const target = new URL(event.notification.data?.url ?? '/', self.location.origin).href;

  event.waitUntil((async () => {
    const all = await self.clients.matchAll({ type: 'window', includeUncontrolled: true });
    const sameOrigin = all.find((c) => c.url.startsWith(self.location.origin));
    if (sameOrigin) {
      await sameOrigin.focus();
      return sameOrigin.navigate(target);
    }
    return self.clients.openWindow(target);
  })());
});
