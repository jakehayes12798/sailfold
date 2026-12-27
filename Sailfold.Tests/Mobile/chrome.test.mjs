import { test } from "node:test";
import assert from "node:assert/strict";
import { chrome } from "../../mobile/src/chrome.ts";
test("status icons contrast with the workspace inset and the dark sign-in screen", () => {
  const light = chrome(true, false);
  assert.equal(light.barStyle, "dark-content");
  assert.equal(light.palette.canvas, "#F7F6F2");
  for (const state of [
    chrome(true, true),
    chrome(false, false),
    chrome(false, true),
  ]) {
    assert.equal(state.barStyle, "light-content");
    assert.equal(state.palette.canvas, "#0F1022");
  }
});
