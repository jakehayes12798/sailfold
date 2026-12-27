import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, screen } from "./screen.mjs";

test("care activity marks the exact revision and links only to supported Lenses", async () => {
  const calls = [];
  const opened = [];
  const CareActivity = screen("CareActivity", {
    "./ActivityPreferences": { ActivityPreferences: "ActivityPreferences" },
    "./PushCard": { PushCard: "PushCard" },
  });
  const view = await mount(CareActivity, {
    gateway: {
      has: (name) => name === "mark_activity_event_read",
      call: async (name, args) => {
        calls.push([name, args]);
      },
    },
    open: (...args) => {
      opened.push(args);
    },
  });
  const revision = "2026-12-20T12:00:00.123456+00:00";
  const item = {
    id: "synthetic-id",
    type: "care-reminder",
    lens: "pets",
    title: "Synthetic reminder",
    updatedAt: revision,
    read: false,
  };
  const data = {
    schemaVersion: 1,
    events: [
      item,
      { ...item, id: "other", read: true },
      { ...item, lens: "untrusted target" },
    ],
  };
  try {
    const eventProps = () => view.find("Results")[0];
    const events = eventProps().project(data);
    assert.equal(events.length, 2);
    const baseline = eventProps().project({ schemaVersion: 1, events: [{ ...item, read: undefined }] });
    assert.equal(baseline[0].value, "Unread");
    const [open, mark] = events[0].action.props.children;
    open.props.onPress();
    await act(async () => mark.props.onPress());
    assert.deepEqual(opened, [["Lenses", "Pets"]]);
    assert.deepEqual(calls, [
      ["mark_activity_event_read", { eventId: "synthetic-id", revision }],
    ]);
    assert.equal(eventProps().refreshToken, 1);
    await view.press("Unread care activity only");
    assert.equal(eventProps().project(data).length, 1);
    assert.throws(
      () => eventProps().project({ schemaVersion: 0 }),
      /version is unsupported/,
    );
  } finally {
    await view.close();
  }
});

test("care activity snoozes a reminder for a day and can end the snooze", async () => {
  const calls = [];
  const CareActivity = screen("CareActivity", {
    "./ActivityPreferences": { ActivityPreferences: "ActivityPreferences" },
    "./PushCard": { PushCard: "PushCard" },
  });
  const view = await mount(CareActivity, {
    gateway: {
      has: (name) => name === "snooze_activity_event",
      call: async (name, args) => {
        calls.push([name, args]);
      },
    },
    open: () => {},
  });
  const item = {
    id: "synthetic-id",
    type: "care-reminder",
    lens: "health",
    title: "Synthetic alert",
    updatedAt: "2026-12-20T12:00:00+00:00",
    read: true,
  };
  try {
    const rows = view.find("Results")[0].project({
      schemaVersion: 1,
      events: [item, { ...item, snoozedUntil: "2030-01-01T12:00:00+00:00" }],
    });
    assert.match(rows[1].detail, /Snoozed until/);
    const buttons = rows.map((row) =>
      row.action.props.children.filter(Boolean).at(-1),
    );
    assert.equal(buttons[0].props.title, "Snooze 1 day");
    assert.equal(buttons[1].props.title, "End snooze");
    await act(async () => buttons[0].props.onPress());
    await act(async () => buttons[1].props.onPress());
    assert.deepEqual(calls, [
      ["snooze_activity_event", { eventId: "synthetic-id", hours: 24 }],
      ["snooze_activity_event", { eventId: "synthetic-id", hours: 0 }],
    ]);
  } finally {
    await view.close();
  }
});

test("notifications default off and save only complete quiet hours", async () => {
  const calls = [];
  const ActivityPreferences = screen("ActivityPreferences");
  const view = await mount(ActivityPreferences, {
    gateway: {
      has: () => true,
      call: async (name, args) => {
        calls.push([name, args]);
        return (
          args ?? {
            careReminders: false,
            quietStart: null,
            quietEnd: null,
            timeZone: "UTC",
          }
        );
      },
    },
  });
  try {
    await view.press("Notification preferences");
    const labels = () =>
      view
        .find("Label")
        .map(({ children }) => children)
        .join(" ");
    assert.equal(
      view
        .find("Action")
        .find(({ title }) => title === "Allow care reminder notifications")
        .selected,
      false,
    );
    await view.press("Allow care reminder notifications");
    await act(async () => view.find("Field")[0].onChangeText("22:00"));
    await view.press("Save notification preferences");
    assert.match(labels(), /two different times/);
    assert.equal(calls.length, 1);
    await act(async () => view.find("Field")[1].onChangeText("07:00"));
    await view.press("Save notification preferences");
    assert.equal(calls[1][0], "set_activity_notification_preferences");
    assert.deepEqual(
      { ...calls[1][1], timeZone: "UTC" },
      {
        careReminders: true,
        quietStart: 1320,
        quietEnd: 420,
        timeZone: "UTC",
        dailyLimit: 0,
      },
    );
    assert.match(labels(), /preferences saved/);

    await act(async () => view.find("Field")[0].onChangeText(""));
    await act(async () => view.find("Field")[1].onChangeText(""));
    await view.press("Save notification preferences");
    assert.equal(calls[2][0], "set_activity_notification_preferences");
    assert.ok(!Object.hasOwn(calls[2][1], "quietStart"));
    assert.ok(!Object.hasOwn(calls[2][1], "quietEnd"));
    assert.equal(view.find("Field")[0].value, "");
    assert.equal(view.find("Field")[1].value, "");
  } finally {
    await view.close();
  }
});
