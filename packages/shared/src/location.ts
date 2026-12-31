import { GatewayError, object, type GatewayClient } from "./client.ts";

export const locationRead = "get_household_location";
export const locationMode = "set_location_sharing_mode";
export const locationGrant = "grant_location_access";
export const locationRevoke = "revoke_location_access";
export const locationUpdateMs = 60_000;

export const modeLabels = {
  off: "Off",
  paused: "Paused",
  "while-using": "While using",
  background: "Background sharing",
} as const;
export const purposeLabels = {
  map: "Household map",
  pulse: "Pulse proximity",
  weather: "Weather proximity",
  automation: "Automation proximity",
} as const;
const statusLabels = {
  ...modeLabels,
  recent: "Recent",
  stale: "Stale",
  offline: "Offline",
  "permission-denied": "Location permission denied",
  unavailable: "Location unavailable",
  "device-unregistered": "Device disconnected",
} as const;

export type SharingMode = keyof typeof modeLabels;
export type LocationPurpose = keyof typeof purposeLabels;
export type Status = keyof typeof statusLabels;
type Coordinate = { latitude: number; longitude: number };
export type Reading = {
  personId: string;
  name: string;
  status: Status;
  point?: Coordinate & { accuracyMeters: number };
  observedAt?: string;
  receivedAt?: string;
  device?: string;
};
export type Place = Coordinate & { id: string; name: string; owned: boolean };
export type HouseholdLocation = {
  sharing: { mode: SharingMode; revision?: string };
  members: Reading[];
  places: Place[];
  shareWith: { id: string; name: string }[];
  grants: { id: string; member: string; purpose: LocationPurpose; place?: string }[];
  collectionPolicy: { intervalSeconds: number; distanceMeters: number };
};

type Caller = Pick<GatewayClient, "call">;

function contractError() {
  return new GatewayError("The home server returned an invalid Household Location response. Refresh the page or ask the server operator to check the installed Gateway version.");
}

function coordinate(a: Record<string, unknown>): Coordinate | undefined {
  const { latitude, longitude } = a;
  return typeof latitude === "number" && latitude >= -90 && latitude <= 90 &&
    typeof longitude === "number" && longitude >= -180 && longitude <= 180
    ? { latitude, longitude }
    : undefined;
}

export function readLocation(value: unknown): HouseholdLocation {
  const data = object(value);
  const sharing = object(data.sharing);
  const mode = sharing.mode;
  const policy = object(data.collectionPolicy ?? {});
  if (typeof mode !== "string" || !Object.hasOwn(modeLabels, mode) ||
    !Array.isArray(data.members) || !Array.isArray(data.places) ||
    !Array.isArray(data.shareWith) || !Array.isArray(data.grants))
    throw contractError();

  return {
    collectionPolicy: {
      intervalSeconds: typeof policy.intervalSeconds === "number" ? policy.intervalSeconds : 300,
      distanceMeters: typeof policy.distanceMeters === "number" ? policy.distanceMeters : 75,
    },
    sharing: { mode: mode as SharingMode, revision: typeof sharing.revision === "string" ? sharing.revision : undefined },
    members: data.members.map((item: unknown) => {
      const row = object(item);
      const position = object(row.point ?? {});
      const status = row.status;
      if (typeof row.personId !== "string" || typeof row.name !== "string" ||
        typeof status !== "string" || !Object.hasOwn(statusLabels, status)) throw contractError();
      const point = status === "recent" || status === "stale" ? coordinate(position) : undefined;
      const accuracy = position.accuracyMeters;
      return {
        personId: row.personId, name: row.name, status: status as Status,
        point: point && typeof accuracy === "number" && accuracy > 0 && accuracy <= 100_000
          ? { ...point, accuracyMeters: accuracy } : undefined,
        observedAt: typeof row.observedAt === "string" ? row.observedAt : undefined,
        receivedAt: typeof row.receivedAt === "string" ? row.receivedAt : undefined,
        device: typeof row.device === "string" ? row.device : undefined,
      };
    }),
    places: data.places.map((item: unknown) => {
      const row = object(item);
      const point = coordinate(row);
      if (!point || typeof row.id !== "string" || typeof row.name !== "string") throw contractError();
      return { ...point, id: row.id, name: row.name, owned: row.owned === true };
    }),
    shareWith: data.shareWith.map((item: unknown) => {
      const row = object(item);
      if (typeof row.id !== "string" || typeof row.name !== "string") throw contractError();
      return { id: row.id, name: row.name };
    }),
    grants: data.grants.map((item: unknown) => {
      const row = object(item);
      const purpose = row.purpose;
      if (typeof row.id !== "string" || typeof row.member !== "string" ||
        typeof purpose !== "string" || !Object.hasOwn(purposeLabels, purpose)) throw contractError();
      return { id: row.id, member: row.member, purpose: purpose as LocationPurpose,
        place: typeof row.place === "string" ? row.place : undefined };
    }),
  };
}

