import type { PushDevice } from "./pushState.ts";

// Push is Android only. Metro picks push.android.ts there; other platforms get no device.
export const pushDevice: PushDevice | null = null;
