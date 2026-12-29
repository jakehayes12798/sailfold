import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import { Gateway, SessionError, UnlockError } from "../../mobile/src/gateway.ts";
import { session } from "../../mobile/src/session.ts";
import { chrome } from "../../mobile/src/chrome.ts";

const failure = (type) => Object.assign(Error("private detail"), { type });

/** A synthetic phone: one credential store, a plain reader and a reader behind the device unlock. */
function phone({ saved = null, stored = true, signedInAs = "member-a" } = {}) {
  const state = { saved, stored, member: signedInAs, prompt: null, prompts: 0, events: [] };
  const read = async () => {
    if (!state.stored) throw failure("NO_CREDENTIALS");
    return { accessToken: "example", idToken: state.member };
  };
  const plain = {
    getCredentials: read,
    hasValidCredentials: async () => (state.events.push("probe"), state.stored),
    saveCredentials: async () => { state.stored = true; },
    clearCredentials: async () => { state.stored = false; },
  };
  const gated = {
    getCredentials: async () => {
      if (!state.stored) throw failure("NO_CREDENTIALS");
      state.prompts++;
      state.events.push("prompt");
      if (state.prompt) throw failure(state.prompt);
      return read();
    },
  };
  state.account = session(
    plain,
    { authorize: async () => ({ idToken: state.member }), clearSession: async () => {} },
    "api",
    "app.auth0",
    () => {},
    {
      manager: () => gated,
      preference: {
        isSet: async () => state.saved !== null,
        matches: async (member) => state.saved === member,
        save: async (member) => { state.saved = member; },
      },
      identify: (credentials) => credentials.idToken,
    },
  );
  return state;
}

test("without the option nothing is restorable and no prompt appears", async () => {
  const device = phone();
  assert.equal(await device.account.restorable(), false);
  assert.equal(device.prompts, 0);
});

test("a restore prompts once, after the plain manager has reset the native one", async () => {
  const device = phone({ saved: "member-a" });
  assert.equal(await device.account.restorable(), true);
  device.events.length = 0;
  await device.account.restore();
  assert.deepEqual(device.events, ["probe", "prompt"]);
});

test("cancelling the prompt or losing the network keeps the stored session", async () => {
  for (const [type, expected] of [
    ["BIOMETRICS_FAILED", UnlockError],
    ["NO_NETWORK", /Auth0 was unreachable/],
  ]) {
    const device = phone({ saved: "member-a" });
    device.prompt = type;
    await assert.rejects(device.account.restore(), expected);
    assert.equal(device.stored, true);
    assert.equal(device.saved, "member-a");
    device.prompt = null;
    await device.account.restore();
  }
});

test("a rejected, missing or other member's session cannot be restored", async () => {
  const revoked = phone({ saved: "member-a" });
  revoked.prompt = "RENEW_FAILED";
  await assert.rejects(revoked.account.restore(), SessionError);
  const missing = phone({ saved: "member-a", stored: false });
  assert.equal(await missing.account.restorable(), false);
  await assert.rejects(missing.account.restore(), SessionError);
  const other = phone({ saved: "member-a", signedInAs: "member-b" });
  await assert.rejects(other.account.restore(), SessionError);
});

test("the option is saved only when the unlock works for the signed-in member", async () => {
  const device = phone();
  device.prompt = "BIOMETRICS_FAILED";
  await assert.rejects(device.account.enableUnlock("member-a"), UnlockError);
  assert.equal(device.saved, null);
  device.prompt = null;
  await assert.rejects(device.account.enableUnlock("member-b"), SessionError);
  assert.equal(device.saved, null);
  await device.account.enableUnlock("member-a");
  assert.equal(device.saved, "member-a");
});

test("a token read already in flight does not stand in for the prompt", async () => {
  const device = phone();
  const earlier = device.account.credentials();
  await device.account.enableUnlock("member-a");
  await earlier;
  assert.equal(device.prompts, 1);
});

