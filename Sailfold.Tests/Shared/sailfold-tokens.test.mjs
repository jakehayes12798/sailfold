import { test } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dark, light } from "../../packages/shared/src/tokens.ts";
import { feature, featureLabel, urgentRow } from "../../packages/shared/src/attention.ts";

const themes = { light, dark };

test("the shared colors are the ones in the Sailfold tokens", () => {
  const tokens = JSON.parse(readFileSync(new URL("../../docs/brand/sailfold/tokens.json", import.meta.url), "utf8"));
  assert.deepEqual(themes, tokens);
});

// Contrast is checked in one place, SailfoldContrastTests, over tokens.json, which the test above holds the palette to.

const now = new Date(2026, 11, 23, 9);

test("the card is due, overdue or all clear, in the words of the guide", () => {
  const due = feature("Health", [{ item: "Example refill", dueOn: "2026-12-28", status: "upcoming" }], now);
  assert.equal(due.state, "due");
  assert.equal(featureLabel(due), "Needs you first");
  assert.equal(due.title, "Example refill is due Monday, December 28");

  const overdue = feature("Pets", [{ item: "Example vaccine", dueOn: "2026-12-20", pet: "Biscuit" }], now);
  assert.equal(overdue.state, "overdue");
  assert.equal(featureLabel(overdue), "Overdue by 3 days");
  assert.equal(overdue.title, "Example vaccine was due Sunday, December 20");
  assert.equal(overdue.detail, "Household pet care for Biscuit.");

  const finished = [{ item: "Done", dueOn: "2026-12-01", status: "completed" }];
  const clear = feature("Health", finished, now);
  assert.equal(clear.state, "clear");
  assert.equal(featureLabel(clear), "Nothing needs you today");
  assert.equal(urgentRow(finished), undefined);
});
