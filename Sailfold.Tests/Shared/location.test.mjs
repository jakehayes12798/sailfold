import { test } from "node:test";
import assert from "node:assert/strict";
import {
  grantLocation, locationMap, locationStatus, readLocation, setLocationMode,
} from "../../packages/shared/src/location.ts";

test("a delayed or paused report cannot acquire a current map pin on either client", () => {
  const position = { latitude: 0, longitude: 0, accuracyMeters: 32 };
  const share = {
    sharing: { mode: "paused" }, places: [], shareWith: [], grants: [],
    members: ["recent", "stale", "offline", "paused", "unavailable", "permission-denied", "device-unregistered"]
      .map((status) => ({ personId: status, name: "Synthetic member", status, point: position })),
  };
  const view = readLocation(share);
  assert.deepEqual(locationMap(view).pins.map(({ kind }) => kind), ["recent", "stale"]);
  assert.match(locationStatus(view.members[1]), /Stale.*Accuracy/);
  assert.match(locationStatus(view.members[2]), /^Offline$/);
  assert.equal(view.members[3].point, undefined);
  assert.throws(() => readLocation({ ...share, sharing: { mode: "mystery" } }), /invalid Household Location/);
});

test("a response without a collection policy asks for no minimum distance", () => {
  const view = readLocation({ sharing: { mode: "off" }, members: [], places: [], shareWith: [], grants: [] });
  assert.deepEqual(view.collectionPolicy, { intervalSeconds: 300, distanceMeters: 0 });
});

test("saved places remain mapped when sharing is off and antimeridian pins stay close", () => {
  const view = readLocation({
    sharing: { mode: "off" }, members: [], shareWith: [], grants: [],
    places: [
      { id: "east", name: "Synthetic Home", latitude: 0, longitude: 179.98, owned: true },
      { id: "west", name: "Synthetic place", latitude: 0, longitude: -179.98, owned: false },
    ],
  });
  const local = locationMap(view);
  const wide = locationMap(view, true);
  assert.deepEqual(local.pins.map(({ id, kind }) => [id, kind]), [["east", "place"], ["west", "place"]]);
  assert.ok(Math.abs(wide.pins[0].left - wide.pins[1].left) < 1);
});

test("clients send only the consent revision and purpose fields needed by the Gateway", async () => {
  const calls = [];
  const gateway = { call: async (name, args) => calls.push([name, args]) };
  await setLocationMode(gateway, "while-using");
  await setLocationMode(gateway, "paused", "synthetic-revision");
  await grantLocation(gateway, "synthetic-member", "map", "ignored-place");
  await grantLocation(gateway, "synthetic-member", "pulse", "synthetic-place");
  assert.deepEqual(calls, [
    ["set_location_sharing_mode", { mode: "while-using" }],
    ["set_location_sharing_mode", { mode: "paused", expectedRevision: "synthetic-revision" }],
    ["grant_location_access", { member: "synthetic-member", purpose: "map" }],
    ["grant_location_access", { member: "synthetic-member", purpose: "pulse", placeId: "synthetic-place" }],
  ]);
});
