import { safeErrorCode } from "./session.ts";

type Protection = {
  capture: () => Promise<void>;
  switcher?: () => Promise<void>;
};
type CaptureControls = {
  capture: () => Promise<void>;
  allowCapture: () => Promise<void>;
  prepareCapture: () => Promise<void>;
};
export type CapturePreference = {
  allowed: boolean;
  safe: boolean;
  error?: string;
};

export function createCapturePreference(
  controls: CaptureControls,
  report: (stage: string, code: string) => void = (stage, code) =>
    console.warn("Sailfold privacy diagnostics", { stage, code }),
) {
  const protectedState: CapturePreference = { allowed: false, safe: true };
  let current = protectedState;
  let pending = Promise.resolve(current);

  async function restore(): Promise<CapturePreference> {
    try {
      await controls.capture();
      return protectedState;
    } catch (error) {
      report("restore-capture", safeErrorCode(error));
      return { allowed: false, safe: false };
    }
  }

  return function setAllowed(allowed: boolean) {
    pending = pending.then(async () => {
      if (current.safe && current.allowed === allowed) return current;
      if (!allowed) {
        current = await restore();
        return current;
      }
      if (!current.safe) return current;
      try {
        await controls.prepareCapture();
      } catch (error) {
        report("capture-preview-protection", safeErrorCode(error));
        return {
          ...protectedState,
          error: "Sailfold couldn’t protect app-switcher previews on this device. Check for device and app updates before trying again.",
        };
      }
      try {
        await controls.allowCapture();
        current = { allowed: true, safe: true };
        return current;
      } catch (error) {
        report("allow-capture", safeErrorCode(error));
        current = await restore();
        return {
          ...current,
          error: "Sailfold couldn’t enable screenshots. Check device restrictions and try again.",
        };
      }
    });
    return pending;
  };
}

export async function enforcePrivacy(
  protect: Protection,
  report: (stage: string, code: string) => void = (stage, code) =>
    console.warn("Sailfold privacy diagnostics", { stage, code }),
): Promise<"ready" | "blocked"> {
  for (const stage of ["capture", "switcher"] as const) {
    try {
      if (stage === "switcher" && !protect.switcher) continue;
      await protect[stage]!();
    } catch (error) {
      report(stage, safeErrorCode(error));
      return "blocked";
    }
  }
  return "ready";
}
