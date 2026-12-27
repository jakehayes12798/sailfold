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

function luminance(hex) {
  const [r, g, b] = [1, 3, 5].map((start) => {
    const channel = parseInt(hex.slice(start, start + 2), 16) / 255;
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}
function contrast(first, second) {
  const [high, low] = [luminance(first), luminance(second)].sort((a, b) => b - a);
  return (high + 0.05) / (low + 0.05);
}

// Every text color on every background the mobile app puts it on.
const text = {
  ink: ["canvas", "surface", "sunk"],
  muted: ["canvas", "surface", "sunk"],
  accent: ["canvas", "surface", "sunk", "accentSoft"],
  onAccent: ["accent"],
  attention: ["canvas", "attentionSoft"],
  success: ["successSoft"],
  danger: ["canvas", "surface", "dangerSoft"],
  info: ["infoSoft"],
  onFeature: ["feature"],
  onFeatureMuted: ["feature"],
};

test("text meets WCAG AA in light and dark, and control, focus and error outlines meet 3 to 1", () => {
  for (const [name, palette] of Object.entries(themes)) {
    for (const [color, backgrounds] of Object.entries(text))
      for (const background of backgrounds)
        assert.ok(
          contrast(palette[color], palette[background]) >= 4.5,
          `${name} ${color} on ${background} is ${contrast(palette[color], palette[background]).toFixed(2)}:1`,
        );
    for (const background of ["canvas", "surface"])
      for (const color of ["control", "accent", "danger"])
        assert.ok(contrast(palette[color], palette[background]) >= 3, `${name} ${color} border on ${background}`);
  }
});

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
