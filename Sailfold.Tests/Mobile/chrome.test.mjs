import { test } from "node:test";
import assert from "node:assert/strict";
import { chrome } from "../../mobile/src/chrome.ts";
test("status icons contrast with the light and dark insets", () => {
  const light = chrome(false);
  assert.equal(light.barStyle, "dark-content");
  assert.equal(light.palette.canvas, "#F7F6F2");
  const dark = chrome(true);
  assert.equal(dark.barStyle, "light-content");
  assert.equal(dark.palette.canvas, "#0F1022");
});
