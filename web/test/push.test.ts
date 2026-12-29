import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import { message } from '@sailfold/shared/client';
import { allowCareReminders, forgetPush, pushState, syncPush, turnOff, turnOn, type PushBrowser, type Subscription } from '../src/push.ts';

const key = 'AQID';
const id = '0f8fad5b-d9cb-469f-a165-70867728950e';

/** A browser with no real push service: it remembers the subscription and what was asked of it. */
function device(overrides: Partial<PushBrowser> = {}, subscribed = false, madeFor = [1, 2, 3]) {
  const log: string[] = [];
  let subscription: Subscription | null = null;
  const make = (bytes: number[]): Subscription => ({
    endpoint: 'https://fcm.googleapis.com/fcm/send/synthetic',
    options: { applicationServerKey: new Uint8Array(bytes).buffer },
    toJSON: () => ({ keys: { p256dh: 'synthetic-p256dh', auth: 'synthetic-auth' } }),
    unsubscribe: async () => {
      log.push('unsubscribe');
      subscription = null;
      return true;
    },
  });
  if (subscribed) subscription = make(madeFor);
  const browser: PushBrowser = {
    needsInstall: () => false,
    supported: () => true,
    permission: () => 'default',
    requestPermission: async () => {
      log.push('ask');
      return 'granted';
    },
    current: async () => subscription,
    subscribe: async () => {
      log.push('subscribe');
      return (subscription = make([1, 2, 3]));
    },
    ...overrides,
  };
  return { browser, log };
}

function gateway(answers: { enrolled?: boolean; publicKey?: string | null; status?: number; error?: string } = {}) {
  const requests: { path: string; body?: Record<string, unknown>; csrf: string }[] = [];
  const send = (async (path: string, init: RequestInit) => {
    requests.push({
      path,
      body: init.body ? JSON.parse(String(init.body)) : undefined,
      csrf: (init.headers as Record<string, string>)['Sailfold-CSRF']!,
    });
    if (answers.status && init.method === 'POST') return Response.json({ error: answers.error }, { status: answers.status });
    if (path === '/api/v1/web/push') return Response.json({ publicKey: answers.publicKey === undefined ? key : answers.publicKey });
    return Response.json({ enrolled: answers.enrolled ?? true, removed: 1 });
  }) as typeof fetch;
  return { server: { csrfToken: 'synthetic-csrf', send }, requests };
}

test('opening the screen never asks for permission or enrolls', async () => {
  const { browser, log } = device();
  const { server, requests } = gateway();
  assert.equal(await pushState(server, browser), 'off');
  await syncPush(server, browser);
  assert.deepEqual(log, []);
  assert.deepEqual(requests.map((request) => request.path), ['/api/v1/web/push']);
});

test('choosing notifications asks, subscribes and enrolls with the CSRF header', async () => {
  const { browser, log } = device();
  const { server, requests } = gateway();
  assert.equal(await turnOn(server, browser), 'on');
  assert.deepEqual(log, ['ask', 'subscribe']);
  assert.deepEqual(requests.at(-1), {
    path: '/api/v1/web/push/subscription',
    csrf: 'synthetic-csrf',
    body: {
      endpoint: 'https://fcm.googleapis.com/fcm/send/synthetic',
      keys: { p256dh: 'synthetic-p256dh', auth: 'synthetic-auth' },
      enable: true,
    },
  });
});

test('a refused prompt, a refused enrollment and a Gateway without a key leave nothing subscribed', async () => {
  const refused = device({ requestPermission: async () => 'denied' });
  assert.equal(await turnOn(gateway().server, refused.browser), 'blocked');
  assert.deepEqual(refused.log, []);

  const failed = device();
  await assert.rejects(turnOn(gateway({ status: 409, error: 'Synthetic refusal. Retry.' }).server, failed.browser), /Synthetic refusal/);
  assert.equal(await failed.browser.current(), null);

  const unset = device();
  assert.equal(await turnOn(gateway({ publicKey: null }).server, unset.browser), 'unavailable');
  assert.deepEqual(unset.log, ['ask']);
});

test('a browser that cannot subscribe shows the member why', async () => {
  const broken = device({
    subscribe: async () => {
      throw new DOMException('synthetic detail', 'NotAllowedError');
    },
  });
  await assert.rejects(turnOn(gateway().server, broken.browser), (cause) =>
    /could not subscribe to notifications \(NotAllowedError\)/.test(message(cause)),
  );
});

