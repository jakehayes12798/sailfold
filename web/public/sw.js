// Web Push only: this worker caches nothing and handles no requests. The Gateway sends generic text and a reminder path.
const reminder = /^\/activity\/(health|pets)\/[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

self.addEventListener('push', (event) => {
  let data = {};
  try {
    data = event.data.json();
  } catch {
    // Every push must show a notification, so an unreadable one shows the generic text.
  }
  event.waitUntil(
    self.registration.showNotification(data.title || 'Sailfold', {
      body: data.body || 'Open Sailfold to check Activity.',
      tag: data.tag,
      icon: '/assets/brand/sailfold-180.png',
      data: { path: data.path },
    }),
  );
});

self.addEventListener('notificationclick', (event) => {
  event.notification.close();
  const sent = event.notification.data?.path;
  // Only our own reminder paths. The page asks the Gateway again before it shows the reminder.
  const path = '/dashboard' + (typeof sent === 'string' && reminder.test(sent) ? sent : '/activity');
  event.waitUntil(
    self.clients.matchAll({ type: 'window', includeUncontrolled: true }).then((windows) => {
      if (!windows.length) return self.clients.openWindow(path);
      windows[0].postMessage({ type: 'guardianeye:open', path });
      return windows[0].focus();
    }),
  );
});
