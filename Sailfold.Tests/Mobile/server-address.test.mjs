import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, mobileModule, screen } from "./screen.mjs";
import {
  checkServer,
  connectionAt,
  parseAddress,
  savedConnection,
  switchServer,
} from "../../mobile/src/serverAddress.ts";

const built = {
  domain: "login.example.test",
  clientId: "client",
  origin: "https://old.example.test",
  audience: "https://old.example.test/mcp",
  customScheme: "app.auth0",
};
const next = "https://new.example.test";
const description = (origin, issuer = "https://login.example.test/") => ({
  ok: true,
  status: 200,
  json: async () => ({ resource: origin + "/mcp", authorization_servers: [issuer] }),
});

test("accepts an address with or without the scheme", () => {
  assert.equal(parseAddress(" New.Example.Test/ "), next);
  assert.equal(parseAddress(next + ":443"), next);
  assert.equal(parseAddress(next + ":8443"), next + ":8443");
});

test("rejects each unusable address and says why", () => {
  for (const [input, reason] of [
    ["  ", /No server address was entered/],
    ["http://new.example.test", /must start with https/],
    ["https://someone@new.example.test", /user name or password/],
    ["https://new.example.test/mcp", /path or query/],
    ["https://new.example.test?x=1", /path or query/],
    ["https://new example test", /not a server address/],
    ["https://new.example.test:99999", /not a server address/],
    ["https://localhost", /this phone itself/],
    ["https://127.0.0.1", /this phone itself/],
  ])
    assert.throws(() => parseAddress(input), reason, input);
});

const fixed = { ...built, audience: "fixed-api" };

test("the audience follows the address, and a fixed audience keeps the built address", () => {
  assert.equal(connectionAt(built, next).audience, next + "/mcp");
  assert.equal(connectionAt(fixed, fixed.origin).audience, "fixed-api");
  assert.throws(() => connectionAt(fixed, next), /built for https:\/\/old\.example\.test.*GATEWAY_ORIGIN/);
});

test("a build with a fixed audience ignores a saved address and will not switch", async () => {
  const failures = [];
  const saved = savedConnection(fixed, { read: () => next }, (error) => failures.push(error));
  assert.equal(saved, fixed);
  assert.match(failures[0].message, /GATEWAY_ORIGIN/);
  const { log, run } = switching({
    built: fixed,
    current: fixed,
    fetcher: async () => assert.fail("no request is made"),
  });
  await assert.rejects(run(next), /GATEWAY_ORIGIN/);
  assert.deepEqual(log, []);
});

test("the app offers no address change for a fixed audience", () => {
  const native = mobileModule("native.ts", {
    "react-native": { Platform: { OS: "android", Version: 34 } },
    expo: { requireOptionalNativeModule: () => null },
    "./preferences": { unlockSupported: false },
    "expo-constants": { expoConfig: { extra: { gateway: fixed } } },
    "expo/fetch": { fetch() {} },
    "expo-file-system": {
      Paths: {},
      File: class {
        get exists() { return true; }
        textSync() { return next; }
      },
    },
    "react-native-auth0": class {},
  });
  assert.equal(native.server, null);
});

test("starts with the saved address, and with the built one when it is unusable", () => {
  const failures = [];
  const failed = (error) => failures.push(error);
  assert.equal(savedConnection(built, { read: () => next }, failed).origin, next);
  assert.equal(savedConnection(built, { read: () => null }, failed), built);
  assert.equal(savedConnection(built, { read: () => "http://bad" }, failed), built);
  assert.equal(failures.length, 1);
});

test("refuses a server that is not this household's", async () => {
  const target = connectionAt(built, next);
  for (const [fetcher, reason] of [
    [async () => { throw Error("certificate expired"); }, /Could not connect.*certificate expired/],
    [
      async () => ({ ok: true, status: 200, json: async () => { throw SyntaxError("Unexpected token <"); } }),
      /answered, but not with a Sailfold sign-in description.*Unexpected token </,
    ],
    [async () => ({ ok: false, status: 404 }), /status 404/],
    [async () => description("https://other.example.test"), /does not say this is its address/],
    [async () => description(next, "https://elsewhere.example.test/"), /different sign-in provider/],
  ])
    await assert.rejects(checkServer(target, fetcher), reason);
  await checkServer(target, async (url) => {
    assert.equal(url, next + "/.well-known/oauth-protected-resource/mcp");
    return description(next);
  });
});

