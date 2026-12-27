import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { dirname, join } from "node:path";
import { test } from "node:test";

// pnpm-workspace.yaml forces simple-plist onto a patched, ESM-only plist. Only the iOS
// prebuild loads this chain, so the Android bundle would not notice if it stopped working.
const root = createRequire(new URL("../../mobile/package.json", import.meta.url));
const fromExpo = createRequire(root.resolve("expo/package.json"));
const fromPlugins = createRequire(fromExpo.resolve("@expo/config-plugins/package.json"));
const fromXcode = createRequire(fromPlugins.resolve("xcode"));
const simplePlist = fromXcode("simple-plist");

test("Xcode tooling writes and reads property lists with the patched plist", () => {
  const entry = createRequire(fromXcode.resolve("simple-plist")).resolve("plist");
  const { version } = JSON.parse(readFileSync(join(dirname(entry), "../package.json"), "utf8"));
  const [major, minor, patch] = version.split(".").map(Number);
  assert.ok(
    major > 5 || (major === 5 && (minor > 0 || patch >= 1)),
    `plist ${version} is below 5.0.1; restore the simple-plist>plist override in mobile/pnpm-workspace.yaml and run pnpm install`,
  );

  const value = { CFBundleName: "Example & Co", UIDeviceFamily: [1, 2], Enabled: true };
  assert.deepEqual(simplePlist.parse(simplePlist.stringify(value)), value);
  assert.deepEqual(simplePlist.parse(simplePlist.bplistCreator(value)), value);
});