test("sign-out and turning the option off remove it", async () => {
  const device = phone({ saved: "member-a" });
  await device.account.disableUnlock();
  assert.equal(device.saved, null);
  await device.account.enableUnlock("member-a");
  await device.account.logout();
  assert.equal(device.saved, null);
  assert.equal(device.stored, false);
  assert.equal(await device.account.restorable(), false);
});

test("a browser sign-in keeps the option only for the same member on a phone that can unlock", async () => {
  const same = phone({ saved: "member-a" });
  await same.account.login();
  assert.equal(same.saved, "member-a");
  assert.equal(same.prompts, 1);

  const switched = phone({ saved: "member-a", signedInAs: "member-b" });
  await switched.account.login();
  assert.equal(switched.saved, null);
  assert.equal(switched.prompts, 0);

  const noScreenLock = phone({ saved: "member-a" });
  noScreenLock.prompt = "BIOMETRICS_FAILED";
  await noScreenLock.account.login();
  assert.equal(noScreenLock.saved, null);
  noScreenLock.prompts = 0;
  await noScreenLock.account.credentials();
  assert.equal(noScreenLock.prompts, 0);
});

test("a cancelled unlock does not invalidate the gateway session", async () => {
  const gateway = new Gateway(
    "https://gateway.example.test",
    async () => { throw new UnlockError(); },
    () => assert.fail("nothing may be sent"),
    () => assert.fail("the session must not be treated as expired"),
  );
  await assert.rejects(gateway.connect(), UnlockError);
});

test("the native client asks once an hour and allows the screen lock", async () => {
  for (const [version, level] of [[29, "weak"], [34, "strong"]]) {
    const created = [];
    let unlock;
    mobileModule("native.ts", {
      "react-native": { Platform: { OS: "android", Version: version } },
      expo: { requireOptionalNativeModule: () => null },
      "expo-constants": {
        expoConfig: { extra: { gateway: {
          domain: "login.example.test", clientId: "client", audience: "api",
          origin: "https://gateway.example.test", customScheme: "app.auth0",
        } } },
      },
      "expo/fetch": { fetch() {} },
      "./preferences": { unlockSupported: true },
      "./session": { session: (...args) => ((unlock = args[5]), {}) },
      "react-native-auth0": {
        __esModule: true,
        default: class {
          constructor(options) { created.push(options); }
          credentialsManager = {};
        },
        BiometricPolicy: { appLifecycle: "appLifecycle" },
        LocalAuthenticationLevel: { weak: "weak", strong: "strong" },
      },
    });
    assert.equal(created.length, 1);
    assert.equal(created[0].localAuthenticationOptions, undefined);
    unlock.manager();
    unlock.manager();
    assert.equal(created.length, 2);
    const options = created[1].localAuthenticationOptions;
    assert.equal(options.authenticationLevel, level);
    assert.equal(options.deviceCredentialFallback, true);
    assert.equal(options.biometricPolicy, "appLifecycle");
    assert.equal(options.biometricTimeout, 3600);
  }
});

const ui = {
  Card: "Card",
  Action: "Action",
  Field: "Field",
  Label: "Label",
  usePalette: () => chrome(true, false).palette,
};
const titles = (view) => view.find("Action").map((action) => action.title);

