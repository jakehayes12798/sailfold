import { preferenceArguments, readPreferences } from '@sailfold/shared/activity';
import { problemText, type GatewayClient } from '@sailfold/shared/client';
import { csrfHeader } from './session.ts';

/** Where browser notifications stand for this member in this browser. */
export type PushState = 'install' | 'unsupported' | 'unavailable' | 'blocked' | 'off' | 'on';

export type Subscription = {
  endpoint: string;
  options?: { applicationServerKey: ArrayBuffer | null };
  toJSON: () => { keys?: Record<string, string> };
  unsubscribe: () => Promise<boolean>;
};

/** What the screen needs from the browser, so tests can stand in for it. */
export type PushBrowser = {
  /** True on an iPhone or iPad page that must be added to the Home Screen before it can receive notifications. */
  needsInstall: () => boolean;
  supported: () => boolean;
  permission: () => NotificationPermission;
  requestPermission: () => Promise<NotificationPermission>;
  current: () => Promise<Subscription | null>;
  subscribe: (publicKey: string) => Promise<Subscription>;
};

const base64url = (bytes: ArrayBuffer) =>
  btoa(String.fromCharCode(...new Uint8Array(bytes)))
    .replaceAll('+', '-')
    .replaceAll('/', '_')
    .replaceAll('=', '');

const fromBase64url = (value: string) =>
  Uint8Array.from(atob(value.replaceAll('-', '+').replaceAll('_', '/')), (c) => c.charCodeAt(0));

const hasPush = () => 'serviceWorker' in navigator && 'PushManager' in globalThis && 'Notification' in globalThis;

export const browser: PushBrowser = {
  needsInstall: () => !hasPush() && /iPhone|iPad/.test(navigator.userAgent) && !(navigator as { standalone?: boolean }).standalone,
  supported: hasPush,
  permission: () => Notification.permission,
  requestPermission: () => Notification.requestPermission(),
  async current() {
    const registration = await navigator.serviceWorker.getRegistration('/');
    return (await registration?.pushManager.getSubscription()) ?? null;
  },
  async subscribe(publicKey) {
    await navigator.serviceWorker.register('/sw.js');
    const registration = await navigator.serviceWorker.ready;
    return registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: fromBase64url(publicKey) });
  },
};

type Server = { csrfToken: string; send?: typeof fetch };

async function call<T>({ csrfToken, send = fetch }: Server, path: string, body?: object): Promise<T> {
  const response = await send(path, {
    method: body ? 'POST' : 'GET',
    credentials: 'same-origin',
    cache: 'no-store',
    headers: { [csrfHeader]: csrfToken, ...(body && { 'Content-Type': 'application/json' }) },
    body: body && JSON.stringify(body),
  });
  if (!response.ok) {
    const told = problemText(await response.json().catch(() => null));
    throw new Error(
      told ||
        `The Gateway answered ${response.status} to ${path}. ${response.status === 429 ? 'Wait one minute and try again.' : 'Reload the page; if it repeats, check the Gateway log.'}`,
    );
  }
  return (await response.json()) as T;
}

const save = (server: Server, subscription: Subscription, enable: boolean) =>
  call<{ enrolled: boolean }>(server, '/api/v1/web/push/subscription', {
    endpoint: subscription.endpoint,
    keys: subscription.toJSON().keys,
    enable,
  });

/** The Gateway's public key, or null when browser notifications are not set up there. */
const publicKey = async (server: Server) => (await call<{ publicKey: string | null }>(server, '/api/v1/web/push')).publicKey;

/** A subscription made for an earlier key can never be delivered to again. */
const outdated = (subscription: Subscription, key: string) => {
  const used = subscription.options?.applicationServerKey;
  return !!used && base64url(used) !== key;
};

/**
 * Reads the state, and on the way records that this member is signed in here. A subscription the Gateway no longer holds
 * for them (signed out everywhere, or another member's) is dropped from the browser.
 */
export async function pushState(server: Server, device: PushBrowser = browser): Promise<PushState> {
  if (device.needsInstall()) return 'install';
  if (!device.supported()) return 'unsupported';
  const key = await publicKey(server);
  if (!key) return 'unavailable';
  if (device.permission() === 'denied') return 'blocked';
  const subscription = await device.current();
  if (!subscription) return 'off';
  if (!outdated(subscription, key) && (await save(server, subscription, false)).enrolled) return 'on';
  await subscription.unsubscribe();
  return 'off';
}

/** Run after each sign-in. A browser that never subscribed is left alone, with no request. */
export async function syncPush(server: Server, device: PushBrowser = browser): Promise<void> {
  if (device.supported() && (await device.current())) await pushState(server, device);
}

/** Asks for permission, so call it straight from the member's click. */
export async function turnOn(server: Server, device: PushBrowser = browser): Promise<PushState> {
  const permission = await device.requestPermission();
  if (permission !== 'granted') return permission === 'denied' ? 'blocked' : 'off';
  const key = await publicKey(server);
  if (!key) return 'unavailable';
  let subscription = await device.current();
  if (subscription && outdated(subscription, key)) {
    await subscription.unsubscribe();
    subscription = null;
  }
  subscription ??= await device.subscribe(key);
  try {
    await save(server, subscription, true);
  } catch (cause) {
    await subscription.unsubscribe();
    throw cause;
  }
  return 'on';
}

/** Nothing is sent while the member's care reminder notifications are off, so turning a browser on allows them. */
export async function allowCareReminders(gateway: Pick<GatewayClient, 'call'>): Promise<boolean> {
  const preferences = readPreferences(await gateway.call('get_activity_notification_preferences'));
  if (preferences.careReminders) return false;
  const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
  await gateway.call('set_activity_notification_preferences', preferenceArguments({ ...preferences, careReminders: true }, timeZone));
  return true;
}

/** Stops this browser. */
export async function turnOff(server: Server, device: PushBrowser = browser): Promise<PushState> {
  const subscription = await device.current();
  try {
    if (subscription) await call(server, '/api/v1/web/push/remove', { endpoint: subscription.endpoint });
  } finally {
    // Unsubscribing stops delivery to this browser even when the Gateway could not be told.
    await subscription?.unsubscribe();
  }
  return 'off';
}

/** Unsubscribes before sign-out. It never delays or blocks signing out for long: the Gateway removes the row as well. */
export async function forgetPush(device: PushBrowser = browser, patience = 3000): Promise<void> {
  if (!device.supported()) return;
  const unsubscribe = async () => {
    await (await device.current())?.unsubscribe();
  };
  await Promise.race([unsubscribe(), new Promise<void>((resolve) => void setTimeout(resolve, patience))]).catch((cause) =>
    console.warn('This browser could not unsubscribe from notifications at sign-out.', cause),
  );
}
