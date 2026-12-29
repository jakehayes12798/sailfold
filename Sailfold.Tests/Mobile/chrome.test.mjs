import { test } from "node:test";
import assert from "node:assert/strict";
import { chrome } from "../../mobile/src/chrome.ts";
test("status icons contrast with the light and dark insets", () => {
  const light = chrome(false);
  assert.equal(light.barStyle, "dark-content");
  assert.equal(light.palette.canvas, "#EEEFF8");
  const dark = chrome(true);
  assert.equal(dark.barStyle, "light-content");
  assert.equal(dark.palette.canvas, "#0C0D1D");
});