test('a sign-in keeps its own subscription and drops one the Gateway no longer holds for this member', async () => {
  const mine = device({}, true);
  const kept = gateway({ enrolled: true });
  await syncPush(kept.server, mine.browser);
  assert.equal(kept.requests.at(-1)!.body!.enable, false);
  assert.deepEqual(mine.log, []);

  const others = device({}, true);
  await syncPush(gateway({ enrolled: false }).server, others.browser);
  assert.deepEqual(others.log, ['unsubscribe']);

  const rotated = device({}, true, [9, 9, 9]);
  const server = gateway();
  assert.equal(await pushState(server.server, rotated.browser), 'off');
  assert.deepEqual(rotated.log, ['unsubscribe']);
  assert.equal(server.requests.length, 1);
});

test('turning off unsubscribes even when the Gateway cannot be told, and sign-out never waits long', async () => {
  const one = device({}, true);
  const told = gateway();
  assert.equal(await turnOff(told.server, one.browser), 'off');
  assert.equal(told.requests[0]!.body!.endpoint, 'https://fcm.googleapis.com/fcm/send/synthetic');

  const two = device({}, true);
  await assert.rejects(turnOff(gateway({ status: 503, error: 'Synthetic outage.' }).server, two.browser), /outage/);
  assert.deepEqual(two.log, ['unsubscribe']);

  const three = device({}, true);
  await forgetPush(three.browser);
  assert.deepEqual(three.log, ['unsubscribe']);
  await forgetPush(device({ current: () => new Promise(() => {}) }).browser, 5);
});

test('unsupported browsers and an uninstalled iPhone page are explained, not asked', async () => {
  const { server, requests } = gateway();
  assert.equal(await pushState(server, device({ needsInstall: () => true }).browser), 'install');
  assert.equal(await pushState(server, device({ supported: () => false }).browser), 'unsupported');
  assert.equal(requests.length, 0);
});

test('turning a browser on allows care reminders only when they were off, keeping the other choices', async () => {
  const saved: unknown[] = [];
  const choices = (careReminders: boolean) => ({
    call: async (tool: string, args?: object) => {
      if (tool === 'set_activity_notification_preferences') saved.push(args);
      return { careReminders, quietStart: 1320, quietEnd: 420, timeZone: 'UTC', dailyLimit: 3 };
    },
  });
  assert.equal(await allowCareReminders(choices(true)), false);
  assert.deepEqual(saved, []);
  assert.equal(await allowCareReminders(choices(false)), true);
  const { timeZone, ...rest } = saved[0] as Record<string, unknown>;
  assert.ok(timeZone);
  assert.deepEqual(rest, { careReminders: true, quietStart: 1320, quietEnd: 420, dailyLimit: 3 });
});

/** Runs the service worker file against a fake worker scope. */
function worker(windows: { postMessage: (message: unknown) => void; focus: () => void }[] = []) {
  const handlers: Record<string, (event: any) => void> = {};
  const shown: [string, any][] = [];
  const opened: string[] = [];
  const self = {
    addEventListener: (name: string, handler: (event: any) => void) => (handlers[name] = handler),
    registration: { showNotification: async (title: string, options: object) => void shown.push([title, options]) },
    clients: { matchAll: async () => windows, openWindow: async (path: string) => void opened.push(path) },
  };
  runInNewContext(readFileSync(new URL('../public/sw.js', import.meta.url), 'utf8'), { self });
  const fire = async (name: string, event: object) => {
    let done: unknown;
    handlers[name]!({ ...event, waitUntil: (promise: unknown) => (done = promise) });
    await done;
  };
  return { fire, shown, opened };
}

const click = (path: unknown) => ({ notification: { close: () => {}, data: { path } } });

test('every push shows the generic notification, even an unreadable one', async () => {
  const { fire, shown } = worker();
  await fire('push', { data: { json: () => ({ title: 'Sailfold', body: 'Open Sailfold to check Activity.', tag: 't' }) } });
  await fire('push', { data: null });
  assert.deepEqual(shown.map(([title, options]) => [title, options.body]), [
    ['Sailfold', 'Open Sailfold to check Activity.'],
    ['Sailfold', 'Open Sailfold to check Activity.'],
  ]);
});

test('a click opens only a reminder path of this app, reusing an open window', async () => {
  const closed = worker();
  await closed.fire('notificationclick', click(`/activity/health/${id}`));
  await closed.fire('notificationclick', click('https://attacker.example/'));
  assert.deepEqual(closed.opened, [`/dashboard/activity/health/${id}`, '/dashboard/activity']);

  const messages: unknown[] = [];
  const open = worker([{ postMessage: (message) => messages.push({ ...(message as object) }), focus: () => {} }]);
  await open.fire('notificationclick', click(`/activity/pets/${id}`));
  assert.deepEqual(messages, [{ type: 'sailfold:open', path: `/dashboard/activity/pets/${id}` }]);
  assert.deepEqual(open.opened, []);
});
