import { requireOptionalNativeModule } from "expo";
import { PermissionsAndroid, Platform } from "react-native";
import type { Gateway } from "./gateway";
import type { SharingMode } from "@sailfold/shared/location";

type Collector = {
  startLocationCollection: (
    mode: string, revision: string, url: string, authorization: string, interval: number, distance: number,
  ) => Promise<void>;
  stopLocationCollection: (foregroundOnly: boolean) => Promise<void>;
  getLocationCollection: () => Promise<SharingMode | null>;
};

const native = Platform.OS === "android"
  ? requireOptionalNativeModule<Collector>("SailfoldCapabilities") : null;

export const locationCollectorAvailable = !!native?.startLocationCollection;

export async function checkLocationPermission(background: boolean) {
  if (!native || Platform.OS !== "android") return false;
  const { ACCESS_COARSE_LOCATION, ACCESS_FINE_LOCATION, POST_NOTIFICATIONS } = PermissionsAndroid.PERMISSIONS;
  const result = await PermissionsAndroid.requestMultiple([ACCESS_COARSE_LOCATION, ACCESS_FINE_LOCATION]);
  if (![result[ACCESS_COARSE_LOCATION], result[ACCESS_FINE_LOCATION]].includes(PermissionsAndroid.RESULTS.GRANTED))
    return false;
  if (background && Number(Platform.Version) >= 33) {
    const notifications = await PermissionsAndroid.request(POST_NOTIFICATIONS);
    if (notifications !== PermissionsAndroid.RESULTS.GRANTED)
      throw new Error("Android notification permission is off. Enable it in Settings to keep background sharing visible.");
  }
  return true;
}

export async function startLocationCollection(gateway: Gateway, mode: SharingMode, revision: string,
  interval = 300, distance = 75) {
  if (!native) throw new Error("This build cannot collect location. Use an up-to-date Sailfold Android app.");
  const { uri, headers } = await gateway.locationReportTarget();
  await native.startLocationCollection(mode, revision, uri, headers.Authorization, interval, distance);
}

export function stopLocationCollection(foregroundOnly = false) {
  return native?.stopLocationCollection?.(foregroundOnly) ?? Promise.resolve();
}

export function phoneLocationMode() {
  return native?.getLocationCollection?.() ?? Promise.resolve(null);
}
