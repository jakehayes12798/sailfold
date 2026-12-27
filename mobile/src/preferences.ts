import { requireOptionalNativeModule } from "expo";
import { safeErrorCode } from "./session";
import { appearances, type Appearance } from "./appearance";

type NativePreferences = {
  getAppearance(): Promise<string | null>;
  setAppearance(value: Appearance): Promise<void>;
  hasSessionUnlock(): Promise<boolean>;
  matchesSessionUnlock(member: string): Promise<boolean>;
  setSessionUnlock(member: string | null): Promise<void>;
  getCaptureAllowed(member: string): Promise<boolean>;
  setCaptureAllowed(member: string, allowed: boolean): Promise<void>;
  getHomePin(member: string, household: boolean): Promise<string | null>;
  setHomePin(member: string, household: boolean, tool: string): Promise<void>;
};

class PinStorageUnavailable extends Error {}

const native = requireOptionalNativeModule<NativePreferences>(
  "SailfoldCapabilities",
);

export async function loadAppearance(): Promise<Appearance> {
  const value = (await native?.getAppearance?.()) as Appearance | undefined;
  return value && appearances.includes(value) ? value : "system";
}

export async function storeAppearance(value: Appearance) {
  if (!native?.setAppearance)
    throw new Error("This build cannot save appearance settings. Install the current Sailfold app and try again.");
  await native.setAppearance(value);
}

export const unlockSupported = !!native?.setSessionUnlock;

export async function hasUnlock() {
  return (await native?.hasSessionUnlock?.()) === true;
}

export async function matchesUnlock(member: string) {
  return (await native?.matchesSessionUnlock?.(member)) === true;
}

export async function storeUnlock(member: string | null) {
  if (!native?.setSessionUnlock)
    throw new Error("This build cannot save the unlock setting. Install the current Sailfold app and try again.");
  await native.setSessionUnlock(member);
}

export async function loadCaptureAllowed(member: string) {
  return (await native?.getCaptureAllowed?.(member)) === true;
}

export async function storeCaptureAllowed(member: string, allowed: boolean) {
  if (!native?.setCaptureAllowed)
    throw new Error("This build cannot save screenshot settings. Install the current Sailfold app and try again.");
  await native.setCaptureAllowed(member, allowed);
}

export async function loadPin(member: string, household: boolean) {
  return (await native?.getHomePin?.(member, household)) ?? "";
}

export async function storePin(
  member: string,
  household: boolean,
  tool: string,
) {
  if (!native?.setHomePin)
    throw new PinStorageUnavailable(
      "This build does not include Home preferences. Install the current Sailfold app to save pins.",
    );
  await native.setHomePin(member, household, tool);
}

export function pinFailure(error: unknown, operation: "load" | "save") {
  if (error instanceof PinStorageUnavailable) return error.message;

  console.warn("Sailfold Home preference diagnostic", {
    operation,
    code: safeErrorCode(error),
  });
  const recovery =
    " If the problem continues, ask your home server operator to check the device log for the Home preference diagnostic.";
  return operation === "save"
    ? "Your device couldn’t save the Home pin in preference storage. Check device storage and try again." +
        recovery
    : "Your device couldn’t read saved Home pins from preference storage. Restart Sailfold to try loading them again, or choose a new pin." +
        recovery;
}
