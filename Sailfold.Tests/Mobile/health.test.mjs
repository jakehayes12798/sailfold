import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";

const session = { useScreenSession: () => ({ ready: true, revision: 0 }) };
const people = [
  { id: "a", name: "Synthetic Self", relationship: "you" },
  { id: "b", name: "Synthetic Child", relationship: "child" },
];
const views = [
  { lens: "Health", title: "My reminders", tool: "get_health_reminders", args: { person: "me", days: 30 }, project: () => [] },
  { lens: "Health", title: "My recent records", tool: "search_health_records", args: { person: "me" }, project: () => [] },
];

async function health(answer) {
  const { useAnswer } = mobileModule("useAnswer.ts", { "./workspaceState": session });
  const Health = screen("Health", { "./useAnswer": { useAnswer }, "./gateway": gatewayModule });
  return mount(Health, { gateway: { has: () => true, call: answer }, views, decorate: (row) => row });
}

const asked = (view) => view.find("Results").map((list) => [list.title, list.args.person]);
const own = [["My reminders", "me"], ["My recent records", "me"]];
const overdue = [{ item: "Synthetic refill", dueOn: "2020-01-01", status: "overdue" }];

test("choosing a person asks about them and drops what was due for the one before", async () => {
  const view = await health(async () => ({ people }));
  try {
    assert.deepEqual(asked(view), own);
    const stale = view.find("Results")[0].onData;
    await act(async () => stale(overdue));
    assert.equal(view.find("Sail")[0].heading, "1 needs you");
    await view.press("Synthetic Child");
    assert.deepEqual(asked(view), [["Reminders", "Synthetic Child"], ["Recent records", "Synthetic Child"]]);
    assert.equal(view.find("Sail")[0].context, "Synthetic Child’s records");
    assert.equal(view.find("Sail")[0].heading, undefined);
    // An answer for the person left behind arrives late and changes nothing.
    await act(async () => stale(overdue));
    assert.equal(view.find("Sail")[0].heading, undefined);
  } finally {
    await view.close();
  }
});

test("while the people list loads, the member's own records are asked for with no switcher", async () => {
  const view = await health(() => new Promise(() => {}));
  try {
    assert.deepEqual(asked(view), own);
    assert.equal(view.find("Action").length, 0);
    assert.equal(view.find("Label").length, 0);
  } finally {
    await view.close();
  }
});

for (const [outcome, first, reason] of [
  ["refused", async () => { throw new gatewayModule.GatewayError("Synthetic refusal."); }, /Synthetic refusal\./],
  ["unreadable", async () => ({ people: [{ name: "Synthetic Nobody" }] }), /without an id/],
])
  test("a people list that is " + outcome + " is said, keeps the member's records and can be retried", async () => {
    let answer = first;
    const view = await health(() => answer());
    try {
      assert.deepEqual(asked(view), own);
      const alert = view.find("Label").find((label) => label.kind === "alert");
      assert.match([alert.children].flat().join(""), reason);
      answer = async () => ({ people });
      await view.press("Try loading people again");
      assert.equal(view.find("Label").length, 0);
      assert.deepEqual(view.find("Action").map((action) => action.title), ["Synthetic Self", "Synthetic Child"]);
    } finally {
      await view.close();
    }
  });
