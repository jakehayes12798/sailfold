import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import { disablePush, followToken, retryWithdrawal, syncPush } from "../../mobile/src/pushState.ts";
import { eventFromRoute, notificationRoute } from "../../mobile/src/notificationRoute.ts";
import { destination, follow, initial } from "../../mobile/src/navigation.ts";
import { act, mobileModule, mount, screen } from "./screen.mjs";

const id = "0f8fad5b-d9cb-469f-a165-70867728950e";

function gateway(tools = ["register_push_device"]) {
  const calls = [];
  return {
    calls,
    has: (name) => tools.includes(name),
    call: async (name, args) => {
      calls.push([name, args]);
    },
  };
}
function device(granted, canAskAgain = true) {
  const events = [];
  let pending = false;
  return {
    events,
    withdrawal: {
      pending: () => pending,
      mark: (next) => {
        pending = next;
      },
    },
    permission: async () => ({ granted, canAskAgain }),
    request: async () => {
      events.push("prompt");
      return { granted, canAskAgain };
    },
    token: async () => "synthetic-token",
    onToken: (listener) => {
      events.push(["listen", listener]);
      return () => {};
    },
    unregister: async () => {
      events.push("unregister");
    },
    openSettings: async () => {
      events.push("settings");
    },
  };
}
const on = [
  "register_push_device",
  { provider: "fcm", permissionGranted: true, token: "synthetic-token" },
];
const off = ["register_push_device", { provider: "fcm", permissionGranted: false }];

test("enrollment reports the permission state and prompts only when asked", async () => {
  for (const [granted, canAskAgain, state, call] of [
    [true, true, "on", on],
    [false, true, "ask", off],
    [false, false, "blocked", off],
  ]) {
    const server = gateway();
    const phone = device(granted, canAskAgain);
    assert.equal(await syncPush(server, phone), state);
    assert.deepEqual(server.calls, [call]);
    assert.deepEqual(phone.events, []);
    await syncPush(server, phone, true);
    assert.deepEqual(phone.events, ["prompt"]);
  }
});

test("enrollment does nothing without a device or the Gateway tool", async () => {
  const server = gateway([]);
  assert.equal(await syncPush(server, device(true), true), "unsupported");
  assert.equal(await syncPush(gateway(), null), "unsupported");
  assert.deepEqual(server.calls, []);
});

test("a replacement token is registered as given", async () => {
  const server = gateway();
  const phone = device(true);
  followToken(server, phone, assert.fail);
  phone.events[0][1]("rotated-token");
  assert.deepEqual(server.calls, [
    ["register_push_device", { provider: "fcm", permissionGranted: true, token: "rotated-token" }],
  ]);
});

test("sign-out turns delivery off and still drops the token when the Gateway fails", async () => {
  const server = gateway();
  const phone = device(true);
  await disablePush(server, phone, assert.fail);
  assert.deepEqual(server.calls, [off]);
  assert.deepEqual(phone.events, ["unregister"]);

  const failures = [];
  const offline = device(true);
  await disablePush(
    { has: () => true, call: async () => { throw new Error("synthetic offline"); } },
    offline,
    (error) => failures.push(error.message),
  );
  assert.deepEqual(failures, ["synthetic offline"]);
  assert.deepEqual(offline.events, ["unregister"]);
});

test("a failed token withdrawal is kept and retried until it works", async () => {
  const phone = device(true);
  const working = phone.unregister;
  const failures = [];
  const failed = (error) => failures.push(error.message);
  phone.unregister = async () => {
    throw new Error("synthetic offline");
  };
  await disablePush(undefined, phone, failed);
  assert.equal(phone.withdrawal.pending(), true);
  await retryWithdrawal(phone, failed);
  assert.equal(phone.withdrawal.pending(), true);
  phone.unregister = working;
  await retryWithdrawal(phone, failed);
  await retryWithdrawal(phone, failed);
  assert.equal(phone.withdrawal.pending(), false);
  assert.deepEqual(phone.events, ["unregister"]);
  assert.equal(failures.length, 2);
});

test("enrollment waits until the in-flight withdrawal finishes", async () => {
  const server = gateway();
  const phone = device(true);
  const started = Promise.withResolvers();
  const finished = Promise.withResolvers();
  phone.withdrawal.mark(true);
  phone.unregister = async () => {
    started.resolve();
    await finished.promise;
  };
  const withdrawal = retryWithdrawal(phone, assert.fail);
  await started.promise;
  followToken(server, phone, assert.fail);
  phone.events[0][1]("synthetic-withdrawing-token");
  const enrollment = syncPush(server, phone);
  await new Promise((resolve) => setImmediate(resolve));
  try {
    assert.deepEqual(server.calls, []);
  } finally {
    finished.resolve();
  }
  await withdrawal;
  assert.equal(await enrollment, "on");
  assert.deepEqual(server.calls, [on]);
  assert.equal(phone.withdrawal.pending(), false);
});

test("registering a token again cancels an older withdrawal", async () => {
  const phone = device(true);
  phone.withdrawal.mark(true);
  await syncPush(gateway(), phone);
  await retryWithdrawal(phone, assert.fail);
  assert.deepEqual(phone.events, []);
});

test("only the Gateway's Activity links open a reminder", () => {
  const route = notificationRoute("/activity/health/" + id.toUpperCase());
  assert.equal(route, "event/health/" + id);
  assert.deepEqual(eventFromRoute(route), { lens: "health", id });
  for (const path of [
    undefined,
    42,
    "/activity/finance/" + id,
    "/activity/health/not-an-id",
    "/activity/health/" + id + "/extra",
    "https://example.test/activity/health/" + id,
    "/household/" + id,
  ])
    assert.equal(notificationRoute(path), undefined);
  assert.equal(eventFromRoute("event/health/.."), undefined);
  assert.equal(eventFromRoute("Sharing"), undefined);
  assert.equal(destination(follow(initial, "Activity", route)), "Care reminder");
});

