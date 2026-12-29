import { test } from "node:test";
import assert from "node:assert/strict";
import { comingUp, needsYou } from "../../packages/shared/src/attention.ts";

const now = new Date(2026, 11, 23, 9);
const view = { tool: "get_health_reminders", emptyMessage: "", project: () => [] };
const data = [
  { item: "Ahead later", dueOn: "2026-12-30" },
  { item: "Ahead", dueOn: "2026-12-24", pet: "Biscuit" },
  { item: "Today", dueOn: "2026-12-23" },
  { item: "Late b", dueOn: "2026-12-01" },
  { item: "Late a", dueOn: "2026-12-01" },
  { item: "Done", dueOn: "2026-12-01", status: "completed" },
  { item: "Dismissed", dueOn: "2026-12-24", status: "Dismissed" },
  { item: "No date" },
];

test("what needs you is due or overdue, most overdue first and then by name", () => {
  assert.deepEqual(
    needsYou(data, now).map((row) => [row.item, row.daysOverdue]),
    [["Late a", 22], ["Late b", 22], ["Today", 0]],
  );
});

test("what is coming up is only what is still ahead, earliest first, with dates in words", () => {
  assert.deepEqual(comingUp(view, now).project(data), [
    { title: "Ahead", value: "Due Thursday, December 24", detail: "Biscuit" },
    { title: "Ahead later", value: "Due Wednesday, December 30", detail: "" },
  ]);
});
