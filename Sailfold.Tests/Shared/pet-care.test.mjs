import { test } from "node:test";
import assert from "node:assert/strict";
import { byUrgency, care, careWords, levelOf, switcherSplit } from "../../packages/shared/src/petCare.ts";
import { accountsSummary, aboutPerson, dated } from "../../packages/shared/src/memberViews.ts";

const now = new Date("2026-12-29T12:00:00");
const pet = (id, name = id) => ({ id, name, detail: "" });

test("pets are ordered overdue, today, within 30 days, then by name, and each level has its words", () => {
  const reminders = care(
    [
      { petId: "soon", item: "a", dueOn: "2027-01-10" },
      { petId: "late", item: "b", dueOn: "2026-12-20" },
      { petId: "today", item: "c", dueOn: "2026-12-29" },
      { petId: "far", item: "d", dueOn: "2027-06-01" },
      { petId: "done", item: "e", dueOn: "2026-12-01", status: "completed" },
    ],
    now,
  );
  const order = byUrgency(["far", "done", "soon", "today", "late"].map((id) => pet(id)), reminders);
  assert.deepEqual(order.map((one) => one.id), ["late", "today", "soon", "done", "far"]);
  assert.deepEqual(order.map((one) => levelOf(reminders.find((item) => item.petId === one.id))), ["overdue", "today", "soon", "none", "none"]);
  assert.deepEqual([careWords(-1, "x"), careWords(0, "x"), careWords(3, "Monday")], ["Overdue by 1 day", "Due today", "Due Monday"]);
});

test("the switcher shows seven, and past that six with the current one always among them", () => {
  const list = Array.from({ length: 9 }, (_, n) => pet(String(n)));
  assert.equal(switcherSplit(list.slice(0, 7), "0").hidden.length, 0);
  const { shown, hidden } = switcherSplit(list, "8");
  assert.deepEqual(shown.map((one) => one.id), ["0", "1", "2", "3", "4", "8"]);
  assert.equal(hidden.length, 3);
});

test("records are asked about the chosen person, dates read as words and Finance gives no total", () => {
  const view = { lens: "Health", title: "My records", tool: "t", args: { limit: 5 }, project: () => [] };
  assert.equal(aboutPerson(view, { id: "a", name: "Synthetic Self", relationship: "you" }), view);
  const other = aboutPerson(view, { id: "b", name: "Synthetic Child", relationship: "child" });
  assert.deepEqual([other.title, other.args], ["Records", { limit: 5, person: "Synthetic Child" }]);
  assert.equal(dated("Next due 2027-01-05"), "Next due January 5, 2027");
  const summary = accountsSummary({ accounts: [{ currentBalance: 10, retrievedAt: "2026-12-05T12:00:00Z" }, { currentBalance: 20, retrievedAt: "2026-12-01T12:00:00Z" }] });
  assert.equal(summary, "2 accounts. Balances are not live; the oldest was retrieved December 1, 2026.");
});
