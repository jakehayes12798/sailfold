import type { Gateway } from "./gateway.ts";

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
};

export type PushState = "unsupported" | "on" | "ask" | "blocked";

type Enroller = Pick<Gateway, "call" | "has">;
const tool = "register_push_device";

function register(gateway: Enroller, token?: string) {
  return gateway.call(tool, {
    provider: "fcm",
    permissionGranted: token !== undefined,
    ...(token === undefined ? {} : { token }),
  });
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
  await register(gateway, await device.token());
  return "on";
}

/** Registers a replacement token. The token is passed in: asking the device again would re-fire the listener. */
export function followToken(
  gateway: Enroller,
  device: PushDevice,
  failed: (error: unknown) => void,
) {
  return device.onToken((token) => {
    if (gateway.has(tool)) void register(gateway, token).catch(failed);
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
  try {
    await device.unregister();
  } catch (error) {
    failed(error);
  }
}
