import { test } from "node:test";
import assert from "node:assert/strict";
import { dashboard } from "../../packages/shared/src/dashboard.ts";
test("personal home never requests household information", () => {
  const personal = dashboard({ has: () => true });
  assert.deepEqual(
    personal.map((view) => view.tool),
    ["get_health_reminders", "list_finance_accounts"],
  );
  assert.ok(personal.every((view) => view.args.person === "me"));
});
test("a pinned card moves to the top and the rest keep their order", async () => {
  const { pinnedFirst } = await import("../../packages/shared/src/dashboard.ts");
  const cards = [{ tool: "a" }, { tool: "b" }, { tool: "c" }];
  const order = (pin) => pinnedFirst(cards, pin).map((card) => card.tool);
  assert.deepEqual(order("c"), ["c", "a", "b"]);
  assert.deepEqual(order(""), ["a", "b", "c"]);
  assert.deepEqual(order("gone"), ["a", "b", "c"]);
  assert.deepEqual(cards.map((card) => card.tool), ["a", "b", "c"]);
});

test("separate members receive only the household subjects returned by their gateway", () => {
  const [card] = dashboard(
    { has: (tool) => tool === "list_health_people" },
    true,
  );
  assert.deepEqual(card.project({ people: [] }), []);
  const [shared] = card.project({
    people: [
      {
        name: "Example",
        relationship: "shared with you",
        includesSensitive: false,
      },
    ],
  });
  assert.match(shared.detail, /shared with you.*Standard/);
  assert.deepEqual(dashboard({ has: () => false }, true), []);
});

test("sharing overview follows the same discovered access tools as the Home links", async () => {
  const { sharingViews } = await import("../../packages/shared/src/dashboard.ts");
  const gateway = { has: (name) => name === "list_finance_shares" };
  assert.deepEqual(sharingViews(gateway), dashboard(gateway, true));
  assert.deepEqual(sharingViews({ has: () => false }), []);
});
