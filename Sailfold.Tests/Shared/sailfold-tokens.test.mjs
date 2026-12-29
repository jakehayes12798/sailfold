import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dark, light } from "../../packages/shared/src/tokens.ts";

const themes = { light, dark };

test("the shared colors are the ones in the Sailfold tokens", () => {
  const tokens = JSON.parse(readFileSync(new URL("../../docs/brand/sailfold/tokens.json", import.meta.url), "utf8"));
  assert.deepEqual(themes, tokens);
});

// Contrast is checked in one place, SailfoldContrastTests, over tokens.json, which the test above holds the palette to.

const now = new Date(2026, 11, 23, 9);
