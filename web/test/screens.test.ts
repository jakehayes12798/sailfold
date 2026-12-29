// Screens driven as a member uses them: browser notifications, the choices form, events from other apps, snoozing,
// signing out and the explorer's record view. Every value is synthetic.
import assert from 'node:assert/strict';
import { test, type TestContext } from 'node:test';
import { called, gatewayFor, json } from './fakeGateway.ts';
import { button, click, load, mount, open, react, text, type, until, window } from './dom.ts';

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;
const emptyFeed = { list_activity_events: () => ({ schemaVersion: 1, events: [] }) };

/** The notification tools, holding the saved choices as the Gateway would. */
function preferenceTools(initial: object = {}) {
  let saved: Record<string, unknown> = { careReminders: false, timeZone: 'Etc/UTC', dailyLimit: 3, ...initial };
  return {
    ...emptyFeed,
    get_activity_notification_preferences: () => saved,
    set_activity_notification_preferences: (args: Record<string, unknown>) => (saved = args),
  };
}

/** Stands in for the browser's push service, which jsdom lacks. */
async function pushBrowser(context: TestContext, { subscribed = false, permission = 'default' } = {}) {
  const { browser } = (await load('/src/push.ts')) as typeof import('../src/push.ts');
  const log: string[] = [];
  let current: object | null = null;
  const subscription = () => ({
    endpoint: 'https://push.example.test/synthetic',
    toJSON: () => ({ keys: { p256dh: 'synthetic-p256dh', auth: 'synthetic-auth' } }),
    unsubscribe: async () => {
      log.push('unsubscribe');
      current = null;
      return true;
    },
  });
  if (subscribed) current = subscription();
  context.mock.method(browser, 'needsInstall', () => false);
  context.mock.method(browser, 'supported', () => true);
  context.mock.method(browser, 'permission', () => permission);
  context.mock.method(browser, 'requestPermission', async () => 'granted');
  context.mock.method(browser, 'current', async () => current);
  context.mock.method(browser, 'subscribe', async () => (current = subscription()));
  return log;
}

/** The Gateway's notification addresses, noting each request. */
const pushRoutes = (log: string[]) => (url: string) => {
  if (!url.startsWith('/api/v1/web/push')) return undefined;
  log.push(url.slice('/api/v1/web/'.length));
  return json(url === '/api/v1/web/push' ? { publicKey: 'AQID' } : { enrolled: true });
};

const toggle = () => window.document.querySelector<HTMLInputElement>('input[role="switch"]')!;
const switchReady = () => until(() => toggle() && !toggle().disabled, 'the notification switch');
const flip = () => react.act(async () => toggle().click());

test('the notification switch enrolls this browser, allows care reminders, and turns off again', async (context) => {
  const log = await pushBrowser(context);
  const fake = gatewayFor(preferenceTools(), pushRoutes(log));
  await open('/dashboard/activity');
  await switchReady();
  assert.equal(toggle().checked, false);
  assert.ok(!log.includes('push/subscription'), 'nothing is enrolled before the member asks');

  await flip();
  await until(() => toggle().checked && !toggle().disabled, 'the switch to be on');
  assert.ok(log.includes('push/subscription'));
  assert.equal(called(fake, 'set_activity_notification_preferences')[0].args.careReminders, true);
  // The form below reads the changed choice again.
  await until(() => window.document.querySelector<HTMLInputElement>('.check input')?.checked, 'the saved choice');

  await flip();
  await until(() => !toggle().checked && !toggle().disabled, 'the switch to be off');
  assert.deepEqual(log.slice(-2), ['push/remove', 'unsubscribe']);
});

test('the switch stays on and says what failed when care reminders cannot be allowed', async (context) => {
  const log = await pushBrowser(context);
  gatewayFor(
    {
      ...preferenceTools(),
      set_activity_notification_preferences: () => {
        throw new TypeError('synthetic dropped connection');
      },
    },
    pushRoutes(log),
  );
  await open('/dashboard/activity');
  await switchReady();
  await flip();
  await until(() => text().includes('Notifications could not be changed.'), 'the failure');
  assert.equal(toggle().checked, true);
});

test('a browser that blocks notifications says how to allow them', async (context) => {
  const log = await pushBrowser(context, { permission: 'denied' });
  gatewayFor(preferenceTools(), pushRoutes(log));
  await open('/dashboard/activity');
  await until(() => text().includes('Blocked by this browser.'), 'the reason');
  assert.equal(toggle().disabled, true);
});

test('notification choices are checked, saved and read back', async () => {
  const fake = gatewayFor(preferenceTools({ careReminders: true }));
  await open('/dashboard/activity');
  await until(() => text().includes('Saved time zone: Etc/UTC'), 'the choices');

  await type('Quiet hours start (HH:MM)', '22:00');
  await click('Save');
  await until(() => text().includes('Enter both a start and an end'), 'the refusal');
  assert.equal(called(fake, 'set_activity_notification_preferences').length, 0);

  await type('Quiet hours end (HH:MM)', '07:30');
  await click('Save');
  await until(() => text().includes('Notification preferences saved.'), 'the confirmation');
  const [{ args }] = called(fake, 'set_activity_notification_preferences');
  assert.deepEqual(
    { ...args, timeZone: undefined },
    { careReminders: true, quietStart: 1320, quietEnd: 450, dailyLimit: 3, timeZone: undefined },
  );
});

