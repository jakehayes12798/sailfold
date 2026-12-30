import { test } from "node:test";
import assert from "node:assert/strict";
import { appModule, act, mount, mobileModule, screen } from "./screen.mjs";
import { AccessError, GatewayError } from "../../mobile/src/gateway.ts";
import { chrome } from "../../mobile/src/chrome.ts";

const ui = {
  Card: "Card",
  DecisionModal: "DecisionModal",
  Waiting: "Waiting",
  Action: "Action",
  Field: "Field",
  Label: "Label",
  usePalette: () => chrome(false).palette,
};
const buttons = (view) => view.find("Action").map((action) => action.title);
const labels = (view) =>
  JSON.stringify(view.find("Label").map((label) => label.children));

function workspaceApp({ client, connectListener, network, platform, privacy = async () => "ready" }) {
  return appModule({
    client,
    platform,
    network,
    onAppState: connectListener,
    modules: {
      "./privacy": {
        enforcePrivacy: privacy,
        createCapturePreference: () => async (allowed) => ({ allowed, safe: true }),
      },
      "./preferences": {
        loadAppearance: async () => "dark",
        storeAppearance: async () => {},
      },
    },
  });
}
test("a browser login followed by a gateway failure retries the same account and preserves the mounted workspace on resume", async () => {
  const first = Promise.withResolvers();
  const resume = Promise.withResolvers();
  let listener;
  let logins = 0;
  let attempt = 0;
  let online = true;
  let disconnect;
  const gateway = {
    connect: () =>
      [first.promise, Promise.resolve(), resume.promise][attempt++] ??
      Promise.resolve(),
    close() {},
  };
  const App = workspaceApp({
    client: {
      login: async () => {
        logins++;
      },
      member: async () => "fixture-member",
      clear: async () => {},
      gateway: (expired) => {
        disconnect = expired;
        return gateway;
      },
    },
    connectListener: (listen) => {
      listener = listen;
    },
    network: () => ({ isConnected: online }),
  });
  const view = await mount(App, {});
  try {
    assert.deepEqual(buttons(view), ["Sign in"]);
    await act(async () => {
      void view.find("Action")[0].onPress();
      first.reject(new GatewayError("Synthetic gateway unavailable."));
    });
    assert.ok(buttons(view).includes("Try connecting again"));
    assert.ok(!buttons(view).includes("Sign in"));
    await view.press("Try connecting again");
    assert.equal(logins, 1);
    assert.equal(view.find("Workspace")[0].ready, true);
    assert.equal(view.find("Workspace")[0].settings.appearance, "dark");
    await act(async () => view.find("Workspace")[0].settings.chooseAppearance("light"));
    assert.equal(view.find("Workspace")[0].settings.appearance, "light");
    assert.equal(view.find("Workspace")[0].gateway, gateway);
    assert.equal(logins, 1);
    await act(async () => listener("background"));
    assert.equal(view.find("Workspace")[0].ready, false);
    await act(async () => listener("active"));
    assert.match(labels(view), /Reconnecting to your home server/);
    assert.equal(view.find("Workspace")[0].ready, false);
    await act(async () => resume.resolve());
    assert.equal(view.find("Workspace")[0].ready, true);
    assert.equal(view.find("Workspace")[0].gateway, gateway);
    assert.equal(view.find("Workspace")[0].revision, 1);

    online = false;
    await view.update({});
    assert.match(labels(view), /offline/);
    assert.equal(view.find("Workspace")[0].ready, false);
    assert.equal(attempt, 3);
    online = true;
    await view.update({});
    assert.equal(view.find("Workspace")[0].revision, 2);
    assert.equal(attempt, 4);
    assert.equal(logins, 1);

    await act(async () => disconnect("Synthetic session rejected."));
    assert.equal(view.find("Workspace").length, 0);
    assert.ok(buttons(view).includes("Sign in again"));
  } finally {
    await view.close();
  }
});

