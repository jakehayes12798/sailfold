import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";

const require = createRequire(
  new URL("../../mobile/package.json", import.meta.url),
);
const { protectActivity } = require("./plugins/secure-android-window.js");

test("each new Android activity is secured before React mounts", () => {
  const template = [
    "  override fun onCreate(savedInstanceState: Bundle?) {",
    "    setTheme(R.style.AppTheme)",
    "    super.onCreate(null)",
    "  }",
  ].join("\n");
  const secured = protectActivity(template, "kt");
  assert.match(secured, /FLAG_SECURE\)\n    super\.onCreate\(null\)/);
  assert.equal(protectActivity(secured, "kt"), secured);
  assert.throws(
    () => protectActivity(template, "java"),
    /Update secure-android-window/,
  );
  assert.throws(
    () => protectActivity("unexpected template", "kt"),
    /before building/,
  );
});
