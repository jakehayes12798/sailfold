import test from "node:test";
import assert from "node:assert/strict";
import {
  approvals,
  approvalStatus,
  careEvents,
  preferenceArguments,
  readPreferences,
} from "../../packages/shared/src/activity.ts";

const event = {
  id: "00000000-0000-4000-8000-000000000001",
  updatedAt: "2026-12-01T10:00:00+00:00",
  type: "care-reminder",
  lens: "pets",
  title: "Synthetic vaccine",
  read: false,
};

test("care events keep only rows the apps can act on safely", () => {
  const kept = careEvents({
    schemaVersion: 1,
    events: [event, { ...event, lens: "finance" }, { ...event, updatedAt: "" }, { ...event, read: "no" }],
  });
  assert.equal(kept.length, 1);
  assert.deepEqual([kept[0].lens, kept[0].revision, kept[0].read], ["Pets", event.updatedAt, false]);
  assert.throws(() => careEvents({ schemaVersion: 2, events: [] }), /version is unsupported/);
});

test("notification choices are checked before they are sent, with the fix named", () => {
  const form = readPreferences({ careReminders: true, quietStart: 1320, quietEnd: 420, timeZone: "UTC", dailyLimit: null });
  assert.deepEqual([form.quietStart, form.quietEnd, form.dailyLimit], ["22:00", "07:00", ""]);
  assert.deepEqual(preferenceArguments(form, "UTC"), {
    careReminders: true,
    quietStart: 1320,
    quietEnd: 420,
    timeZone: "UTC",
    dailyLimit: 0,
  });
  assert.throws(() => preferenceArguments({ ...form, quietEnd: "" }, "UTC"), /both a start and an end/);
  assert.throws(() => preferenceArguments({ ...form, quietStart: "25:00" }, "UTC"), /HH:MM/);
  assert.throws(() => preferenceArguments({ ...form, dailyLimit: "101" }, "UTC"), /from 1 to 100/);
});

test("approval history tells proposed, pending, completed, failed and denied apart", () => {
  const states = ["pending", "disconnect-pending", "applied", "resource-changed", "denied", "something-new"];
  assert.deepEqual(
    states.map((status) => approvalStatus(status)[0]),
    ["proposed", "pending", "completed", "failed", "denied", "failed"],
  );
  const [row] = approvals([{ proposalId: "p", action: "revoke_health_share", status: "applied", preparedAt: "a", completedAt: "b" }]);
  assert.deepEqual([row.title, row.at, row.label], ["Stop a Health share", "b", "Completed"]);
});