function app(client) {
  return mobileModule("App.tsx", {
    "react-native": {
      Platform: { OS: "android" },
      AppState: { currentState: "active", addEventListener: () => ({ remove() {} }) },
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
    "./native": { client },
    "./Workspace": { Workspace: "Workspace" },
    "./SigningOut": { SigningOut: "SigningOut" },
    "./RecordingInbox": { RecordingInbox: () => null },
    "./captureSettings": {
      useCaptureSettings: () => ({ allowed: false, remembered: false, busy: false, error: "", change: async () => {} }),
    },
    "./preferences": { loadAppearance: async () => "system", storeAppearance: async () => {} },
    "../assets/icon.png": "icon",
    "./ui": ui,
  }).default;
}

test("a cold start shows no workspace until the unlock succeeds, and offers both ways forward", async () => {
  let cancel = true;
  let lock;
  let cleared = 0;
  const view = await mount(app({
    restorable: async () => true,
    restore: async () => { if (cancel) throw new UnlockError(); },
    member: async () => "member-a",
    clear: async () => { cleared++; },
    gateway: (_, __, onLock) => {
      lock = onLock;
      return { connect: async () => {}, close() {} };
    },
  }), {});
  try {
    assert.equal(view.find("Workspace").length, 0);
    assert.deepEqual(titles(view).slice(0, 2), ["Unlock", "Sign in again"]);
    cancel = false;
    await view.press("Unlock");
    assert.equal(view.find("Workspace")[0].ready, true);
    // A later prompt that is cancelled hides the records and keeps the session.
    await act(async () => lock(new UnlockError().message));
    assert.equal(view.find("Workspace").length, 0);
    assert.ok(titles(view).includes("Unlock"));
    assert.equal(cleared, 0);
  } finally {
    await view.close();
  }
});

test("a cold start with a rejected session clears it and asks for a full sign-in", async () => {
  let cleared = 0;
  const view = await mount(app({
    restorable: async () => true,
    restore: async () => { throw new SessionError(); },
    clear: async () => { cleared++; },
  }), {});
  try {
    assert.equal(cleared, 1);
    assert.deepEqual(titles(view).slice(0, 1), ["Sign in again"]);
    assert.equal(view.find("Workspace").length, 0);
  } finally {
    await view.close();
  }
});

test("Settings offers the option only where unlock is supported", async () => {
  const Settings = screen("Settings", { "react-native": { ScrollView: "ScrollView" } });
  let chosen;
  const unlock = { available: true, enabled: false, busy: false, error: "", change: async (value) => { chosen = value; } };
  const props = { appearance: "system", busy: false, error: "", chooseAppearance: async () => {} };
  const view = await mount(Settings, { ...props, unlock });
  try {
    await view.press("Unlock with this phone");
    assert.equal(chosen, true);
    await view.update({ ...props, unlock: { ...unlock, enabled: true } });
    assert.ok(titles(view).includes("Require full sign-in"));
    await view.update({ ...props, unlock: { ...unlock, available: false } });
    assert.ok(!titles(view).includes("Unlock with this phone"));
  } finally {
    await view.close();
  }
});

test("the setting reflects the member and reports a prompt that did not finish", async () => {
  const { useUnlockSettings } = mobileModule("unlockSettings.ts", {
    "./gateway.ts": { message: (error) => error.message },
    "./session.ts": { safeErrorCode: () => "synthetic" },
  });
  const account = {
    unlockSupported: true,
    unlockEnabled: async () => false,
    enableUnlock: async () => { throw new UnlockError(); },
    disableUnlock: async () => {},
  };
  let setting;
  function Probe() {
    setting = useUnlockSettings(account, "member-a");
    return null;
  }
  const view = await mount(Probe, {});
  try {
    await act(() => setting.change(true));
    assert.equal(setting.enabled, false);
    assert.match(setting.error, /stayed locked/);
  } finally {
    await view.close();
  }
});

test("only a missing or rejected session counts as ended", async () => {
  for (const [type, ended] of [
    ["RENEW_FAILED", true],
    ["SESSION_EXPIRED", true],
    ["NO_NETWORK", false],
    ["API_ERROR", false],
    [null, false],
  ]) {
    const account = session(
      {
        hasValidCredentials: async () => true,
        getCredentials: async () => {
          if (type) throw failure(type);
          return {};
        },
      },
      {},
      "api",
      "app.auth0",
    );
    assert.equal(await account.ended(), ended, String(type));
  }
  assert.equal(await phone({ stored: false }).account.ended(), true);
  const locked = phone({ saved: "member-a" });
  assert.equal(await locked.account.ended(), false);
  assert.equal(locked.prompts, 0);
});