test('notification choices that cannot be read say so and can be tried again', async () => {
  let answer: object = {};
  // No tool that saves, as for a read-only member.
  gatewayFor({ ...emptyFeed, get_activity_notification_preferences: () => answer });
  await open('/dashboard/activity');
  await until(() => text().includes('Notification choices could not load.'), 'the failure');
  answer = { careReminders: false, timeZone: 'Etc/UTC' };
  await click('Try again');
  await until(() => text().includes('Saved time zone: Etc/UTC'), 'the choices');
  assert.ok(!button('Save'), 'without the tool that saves, no button is offered');
});

test('events from other apps are listed, and only a web address is linked', async () => {
  const event = (n: number, url: string) => ({
    id: id(n),
    type: 'system.alert',
    title: `Synthetic event ${n}`,
    detail: 'Synthetic detail',
    url,
    receivedAt: '2026-12-01T10:00:00Z',
  });
  gatewayFor({
    list_webhook_events: () => ({ events: [event(1, 'https://apps.example.test/one'), event(2, 'javascript:alert(1)')] }),
  });
  await open('/dashboard/activity');
  await until(() => text().includes('Synthetic event 2'), 'the events');
  assert.match(text(), /From your apps/);
  assert.match(text(), /System alert/);
  const links = [...window.document.querySelectorAll('a[target="_blank"]')];
  assert.deepEqual(
    links.map((link) => [link.getAttribute('href'), link.getAttribute('aria-label')]),
    [['https://apps.example.test/one', 'Open: Synthetic event 1']],
  );
});

test('a reminder can be snoozed for a day and the snooze ended', async () => {
  let snoozedUntil: string | undefined;
  const fake = gatewayFor({
    list_activity_events: () => ({
      schemaVersion: 1,
      events: [
        {
          id: id(1),
          updatedAt: '2026-12-01T10:00:00+00:00',
          type: 'care-reminder',
          lens: 'health',
          title: 'Synthetic check-up',
          read: true,
          snoozedUntil,
        },
      ],
    }),
    snooze_activity_event: (args) => {
      snoozedUntil = args.hours ? '2026-12-29T10:00:00Z' : undefined;
      return {};
    },
  });
  await open('/dashboard/activity');
  await click('Snooze 1 day: Synthetic check-up');
  await until(() => text().includes('Snoozed until'), 'the snooze');
  await click('End snooze: Synthetic check-up');
  await until(() => button('Snooze 1 day: Synthetic check-up'), 'the snooze to end');
  assert.deepEqual(
    called(fake, 'snooze_activity_event').map((call) => call.args.hours),
    [24, 0],
  );
});

/** jsdom cannot navigate, so the page's `location` is replaced by one that notes where it was sent. */
function watchLocation(context: TestContext) {
  const sent: string[] = [];
  const real = globalThis.location;
  Object.defineProperty(globalThis, 'location', {
    configurable: true,
    value: {
      get pathname() {
        return window.location.pathname;
      },
      get search() {
        return window.location.search;
      },
      origin: real.origin,
      assign: (address: string) => sent.push(address),
    },
  });
  context.after(() => Object.defineProperty(globalThis, 'location', { configurable: true, value: real }));
  return sent;
}

const signOutRoute = (log: string[], status: number) => (url: string) => {
  if (url !== '/api/v1/web/signout') return pushRoutes(log)(url);
  log.push('signout');
  return json(status === 200 ? { redirect: 'https://identity.example.test/logout' } : { error: 'Synthetic refusal.' }, status);
};

test('signing out drops this browser’s notifications first, then leaves for the sign-out address', async (context) => {
  const sent = watchLocation(context);
  const log = await pushBrowser(context, { subscribed: true });
  gatewayFor(emptyFeed, signOutRoute(log, 200));
  await open('/dashboard/activity');
  await click('Sign out');
  await until(() => sent.length === 1, 'the redirect');
  assert.deepEqual(sent, ['https://identity.example.test/logout']);
  assert.ok(log.indexOf('unsubscribe') >= 0 && log.indexOf('unsubscribe') < log.indexOf('signout'), log.join());
});

test('a refused sign-out says why and stays on the page', async (context) => {
  const sent = watchLocation(context);
  const log = await pushBrowser(context);
  gatewayFor(emptyFeed, signOutRoute(log, 500));
  await open('/dashboard/activity');
  await click('Sign out');
  await until(() => text().includes('Signing out failed with status 500. Synthetic refusal.'), 'the failure');
  assert.deepEqual(sent, []);
  assert.ok(button('Sign out'));
});