test("Android recreation resumes a validated member and their route after privacy and gateway checks", async () => {
  const privacy = Promise.withResolvers();
  const reconnect = Promise.withResolvers();
  const route = { tab: "Lenses", detail: { Lenses: "Pets" } };
  let logins = 0;
  const gateways = [];
  const App = workspaceApp({
    platform: "android",
    privacy: () =>
      gateways.length ? privacy.promise : Promise.resolve("ready"),
    client: {
      login: async () => {
        logins++;
      },
      member: async () => "synthetic-member",
      logout: async () => {},
      gateway: () => {
        const connect = gateways.length
          ? () => reconnect.promise
          : async () => {};
        const gateway = { connect, close() {} };
        gateways.push(gateway);
        return gateway;
      },
    },
  });

  const first = await mount(App, {});
  try {
    await first.press("Sign in");
    assert.equal(first.find("Workspace")[0].ready, true);
    // Record the actual route when the Workspace exposes its navigation changes.
    first.find("Workspace")[0].onNavigationChange?.(route);
  } finally {
    await first.close();
  }

  const replacement = await mount(App, {});
  try {
    assert.equal(gateways.length, 1);
    assert.equal(replacement.find("Workspace").length, 0);
    await act(async () => privacy.resolve("ready"));
    assert.equal(gateways.length, 2);
    assert.equal(replacement.find("Workspace").length, 0);
    await act(async () => reconnect.resolve());
    const restored = replacement.find("Workspace")[0];
    assert.equal(restored.ready, true);
    assert.equal(restored.gateway, gateways[1]);
    assert.deepEqual(restored.initialNavigation, route);
    assert.equal(logins, 1);

    await act(async () => restored.logout());
    assert.ok(buttons(replacement).includes("Sign in"));
  } finally {
    await replacement.close();
  }

  const signedOut = await mount(App, {});
  try {
    assert.equal(gateways.length, 2);
    assert.deepEqual(buttons(signedOut), ["Sign in"]);
    assert.equal(signedOut.find("Workspace").length, 0);
  } finally {
    await signedOut.close();
  }
});

test("a fresh Android JavaScript runtime does not resume a signed-in workspace", async () => {
  let logins = 0;
  let connects = 0;
  const configuration = {
    platform: "android",
    client: {
      login: async () => {
        logins++;
      },
      logout: async () => {},
      member: async () => "synthetic-member",
      gateway: () => {
        connects++;
        return { connect: async () => {}, close() {} };
      },
    },
  };
  const SignedInApp = workspaceApp(configuration);
  const signedIn = await mount(SignedInApp, {});
  try {
    await signedIn.press("Sign in");
    assert.equal(signedIn.find("Workspace")[0].ready, true);
    // A second module evaluation represents an independent, fresh runtime.
    const fresh = await mount(workspaceApp(configuration), {});
    try {
      assert.deepEqual(buttons(fresh), ["Sign in"]);
      assert.equal(fresh.find("Workspace").length, 0);
      assert.equal(logins, 1);
      assert.equal(connects, 1);
    } finally {
      await fresh.close();
    }
    await act(async () => signedIn.find("Workspace")[0].logout());
  } finally {
    await signedIn.close();
  }
});

test("Android recreation rejects a different member before displaying the saved route", async () => {
  let member = "synthetic-member-a";
  let gatewayCalls = 0;
  let clears = 0;
  const App = workspaceApp({
    platform: "android",
    client: {
      login: async () => {},
      member: async () => member,
      clear: async () => {
        clears++;
      },
      gateway: () => {
        gatewayCalls++;
        return { connect: async () => {}, close() {} };
      },
    },
  });

  const first = await mount(App, {});
  try {
    await first.press("Sign in");
    assert.equal(first.find("Workspace")[0].member, member);
  } finally {
    await first.close();
  }
  member = "synthetic-member-b";
  const replacement = await mount(App, {});
  try {
    assert.equal(replacement.find("Workspace").length, 0);
    assert.equal(gatewayCalls, 1);
    assert.equal(clears, 1);
    assert.ok(buttons(replacement).includes("Sign in again"));
  } finally {
    await replacement.close();
  }
});
test("refresh retains the card and filter until a denied read withdraws the records", async () => {
  const first = Promise.withResolvers();
  const denied = Promise.withResolvers();
  const third = Promise.withResolvers();
  let attempts = 0;
  const Results = screen("Results", {
    "react-native": { View: "View" },
    "./ui": ui,
  });
  const view = await mount(Results, {
    gateway: {
      has: () => true,
      call: () => [first.promise, denied.promise, third.promise][attempts++],
    },
    tool: "list_example",
    title: "Example balances",
    filterable: true,
    project: (data) => data,
  });
  try {
    assert.match(labels(view), /Loading/);
    await act(async () =>
      first.resolve([
        { title: "Fixture balance", value: "42 USD", detail: "" },
      ]),
    );
    await act(async () => view.find("Field")[0].onChangeText("42 usd"));
    assert.match(labels(view), /Fixture balance/);
    await view.press("Refresh");
    assert.match(labels(view), /Refreshing/);
    assert.match(labels(view), /Fixture balance/);
    await act(async () =>
      denied.reject(
        new AccessError("Access denied. Check with your operator."),
      ),
    );
    assert.doesNotMatch(labels(view), /Fixture balance/);
    assert.equal(view.find("Field")[0].value, "42 usd");
    await view.press("Clear filter");
    await view.press("Try again");
    await act(async () => third.resolve([]));
    assert.match(labels(view), /No records are available/);
  } finally {
    await view.close();
  }
});