export const loadLocation = async (gateway: Caller) => readLocation(await gateway.call(locationRead));

export function setLocationMode(gateway: Caller, mode: SharingMode, expectedRevision?: string) {
  return gateway.call(locationMode, expectedRevision ? { mode, expectedRevision } : { mode });
}

export function grantLocation(gateway: Caller, member: string, purpose: LocationPurpose, placeId?: string) {
  return gateway.call(locationGrant, purpose !== "map" && placeId ? { member, purpose, placeId } : { member, purpose });
}

export function revokeLocation(gateway: Caller, grantId: string) {
  return gateway.call(locationRevoke, { grantId });
}

export const savePlaceTool = "add_weather_location";

export function savePlace(gateway: Caller, name: string, latitude: string, longitude: string) {
  const lat = Number(latitude);
  const lon = Number(longitude);
  if (!name.trim() || !latitude.trim() || !longitude.trim() ||
    !coordinate({ latitude: lat, longitude: lon }))
    throw new GatewayError("The name or coordinates are missing or outside their valid ranges. Enter a name, latitude from −90 to 90 and longitude from −180 to 180.");
  return gateway.call(savePlaceTool, { name: name.trim(), latitude: lat, longitude: lon });
}

export function locationStatus(member: Reading) {
  const observed = member.observedAt ? new Date(member.observedAt) : undefined;
  const age = observed && Number.isFinite(observed.getTime()) ? observed.toLocaleString() : undefined;
  return [
    statusLabels[member.status],
    age && ("Observed " + age),
    member.point && ("Accuracy ±" + Math.ceil(member.point.accuracyMeters).toLocaleString() + " m"),
    member.device,
  ].filter(Boolean).join(" · ");
}

export function locationMap(data: HouseholdLocation, overview = false) {
  const pins = [
    ...data.places.map((place) => ({ ...place, kind: "place" as const })),
    ...data.members.flatMap((member) => member.point ? [{
      ...member.point, id: member.personId, name: member.name,
      kind: member.status === "recent" ? "recent" as const : "stale" as const,
    }] : []),
  ];
  if (!pins.length) return { pins: [], viewBox: "-180 -90 360 180", landTransforms: [] };
  const meridian = pins[0]?.longitude ?? 0;
  const latitudes = pins.map((pin) => pin.latitude);
  const centerLat = (Math.max(...latitudes) + Math.min(...latitudes)) / 2;
  const longitudeScale = Math.max(0.01, Math.cos(centerLat * Math.PI / 180));
  const projected = pins.map((pin) => ({
    ...pin,
    east: (((pin.longitude - meridian + 540) % 360) - 180) * longitudeScale,
    north: pin.latitude - centerLat,
  }));
  const minEast = Math.min(...projected.map((pin) => pin.east));
  const maxEast = Math.max(...projected.map((pin) => pin.east));
  const span = Math.max(overview ? 24 : 0.015, maxEast - minEast, 1.6 * (Math.max(...latitudes) - Math.min(...latitudes)));
  const midEast = (minEast + maxEast) / 2;
  const width = span / 0.76;
  const height = span / 1.22;
  const mapPins = projected.map((pin, index) => ({
    id: pin.id, name: pin.name, kind: pin.kind, number: index + 1,
    left: 50 + 76 * (pin.east - midEast) / span,
    top: 50 - 122 * pin.north / span,
  }));
  return {
    pins: mapPins,
    viewBox: [midEast - width / 2, -centerLat - height / 2, width, height].join(" "),
    landTransforms: [-360, 0, 360].map((world) =>
      "translate(" + (world - meridian) * longitudeScale + " 0) scale(" + longitudeScale + " 1)"),
  };
}
