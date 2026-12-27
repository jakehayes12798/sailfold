import assert from "node:assert/strict";
import { test } from "node:test";
import { mount, mobileModule, screen } from "./screen.mjs";
import { darkAppearance } from "../../mobile/src/appearance.ts";

test("explicit appearance works independently of the device theme", () => {
  assert.equal(darkAppearance("system", "dark"), true);
  assert.equal(darkAppearance("system", "light"), false);
  assert.equal(darkAppearance("light", "dark"), false);
  assert.equal(darkAppearance("dark", "light"), true);
});

test("appearance reloads from device storage and invalid values use System", async () => {
  let saved = "unknown";
  const preferences = mobileModule("preferences.ts", {
    expo: {
      requireOptionalNativeModule: () => ({
        getAppearance: async () => saved,
        setAppearance: async (value) => { saved = value; },
      }),
    },
  });
  assert.equal(await preferences.loadAppearance(), "system");
  await preferences.storeAppearance("dark");
  assert.equal(await preferences.loadAppearance(), "dark");
  const unavailable = mobileModule("preferences.ts", {
    expo: { requireOptionalNativeModule: () => null },
  });
  assert.equal(await unavailable.loadAppearance(), "system");
  await assert.rejects(unavailable.storeAppearance("dark"), /Install the current/);
});

test("Settings identifies the selected choice and reports a save error", async () => {
  const Settings = screen("Settings", { "react-native": { ScrollView: "ScrollView" } });
  let selected;
  const props = {
    appearance: "system", busy: false, error: "",
    chooseAppearance: async (value) => { selected = value; },
  };
  const view = await mount(Settings, props);
  try {
    assert.equal(view.find("Action").find((action) => action.selected).title, "System");
    await view.press("Dark");
    assert.equal(selected, "dark");
    await view.update({ ...props, appearance: "dark" });
    assert.equal(view.find("Action").find((action) => action.selected).title, "Dark");
    await view.update({ ...props, busy: true, error: "Check device storage." });
    assert.ok(view.find("Action").every((action) => action.disabled));
    assert.equal(view.find("Label").find((label) => label.kind === "alert").children, "Check device storage.");
  } finally {
    await view.close();
  }
});
