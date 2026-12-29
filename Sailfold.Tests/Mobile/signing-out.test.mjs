import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, mobileModule, screen } from "./screen.mjs";
import { GatewayError, UnlockError } from "../../mobile/src/gateway.ts";

function app(events) {
  return mobileModule("App.tsx", {
    "react-native": {
      Platform: { OS: "ios" },
      AppState: {
        currentState: "active",
        addEventListener: (_, listen) => {
          events.appState = listen;
          return { remove() {} };
        },
      },
      useColorScheme: () => "light",
      ActivityIndicator: "ActivityIndicator",
      Image: "Image",
      ScrollView: "ScrollView",
      StatusBar: "StatusBar",
      View: "View",
      Text: "Text",
    },
    "expo-network": { useNetworkState: () => ({ isConnected: true }) },
    "react-native-safe-area-context": { SafeAreaProvider: "Provider", SafeAreaView: "SafeAreaView" },
    "./protection": { protect() {} },
    "./privacy": {
      enforcePrivacy: async () => "ready",
      createCapturePreference: () => async (allowed) => ({ allowed, safe: true }),
    },
    "./native": {
      client: {
        login: async () => {},
        member: async () => "synthetic-member",
        logout: async () => {
          events.log.push("logout");
          await events.logout?.();
        },
        clear: async () => {},
        restore: async () => {},
        gateway: (_expired, _member, lock) => {
          events.lock = lock;
          return {
            connect: async () => events.log.push("connect"),
            close: () => events.log.push("close"),
          };
        },
      },
    },
    "./pushState": {
      disablePush: async (gateway) => events.log.push(gateway ? "push-server" : "push-local"),
      retryWithdrawal: async () => {},
    },
    "./Workspace": { Workspace: "Workspace" },
    "./SigningOut": { SigningOut: "SigningOut" },
    "./RecordingInbox": { RecordingInbox: () => null },
    "./captureSettings": {
      useCaptureSettings: () => ({ allowed: false, remembered: false, busy: false, error: "", change: async () => {} }),
    },
    "./preferences": { loadAppearance: async () => "system", storeAppearance: async () => {} },
    "../assets/icon.png": "icon",
    "./ui": { Action: "Action", Label: "Label", Card: "Card", Field: "Field" },
  }).default;
}

async function signedIn() {
  const events = { log: [] };
  const view = await mount(app(events), {});
  await view.press("Sign in");
  events.log.length = 0;
  return { events, view };
}
const spinner = (view) => view.find("SigningOut")[0];

test("the sign-out screen stays from confirmation until the sign-in screen", async () => {
  const { events, view } = await signedIn();
  const revoke = Promise.withResolvers();
  let attempts = 0;
  try {
    await act(async () => {
      view.find("Workspace")[0].signOutDevice(() => {
        attempts++;
        return revoke.promise;
      });
    });
    assert.equal(spinner(view).error, undefined);
    assert.equal(view.find("Workspace")[0].ready, false);
    assert.equal(view.find("Action").length, 0, "no other action is offered");
    await act(async () => spinner(view).retry());
    await act(async () => events.appState("background"));
    await act(async () => events.appState("active"));
    assert.equal(attempts, 1, "a repeat tap or a resume starts nothing");
    assert.deepEqual(events.log, []);
    assert.ok(spinner(view));
    await act(async () => revoke.resolve());
    assert.deepEqual(events.log, ["push-local", "close", "logout"]);
    assert.equal(view.find("SigningOut").length, 0);
    assert.equal(view.find("Workspace").length, 0);
    assert.equal(view.find("Action")[0].title, "Sign in");
  } finally {
    await view.close();
  }
});

test("an unconfirmed sign-out keeps the session and can be retried", async () => {
  const { events, view } = await signedIn();
  let attempts = 0;
  try {
    await act(async () => {
      view.find("Workspace")[0].signOutDevice(async () => {
        if (!attempts++) throw new GatewayError("Synthetic timeout.");
      });
    });
    assert.equal(spinner(view).error, "Synthetic timeout.");
    assert.deepEqual(events.log, []);
    await act(async () => events.appState("background"));
    await act(async () => events.appState("active"));
    assert.equal(spinner(view).error, "Synthetic timeout.", "a resume keeps the recovery choices");
    await act(async () => spinner(view).retry());
    assert.equal(attempts, 2);
    assert.deepEqual(events.log, ["push-local", "close", "logout"]);
    assert.equal(view.find("SigningOut").length, 0);
  } finally {
    await view.close();
  }
});

test("signing out on this phone anyway clears it and still turns push off at the server", async () => {
  const { events, view } = await signedIn();
  try {
    await act(async () => {
      view.find("Workspace")[0].signOutDevice(async () => {
        throw new GatewayError("Synthetic outage.");
      });
    });
    await act(async () => spinner(view).leave());
    assert.deepEqual(events.log, ["push-server", "close", "logout"]);
    assert.equal(view.find("Action")[0].title, "Sign in");
  } finally {
    await view.close();
  }
});

test("a failed cleanup after confirmation explains itself and never returns to the workspace", async () => {
  const { events, view } = await signedIn();
  events.logout = async () => {
    throw new GatewayError("Synthetic browser sign-out did not finish.");
  };
  try {
    await act(async () => view.find("Workspace")[0].signOutDevice(async () => {}));
    assert.equal(view.find("Workspace").length, 0);
    assert.equal(view.find("SigningOut").length, 0);
    await view.press("Connection details");
    assert.match(JSON.stringify(view.find("Label").map((l) => l.children)), /browser sign-out did not finish/);
  } finally {
    await view.close();
  }
});

test("a lock during sign-out does not block reconnecting after the unlock", async () => {
  const { events, view } = await signedIn();
  try {
    await act(async () => {
      view.find("Workspace")[0].signOutDevice(async () => {
        const locked = new UnlockError();
        events.lock(locked.message);
        throw locked;
      });
    });
    assert.equal(view.find("SigningOut").length, 0);
    await view.press("Unlock");
    events.log.length = 0;
    await act(async () => events.appState("background"));
    await act(async () => events.appState("active"));
    assert.deepEqual(events.log, ["connect"]);
    assert.equal(view.find("Workspace")[0].ready, true);
  } finally {
    await view.close();
  }
});

test("the sign-out screen blocks back only while working and announces each state", async () => {
  const announced = [];
  let handler;
  const SigningOut = screen("SigningOut", {
    "react-native": {
      AccessibilityInfo: {
        announceForAccessibility: (text) => announced.push(text),
        sendAccessibilityEvent() {},
      },
      ActivityIndicator: "ActivityIndicator",
      BackHandler: {
        addEventListener: (_, listen) => {
          handler = listen;
          return { remove: () => (handler = undefined) };
        },
      },
      ScrollView: "ScrollView",
      View: "View",
    },
    "./ui": { Action: "Action", Label: "Label", usePalette: () => ({ accent: "#000" }) },
  });
  const props = { retry() {}, leave() {} };
  const view = await mount(SigningOut, props);
  try {
    assert.equal(handler(), true);
    assert.equal(view.find("ActivityIndicator").length, 1);
    assert.deepEqual(announced, ["Signing out"]);
    await view.update({ ...props, error: "Synthetic timeout." });
    assert.equal(handler, undefined);
    assert.equal(view.find("ActivityIndicator").length, 0);
    assert.deepEqual(view.find("Action").map((a) => a.title), ["Try again", "Sign out on this phone anyway"]);
    assert.match(announced[1], /not confirmed/);
  } finally {
    await view.close();
  }
});
