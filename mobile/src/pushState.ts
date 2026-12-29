import type { Gateway } from "./gateway.ts";
import { safeErrorCode } from "./session.ts";

export type PushPermission = { granted: boolean; canAskAgain: boolean };

/** The native notification calls the app needs. Android supplies them; other platforms have none. */
export type PushDevice = {
  permission(): Promise<PushPermission>;
  request(): Promise<PushPermission>;
  token(): Promise<string>;
  onToken(listener: (token: string) => void): () => void;
  onTap(listener: (path: unknown) => void): () => void;
  unregister(): Promise<void>;
  openSettings(): Promise<void>;
  /** A saved note that this phone's token still has to be withdrawn, so that it outlives the app. */
  withdrawal: { pending(): boolean; mark(pending: boolean): void };
};

export type PushState = "unsupported" | "on" | "ask" | "blocked";

type Enroller = Pick<Gateway, "call" | "has">;
type Failed = (error: unknown) => void;
const tool = "register_push_device";
const operations = new WeakMap<PushDevice, Promise<unknown>>();
const withdrawing = new WeakSet<PushDevice>();

function inOrder<T>(device: PushDevice, work: () => Promise<T>): Promise<T> {
  const next = (operations.get(device) ?? Promise.resolve()).then(work);
  operations.set(device, next.catch(() => {}));
  return next;
}

function register(gateway: Enroller, token?: string) {
  return gateway.call(tool, {
    provider: "fcm",
    permissionGranted: token !== undefined,
    ...(token === undefined ? {} : { token }),
  });
}

function noteFailed(error: unknown) {
  console.warn("Sailfold push diagnostic", { operation: "withdrawal-note", code: safeErrorCode(error) });
}

function mark(device: PushDevice, pending: boolean, failed: Failed) {
  try {
    device.withdrawal.mark(pending);
  } catch (error) {
    failed(error);
  }
}

// Noted first, so that a failure or a closed app leaves the withdrawal to be retried.
async function withdraw(device: PushDevice, failed: Failed) {
  mark(device, true, failed);
  withdrawing.add(device);
  try {
    await device.unregister();
    mark(device, false, failed);
  } catch (error) {
    failed(error);
  } finally {
    withdrawing.delete(device);
  }
}

/** Finishes a token withdrawal that failed or was interrupted. */
export async function retryWithdrawal(device: PushDevice | null, failed: Failed) {
  if (!device) return;
  await inOrder(device, async () => {
    if (device.withdrawal.pending()) await withdraw(device, failed);
  }).catch(failed);
}

/**
 * Tells the Gateway what this phone can receive: the current token when notifications are
 * allowed, or that they are off. Only `ask` shows the Android permission prompt.
 */
export async function syncPush(
  gateway: Enroller,
  device: PushDevice | null,
  ask = false,
): Promise<PushState> {
  if (!device || !gateway.has(tool)) return "unsupported";
  const permission = ask ? await device.request() : await device.permission();
  if (!permission.granted) {
    await register(gateway);
    return permission.canAskAgain ? "ask" : "blocked";
  }
  await inOrder(device, async () => {
    await register(gateway, await device.token());
    mark(device, false, noteFailed);
  });
  return "on";
}

/** Registers a replacement token. The token is passed in: asking the device again would re-fire the listener. */
export function followToken(
  gateway: Enroller,
  device: PushDevice,
  failed: (error: unknown) => void,
) {
  return device.onToken((token) => {
    // Enrollment will request the current token after any in-flight withdrawal completes.
    if (!withdrawing.has(device) && gateway.has(tool)) void register(gateway, token).catch(failed);
  });
}

/** Stops delivery before sign-out. Both steps are attempted; neither may block signing out. */
export async function disablePush(
  gateway: Enroller | undefined,
  device: PushDevice | null,
  failed: (error: unknown) => void,
) {
  if (!device) return;
  try {
    if (gateway?.has(tool)) await register(gateway);
  } catch (error) {
    failed(error);
  }
  await inOrder(device, () => withdraw(device, failed));
}