test("Refresh shows that it is working only for a load the member asked for", async () => {
  const replies = [];
  const Results = screen("Results", { "react-native": { View: "View" }, "./ui": ui });
  const props = {
    gateway: {
      has: () => true,
      call: () => {
        const reply = Promise.withResolvers();
        replies.push(reply);
        return reply.promise;
      },
    },
    tool: "list_example",
    title: "Example balances",
    project: (data) => data,
    refreshToken: 0,
  };
  const view = await mount(Results, props);
  const button = () => view.find("Action").find((action) => action.title === "Refresh");
  const answer = () => act(async () => replies.at(-1).resolve([]));
  try {
    assert.equal(button().disabled, true);
    assert.equal(button().busy, false);
    await answer();
    await view.press("Refresh");
    assert.equal(button().busy, "Refreshing…");
    await answer();
    assert.equal(button().busy, false);
    await view.update({ ...props, refreshToken: 1 });
    assert.equal(button().disabled, true);
    assert.equal(button().busy, false);
  } finally {
    await view.close();
  }
});

test("Activity denial toggle changes a loaded view without refreshing the query", async () => {
  const Activity = screen("Activity", {
    "react-native": { View: "View" },
    "./CareActivity": { CareActivity: "CareActivity" },
  });
  const view = await mount(Activity, {
    gateway: { has: () => true, call: async () => ({ firstName: null }) },
    open() {},
  });
  try {
    const synthetic = [
      { records: "Fixture", outcome: "allowed" },
      { records: "Fixture", outcome: "denied" },
    ];
    const before = view.find("Results")[0];
    assert.equal(before.project(synthetic).length, 2);
    await view.press("Denied attempts");
    const after = view.find("Results")[0];
    assert.deepEqual(after.args, before.args);
    assert.equal(after.refreshToken, before.refreshToken);
    assert.equal(after.project(synthetic).length, 1);
    assert.match(after.emptyMessage, /latest 50/);
  } finally {
    await view.close();
  }
});

test("guided Ask acknowledges the chosen answer and suppresses repeated requests until it settles", async () => {
  const changes = [];
  const Ask = screen("Ask", {
    "./HostedPetAsk": { HostedPetAsk: "HostedPetAsk" },
    "./ui": ui,
    "react-native": {
      Keyboard: { dismiss: () => changes.push("dismiss") },
      AccessibilityInfo: {
        announceForAccessibility: (notice) => changes.push(notice),
      },
    },
  });
  const view = await mount(Ask, {
    gateway: {
      has: (tool) => ["get_upcoming_due", "list_pets"].includes(tool),
    },
    detail: "Pets",
    scrollToTop: () => changes.push("top"),
  });
  try {
    const first = view.find("Action").at(-1).onPress;
    await act(async () => {
      first();
      first();
    });
    assert.equal(view.find("Results").length, 1);
    assert.deepEqual(changes.slice(0, 2), ["dismiss", "top"]);
    assert.match(changes[2], /Loading answer at the top/);
    await act(async () => view.find("Results")[0].onSettled());
    assert.equal(view.find("Results")[0].visible, true);
    assert.ok(
      view
        .find("Action")
        .some((action) =>
          action.accessibilityLabel?.startsWith("Read answer: "),
        ),
    );
    await act(async () => view.find("Field")[0].onChangeText("balances"));
    assert.match(labels(view), /No questions match/);
    await view.press("Clear search");
    assert.equal(view.find("Field")[0].value, "");
  } finally {
    await view.close();
  }
});