test("says when the server does not answer in time", async () => {
  await assert.rejects(
    checkServer(
      connectionAt(built, next),
      (_, { signal }) =>
        new Promise((_, reject) => signal.addEventListener("abort", () => reject(Error("aborted")))),
      10,
    ),
    /did not answer within 0\.01 seconds/,
  );
});

function switching(overrides = {}) {
  const log = [];
  return {
    log,
    run: (input) =>
      switchServer({
        built,
        current: built,
        input,
        store: { read: () => null, write: async (value) => log.push("save " + value) },
        fetcher: async () => description(next),
        signOut: async () => log.push("sign-out"),
        ...overrides,
      }),
  };
}

test("switching checks, signs out, then saves", async () => {
  const { log, run } = switching();
  assert.equal((await run("new.example.test")).audience, next + "/mcp");
  assert.deepEqual(log, ["sign-out", "save " + next]);
});

test("a rejected or unchanged address keeps the sign-in and saves nothing", async () => {
  for (const [input, fetcher] of [
    ["http://new.example.test", undefined],
    [built.origin, undefined],
    [next, async () => ({ ok: false, status: 502 })],
  ]) {
    const { log, run } = switching(fetcher ? { fetcher } : {});
    await assert.rejects(run(input));
    assert.deepEqual(log, []);
  }
});

test("an address that cannot be saved says the member is signed out", async () => {
  const { run } = switching({
    store: { read: () => null, write: async () => { throw Error("full"); } },
  });
  await assert.rejects(run(next), /signed out, but the new address could not be saved \(full\)/);
});

test("the app clears the old sign-in and uses the new address after a switch", async () => {
  const log = [];
  let saved = null;
  const native = mobileModule("native.ts", {
    "react-native": { Platform: { OS: "android", Version: 34 } },
    expo: { requireOptionalNativeModule: () => null },
    "./preferences": { unlockSupported: false },
    "expo-constants": { expoConfig: { extra: { gateway: built } } },
    "expo/fetch": { fetch: async () => description(next) },
    "expo-file-system": {
      Paths: {},
      File: class {
        get exists() { return saved !== null; }
        textSync() { return saved; }
        async write(value) { saved = value; }
      },
    },
    "./pushState": { disablePush: async () => log.push("push-off") },
    "react-native-auth0": class {
      credentialsManager = { clearCredentials: async () => log.push("clear") };
      webAuth = {
        authorize: async ({ audience }) => log.push("authorize " + audience),
      };
    },
  });
  const before = native.client;
  assert.equal(native.server.address(), built.origin);
  await native.server.change(next);
  assert.deepEqual(log, ["push-off", "clear"]);
  assert.equal(saved, next);
  assert.equal(native.server.address(), next);
  assert.notEqual(native.client, before);
});

test("the address cannot be changed on iOS", () => {
  const native = mobileModule("native.ts", {
    "react-native": { Platform: { OS: "ios" } },
    expo: { requireOptionalNativeModule: () => null },
    "./preferences": { unlockSupported: false },
    "expo-constants": { expoConfig: { extra: { gateway: built } } },
    "expo/fetch": { fetch() {} },
    "react-native-auth0": class {},
  });
  assert.equal(native.server, null);
});

test("the form passes the typed address on and shows why it was rejected", async () => {
  const ServerAddressForm = screen("ServerAddressForm");
  const typed = [];
  const view = await mount(ServerAddressForm, {
    address: built.origin,
    change: async (input) => {
      typed.push(input);
      parseAddress(input);
    },
  });
  try {
    await view.press("Server address");
    await act(async () => view.find("Field")[0].onChangeText("http://bad.example.test"));
    await view.press("Use this address");
    assert.deepEqual(typed, ["http://bad.example.test"]);
    assert.ok(view.find("Label").some((label) => label.kind === "alert" && /https/.test(label.children)));
  } finally {
    await view.close();
  }
});