const column = (name: string, type = 'text', primaryKey = false) => ({
  name,
  type,
  nullable: false,
  primaryKey,
  visible: true,
  queryable: true,
});
const toPet = { name: 'fk_pet', table: 'synthetic.visit', columns: ['PetId'], target: 'synthetic.pet', targetColumns: ['Id'] };
const tables = [
  {
    name: 'synthetic.visit',
    schema: 'synthetic',
    view: false,
    columns: [column('Id', 'uuid', true), column('PetId', 'uuid'), column('Payload', 'jsonb')],
    foreignKeys: [toPet],
    referencedBy: [],
    indexes: ['ix_synthetic_visit'],
    constraints: ['pk_synthetic_visit'],
  },
  {
    name: 'synthetic.pet',
    schema: 'synthetic',
    view: false,
    columns: [column('Id', 'uuid', true)],
    foreignKeys: [],
    referencedBy: [toPet],
    indexes: [],
    constraints: [],
  },
];

test('a record shows its data, the payload as stored, related records and the table’s schema', async () => {
  const asked: Array<{ table: string; filters?: object[] }> = [];
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    const path = url.slice('/api/v1/web/admin/'.length);
    if (path === 'tables') return json({ tables });
    if (path === 'status') return json({ migrations: [], freshness: [], failures: [] });
    const request = JSON.parse(options!.body as string);
    asked.push(request);
    const row = request.table === 'synthetic.pet' ? { Id: id(2) } : { Id: id(1), PetId: id(2), Payload: '{"a":1}' };
    return json({ table: request.table, total: 1, items: [row], nextCursor: null, hasMore: false, hidden: ['Secret'] });
  }) as typeof fetch;
  await mount('admin/AdminApp.tsx', 'AdminApp', { csrfToken: 'synthetic-token' });

  await click('synthetic.visit');
  await click('Open');
  await until(() => text().includes('Related records'), 'the record');
  assert.deepEqual(asked.at(-1), {
    table: 'synthetic.visit',
    limit: 1,
    full: true,
    filters: [{ column: 'Id', op: 'eq', value: id(1) }],
  });
  assert.match(text(), /Hidden as secret or not yet classified: Secret/);
  const payload = () => window.document.querySelector('pre')!.textContent;
  assert.equal(payload(), '{\n  "a": 1\n}');
  await click('Show as stored');
  assert.equal(payload(), '{"a":1}');

  await click('PetId → synthetic.pet');
  await until(() => asked.at(-1)!.table === 'synthetic.pet', 'the related rows');
  assert.deepEqual(asked.at(-1)!.filters, [{ column: 'Id', op: 'eq', value: id(2) }]);

  await click('Schema');
  await until(() => text().includes('Schema of synthetic.pet'), 'the schema');
  assert.match(text(), /Referenced by synthetic\.visit \(PetId\)/);
  await click('synthetic.visit');
});

test('the notification card shows why this browser could not subscribe', async (context) => {
  const log = await pushBrowser(context);
  const { browser } = (await load('/src/push.ts')) as typeof import('../src/push.ts');
  context.mock.method(browser, 'subscribe', async () => {
    throw new DOMException('synthetic detail', 'NotAllowedError');
  });
  gatewayFor(preferenceTools(), pushRoutes(log));
  await open('/dashboard/activity');
  await switchReady();
  await flip();
  await until(() => text().includes('could not subscribe to notifications (NotAllowedError)'), 'the cause');
  assert.doesNotMatch(text(), /Check your network and reconnect|synthetic detail/);
});

test('the notification card shows the reason the home server refused this browser', async (context) => {
  const log = await pushBrowser(context);
  const refused = "This browser's subscription belongs to another account. Turn notifications off, reload the page and turn them on again.";
  const routes = pushRoutes(log);
  gatewayFor(preferenceTools(), (url) => (url === '/api/v1/web/push/subscription' ? json({ detail: refused }, 409) : routes(url)));
  await open('/dashboard/activity');
  await switchReady();
  await flip();
  await until(() => text().includes(refused), 'the refusal');
  assert.doesNotMatch(text(), /Check your network and reconnect/);
});

test('Home tells the member why a pinned card could not be read', async (context) => {
  context.mock.method(window.localStorage.constructor.prototype, 'getItem', () => {
    throw new window.DOMException('synthetic', 'SecurityError');
  });
  const before = Object.getOwnPropertyDescriptor(globalThis, 'localStorage');
  Object.defineProperty(globalThis, 'localStorage', { value: window.localStorage, configurable: true });
  context.after(() => (before ? Object.defineProperty(globalThis, 'localStorage', before) : Reflect.deleteProperty(globalThis, 'localStorage')));
  await mount('dashboard/Home.tsx', 'Home', {
    name: 'Alex',
    member: 'synthetic-member',
    connection: { ready: true, gateway: { has: () => true, call: async () => [] } },
    onReconnect: () => {},
    navigate: () => {},
    now: new Date(2026, 11, 23, 9),
  });
  await until(() => text().includes('could not read your pinned card (SecurityError)'), 'the cause');
  assert.match(text(), /Allow site storage for Sailfold/);
  assert.doesNotMatch(text(), /Check your network and reconnect/);
});