test("Home reads and saves pins in the correct member and perspective", async () => {
  const stores = [];
  const saved = { personal: "list_finance_accounts", household: "list_pets" };
  const Home = screen("Home", {
    "./Authority": { MonitorSignal: "MonitorSignal" },
    "./preferences": {
      loadPin: async (member, household) => {
        assert.equal(member, "fixture-member");
        return saved[household ? "household" : "personal"];
      },
      storePin: async (...args) => stores.push(args),
    },
    "react-native": { View: "View" },
  });
  const view = await mount(Home, {
    gateway: { has: () => true, call: async () => ({ firstName: null }) },
    member: "fixture-member",
    open() {},
  });
  try {
    assert.equal(view.find("Results")[0].tool, saved.personal);
    await view.press("Household overview");
    assert.equal(view.find("Results")[0].tool, saved.household);
    await view.press("Unpin this card");
    assert.deepEqual(stores, [["fixture-member", true, ""]]);
    await view.press("Personal");
    assert.equal(view.find("Results")[0].tool, saved.personal);
  } finally {
    await view.close();
  }
});

function homeWithPinStorage(native) {
  const preferences = mobileModule("preferences.ts", {
    expo: { requireOptionalNativeModule: () => native },
  });
  const Home = screen("Home", {
    "./Authority": { MonitorSignal: "MonitorSignal" },
    "./preferences": preferences,
    "react-native": { View: "View" },
  });
  return mount(Home, {
    gateway: { has: () => true, call: async () => ({ firstName: null }) },
    member: "fixture-member",
    open() {},
  });
}

test("Home gives install guidance when the pin preferences bridge is unavailable", async () => {
  const view = await homeWithPinStorage(null);
  try {
    await act(() =>
      view
        .find("Action")
        .find((action) => action.title === "Pin to top")
        .onPress(),
    );
    assert.match(
      labels(view),
      /Install the current Sailfold app to save pins/,
    );
  } finally {
    await view.close();
  }
});

test("Home preserves the existing pin and reports a safe diagnostic when device storage rejects a write", async (t) => {
  const diagnostic = t.mock.method(console, "warn", () => {});
  const view = await homeWithPinStorage({
    getHomePin: async () => "list_finance_accounts",
    setHomePin: async () => {
      throw Object.assign(new Error("synthetic private storage detail"), {
        code: "ERR_STORAGE_FULL",
      });
    },
  });
  try {
    await view.press("Unpin this card");
    assert.match(labels(view), /Check device storage and try again/);
    assert.match(labels(view), /device log for the Home preference diagnostic/);
    assert.equal(view.find("Results")[0].tool, "list_finance_accounts");
    assert.ok(buttons(view).includes("Unpin this card"));
    assert.deepEqual(
      diagnostic.mock.calls.map((call) => call.arguments),
      [
        [
          "Sailfold Home preference diagnostic",
          { operation: "save", code: "ERR_STORAGE_FULL" },
        ],
      ],
    );
    assert.doesNotMatch(labels(view), /synthetic private/);
  } finally {
    await view.close();
  }
});

test("Home reports a read diagnostic and still lets a member choose a new pin", async (t) => {
  const diagnostic = t.mock.method(console, "warn", () => {});
  const view = await homeWithPinStorage({
    getHomePin: async () => {
      throw new Error("synthetic private storage detail");
    },
    setHomePin: async () => {},
  });
  try {
    assert.match(labels(view), /couldn.t read.*Restart Sailfold/);
    assert.ok(buttons(view).includes("Pin to top"));
    assert.deepEqual(
      diagnostic.mock.calls.map((call) => call.arguments),
      [
        [
          "Sailfold Home preference diagnostic",
          { operation: "load", code: "unclassified" },
        ],
      ],
    );
    assert.doesNotMatch(labels(view), /synthetic private/);
  } finally {
    await view.close();
  }
});

test("saving a pin shows only the pressed card's button as working", async () => {
  let finish;
  const Home = screen("Home", {
    "./Authority": { MonitorSignal: "MonitorSignal" },
    "./preferences": {
      loadPin: async () => "",
      storePin: () => new Promise((resolve) => (finish = resolve)),
      pinFailure: () => "",
    },
    "react-native": { View: "View" },
  });
  const view = await mount(Home, {
    gateway: { has: () => true, call: async () => ({ firstName: null }) },
    member: "fixture-member",
    open() {},
  });
  const pins = () => view.find("Action").filter((action) => /^(Pin to top|Unpin this card)$/.test(action.title));
  try {
    assert.ok(pins().length > 1, "the fixture needs more than one card");
    await act(async () => void pins()[1].onPress());
    assert.deepEqual(pins().map((action) => !!action.busy), pins().map((_, index) => index === 1));
    assert.ok(pins().every((action) => action.disabled), "no second pin can start while one is saving");
    await act(async () => finish());
    assert.ok(pins().every((action) => !action.busy && !action.disabled));
  } finally {
    await view.close();
  }
});
