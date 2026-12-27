import { requireOptionalNativeModule } from "expo";
import { allowScreenCaptureAsync, preventScreenCaptureAsync } from "expo-screen-capture";
import { Platform } from "react-native";

const native = requireOptionalNativeModule<{ protectRecents(): Promise<void> }>(
  "SailfoldCapabilities",
);

export const protect = {
  capture: preventScreenCaptureAsync,
  allowCapture: allowScreenCaptureAsync,
  canAllowCapture: Platform.OS === "android" && Number(Platform.Version) >= 33 && !!native?.protectRecents,
  async prepareCapture() {
    if (!native?.protectRecents)
      throw new Error("Install the current Sailfold app to enable screenshots with app-switcher protection.");
    await native.protectRecents();
  },
};