test("the Activity screen opens the tapped reminder only if the Gateway lists it", async () => {
  const CareActivity = screen("CareActivity", {
    "./ActivityPreferences": { ActivityPreferences: "ActivityPreferences" },
    "./PushCard": { PushCard: "PushCard" },
  });
  const opened = [];
  const view = await mount(CareActivity, {
    gateway: gateway(["register_push_device", "get_activity_notification_preferences"]),
    open: (...args) => opened.push(args),
    event: { lens: "pets", id },
  });
  try {
    const results = view.find("Results")[0];
    const item = {
      id,
      type: "care-reminder",
      lens: "pets",
      title: "Synthetic reminder",
      updatedAt: "2026-12-20T12:00:00+00:00",
      read: true,
    };
    const project = (events) => results.project({ schemaVersion: 1, events });
    assert.equal(project([item, { ...item, id: "1".repeat(8) }]).length, 1);
    assert.equal(project([{ ...item, lens: "health" }]).length, 0);
    assert.match(results.emptyMessage, /isn’t available to your account/);
    assert.deepEqual(results.args, { limit: 100 });
    assert.equal(view.find("PushCard").length, 0);
    await view.press("Show all activity");
    assert.deepEqual(opened, [["Activity"]]);
  } finally {
    await view.close();
  }
});

test("the card asks for permission on request and recovers a blocked phone", async () => {
  for (const [canAskAgain, button, effect] of [
    [true, "Turn on notifications", "prompt"],
    [false, "Open Android settings", "settings"],
  ]) {
    const phone = device(false, canAskAgain);
    const PushCard = screen("PushCard", {
      "./push": { pushDevice: phone },
      "./pushState": { syncPush },
      "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
    });
    const view = await mount(PushCard, { gateway: gateway() });
    try {
      await view.press(button);
      assert.deepEqual(phone.events, [effect]);
    } finally {
      await view.close();
    }
  }
});

test("a tap that launched the app is delivered once", () => {
  const cleared = [];
  const launched = {
    notification: { request: { content: { data: { path: "/activity/health/" + id } } } },
  };
  const Notifications = {
    setNotificationHandler: () => {},
    addNotificationResponseReceivedListener: () => ({ remove: () => {} }),
    getLastNotificationResponse: () => (cleared.length ? null : launched),
    clearLastNotificationResponse: () => cleared.push(true),
  };
  const load = (push) =>
    mobileModule("push.android.ts", {
      "react-native": { Linking: {} },
      "expo-constants": { expoConfig: { extra: { push } } },
      "expo-notifications": Notifications,
    }).pushDevice;
  assert.equal(load(false), null);
  const phone = load(true);
  const paths = [];
  phone.onTap((path) => paths.push(path));
  phone.onTap((path) => paths.push(path));
  assert.deepEqual(paths, ["/activity/health/" + id]);
});

test("Firebase configuration is optional and a wrong path names the fix", () => {
  const require = createRequire(import.meta.url);
  const file = require.resolve("../../mobile/app.config.js");
  const read = (env) => {
    const previous = process.env;
    try {
      process.env = env;
      delete require.cache[file];
      return require(file);
    } finally {
      process.env = previous;
    }
  };
  assert.equal(read({}).extra.push, false);
  assert.equal(read({}).android.googleServicesFile, undefined);
  const configured = read({ GOOGLE_SERVICES_JSON: file });
  assert.equal(configured.extra.push, true);
  assert.equal(configured.android.googleServicesFile, file);
  assert.throws(
    () => read({ GOOGLE_SERVICES_JSON: "missing-synthetic.json" }),
    /GOOGLE_SERVICES_JSON.*google-services\.json/,
  );
});

test("the card says it is turning on only after a press, not while it checks on its own", async () => {
  let finish;
  const PushCard = screen("PushCard", {
    "./push": { pushDevice: null },
    "./pushState": {
      syncPush: (_gateway, _device, ask) => (ask ? new Promise(() => {}) : new Promise((resolve) => (finish = resolve))),
    },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: finish ? 1 : 0 }) },
  });
  const props = { gateway: gateway() };
  const view = await mount(PushCard, props);
  try {
    await act(async () => finish("ask"));
    const turnOn = () => view.find("Action").find((action) => action.title === "Turn on notifications");
    // A new session makes the card check again while the button is showing.
    await view.update({ gateway: gateway() });
    assert.equal(turnOn().disabled, true);
    assert.equal(turnOn().busy, false);
    await act(async () => finish("ask"));
    await act(async () => void turnOn().onPress());
    assert.equal(turnOn().busy, "Turning on…");
  } finally {
    await view.close();
  }
});

test("the retry button stays and says it is retrying until the new attempt finishes", async () => {
  let attempt;
  const PushCard = screen("PushCard", {
    "./push": { pushDevice: null },
    "./pushState": { syncPush: () => (attempt = Promise.withResolvers()).promise },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(PushCard, { gateway: gateway() });
  const retry = () => view.find("Action").find((action) => action.title === "Retry notification setup");
  try {
    await act(async () => attempt.reject(new Error("synthetic offline")));
    assert.equal(retry().busy, false);
    await act(async () => void retry().onPress());
    assert.equal(retry()?.busy, "Retrying…");
    await act(async () => attempt.resolve("ask"));
    assert.equal(retry(), undefined);
  } finally {
    await view.close();
  }
});