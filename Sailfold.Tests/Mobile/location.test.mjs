import { test } from "node:test";
import assert from "node:assert/strict";
import { act, mount, screen } from "./screen.mjs";

test("the mobile location screen asks before collection and keeps places after pausing", async () => {
  const calls = [];
  let prompt;
  let mode = "off";
  let revision;
  let collectorMode = null;
  const Location = screen("HouseholdLocation", {
    "react-native": {
      Alert: { alert: (title, detail, options) => { prompt = { title, detail, options }; } },
      AppState: { currentState: "active", addEventListener: () => ({ remove() {} }) },
      View: "View", TextInput: "TextInput",
    },
    "react-native-svg": { default: "Svg", Path: "Path", __esModule: true },
    "./locationCollector": {
      locationCollectorAvailable: true,
      checkLocationPermission: async () => { calls.push(["permission"]); return true; },
      phoneLocationMode: async () => collectorMode,
      startLocationCollection: async (_, next, consent) => {
        collectorMode = next;
        calls.push(["collect", next, consent]);
      },
      stopLocationCollection: async () => { collectorMode = null; calls.push(["stop"]); },
    },
  }, "HouseholdLocationScreen");

  const gateway = {
    has: () => true,
    async call(name, args) {
      if (name === "set_location_sharing_mode") {
        calls.push([name, args]);
        mode = args.mode;
        revision = "revision-" + mode;
        return { mode, revision };
      }
      return {
        sharing: { mode, revision }, shareWith: [], grants: [], members: [],
        places: [{ id: "synthetic-home", name: "Synthetic Home", latitude: 0, longitude: 0, owned: true }],
      };
    },
  };
  const view = await mount(Location, { gateway });
  try {
    await view.press("Enable background sharing");
    assert.match(prompt.detail, /persistent Android notification/);
    assert.deepEqual(calls, []);
    await act(async () => prompt.options[1].onPress());
    assert.deepEqual(calls, [
      ["permission"],
      ["set_location_sharing_mode", { mode: "background" }],
      ["collect", "background", "revision-background"],
    ]);
    await view.press("Pause sharing");
    assert.deepEqual(calls.slice(-2), [
      ["stop"],
      ["set_location_sharing_mode", { mode: "paused", expectedRevision: "revision-background" }],
    ]);
    assert.ok(view.find("Label").some((row) => row.children.flat?.().join("").includes("Synthetic Home")));
  } finally {
    await view.close();
  }
});
