import {
  allowScreenCaptureAsync,
  enableAppSwitcherProtectionAsync,
  preventScreenCaptureAsync,
} from "expo-screen-capture";

export const protect = {
  capture: preventScreenCaptureAsync,
  allowCapture: allowScreenCaptureAsync,
  canAllowCapture: true,
  prepareCapture: () => enableAppSwitcherProtectionAsync(1),
  switcher: () => enableAppSwitcherProtectionAsync(1),
};
