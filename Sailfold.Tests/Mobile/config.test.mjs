import { test } from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { execFileSync } from "node:child_process";
import { cpSync, mkdtempSync, rmSync, symlinkSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { mobileModule } from "./screen.mjs";
const require = createRequire(import.meta.url);
const file = require.resolve("../../mobile/app.config.js");
function readConfig(env = {}) {
  const previous = process.env;
  try {
    process.env = env;
    delete require.cache[file];
    return require(file);
  } finally {
    process.env = previous;
  }
}
const valid = {
  AUTH0_DOMAIN: "login.example.test",
  AUTH0_CLIENT_ID: "native-example",
  GATEWAY_ORIGIN: "https://gateway.example.test",
  GATEWAY_AUDIENCE: "https://gateway.example.test/mcp",
};

test("offline prototype has no gateway and production requires public configuration", () => {
  assert.equal(readConfig().extra.gateway, null);
  assert.throws(
    () => readConfig({ APP_VARIANT: "production" }),
    /Set AUTH0_DOMAIN, AUTH0_CLIENT_ID, GATEWAY_ORIGIN and GATEWAY_AUDIENCE/,
  );
});
test("configured mobile builds require an explicit Auth0 API audience", () => {
  const { GATEWAY_AUDIENCE: _, ...withoutAudience } = valid;
  assert.throws(
    () => readConfig(withoutAudience),
    /GATEWAY_AUDIENCE.*Auth0 API Identifier/,
  );
  assert.equal(
    readConfig(valid).extra.gateway.audience,
    valid.GATEWAY_AUDIENCE,
  );
});
test("Android startup initializes Auth0 only with complete runtime metadata", () => {
  const appConfig = readConfig(valid).extra.gateway;
  const calls = [];
  function boot(gateway) {
    return mobileModule("native.ts", {
      "react-native": { Platform: { OS: "android" } },
      expo: { requireOptionalNativeModule: () => null },
      "./preferences": { unlockSupported: false },
      "expo-constants": { expoConfig: { extra: { gateway } } },
      "expo/fetch": {
        fetch: () => {
          throw Error("Startup should never make a gateway request");
        },
      },
      "react-native-auth0": class {
        constructor(options) {
          calls.push(options);
          if (
            typeof options.domain !== "string" ||
            typeof options.clientId !== "string"
          ) {
            throw Error("Incomplete native Auth0 configuration");
          }
        }
      },
    }).client;
  }
  for (const malformed of [
    undefined,
    null,
    {},
    [],
    { domain: valid.AUTH0_DOMAIN },
    { ...appConfig, audience: "" },
    { ...appConfig, customScheme: 42 },
  ]) {
    assert.equal(boot(malformed), null);
  }
  assert.deepEqual(calls, []);
  assert.equal(typeof boot(appConfig).gateway, "function");
  assert.deepEqual(calls, [
    { domain: valid.AUTH0_DOMAIN, clientId: valid.AUTH0_CLIENT_ID },
  ]);
});
test("native callbacks are isolated by variant and platform identifiers match", () => {
  const dev = readConfig(valid);
  const prod = readConfig({
    ...valid,
    APP_VARIANT: "production",
    UNRELATED_SECRET: "private-example",
  });
  assert.notEqual(dev.android.package, prod.android.package);
  for (const app of [dev, prod]) {
    assert.equal(app.android.package, app.ios.bundleIdentifier);
    assert.equal(
      app.plugins[0][1].customScheme,
      app.extra.gateway.customScheme,
    );
    assert.equal(
      app.extra.gateway.customScheme,
      app.android.package + ".auth0",
    );
    assert.equal(app.android.allowBackup, false);
    const build = app.plugins.find(
      ([name]) => name === "expo-build-properties",
    );
    assert.equal(build?.[1].android.minSdkVersion, 26);
    assert.ok(!JSON.stringify(app).includes("private-example"));
  }
});
test("no variant requests the draw-over-apps permission in its main manifest", () => {
  for (const env of [valid, { ...valid, APP_VARIANT: "production" }])
    assert.ok(
      readConfig(env).android.blockedPermissions.includes(
        "android.permission.SYSTEM_ALERT_WINDOW",
      ),
    );
});
test("app data is excluded from backup and device-to-device transfer", () => {
  assert.ok(readConfig(valid).plugins.includes("./plugins/android-data-extraction"));
  const { rules, referenceRules } = require("../../mobile/plugins/android-data-extraction");
  const domains = ["root", "file", "database", "sharedpref", "external"].flatMap(
    (domain) => (domain === "external" ? [domain] : [domain, "device_" + domain]),
  );
  for (const section of ["cloud-backup", "device-transfer"]) {
    const body = new RegExp(`<${section}>([\\s\\S]*?)</${section}>`).exec(rules)?.[1];
    assert.ok(body, section);
    assert.ok(!body.includes("<include"), section);
    for (const domain of domains)
      assert.ok(body.includes(`<exclude domain="${domain}" path="." />`), section + " " + domain);
  }
  const manifest = { manifest: { application: [{ $: { "android:name": ".MainApplication" } }] } };
  assert.equal(
    referenceRules(manifest).manifest.application[0].$["android:dataExtractionRules"],
    "@xml/sailfold_data_extraction_rules",
  );
  assert.throws(() => referenceRules({ manifest: {} }), /<application>.*android-data-extraction/);
});
test("gateway rejects plaintext, ambiguous origins, embedded credentials and paths", () => {
  for (const origin of [
    "http://gateway.test",
    "https://a@b.test",
    "https://test.example/path",
    "https://test.example?x",
    "https://test.example#x",
  ]) {
    assert.throws(
      () => readConfig({ ...valid, GATEWAY_ORIGIN: origin }),
      /GATEWAY_ORIGIN/,
    );
  }
  assert.throws(
    () => readConfig({ ...valid, AUTH0_DOMAIN: "https://login.example.test" }),
    /AUTH0_DOMAIN/,
  );
});

test("Android App Links require an explicit configured Dev build", () => {
  const enabled = { ...valid, AUTH0_ANDROID_APP_LINKS: "true" };
  assert.ok(
    readConfig(enabled).plugins.some(([name]) =>
      name.includes("withAndroidAuth0AppLinks"),
    ),
  );
  for (const env of [valid, { ...valid, AUTH0_ANDROID_APP_LINKS: "false" }]) {
    assert.ok(
      !readConfig(env).plugins.some(([name]) =>
        name.includes("withAndroidAuth0AppLinks"),
      ),
    );
  }
  assert.throws(
    () => readConfig({ ...valid, AUTH0_ANDROID_APP_LINKS: "yes" }),
    /AUTH0_ANDROID_APP_LINKS.*true.*false/,
  );
  assert.throws(
    () => readConfig({ AUTH0_ANDROID_APP_LINKS: "true" }),
    /Set AUTH0_DOMAIN, AUTH0_CLIENT_ID, GATEWAY_ORIGIN and GATEWAY_AUDIENCE/,
  );
  assert.throws(
    () => readConfig({ ...enabled, APP_VARIANT: "production" }),
    /AUTH0_ANDROID_APP_LINKS.*Sailfold Dev/,
  );
});

test("the installed Android APK selects the same callback for sign-in and sign-out", async () => {
  const appConfig = readConfig(valid).extra.gateway;
  for (const scenario of [
    {
      platform: "android",
      native: { usesAuth0AppLinks: true },
      scheme: "https",
    },
    { platform: "android", native: {}, scheme: appConfig.customScheme },
    {
      platform: "ios",
      native: { usesAuth0AppLinks: true },
      scheme: appConfig.customScheme,
    },
  ]) {
    const calls = [];
    const client = mobileModule("native.ts", {
      "react-native": { Platform: { OS: scenario.platform } },
      expo: { requireOptionalNativeModule: () => scenario.native },
      "./preferences": { unlockSupported: false },
      "expo-constants": { expoConfig: { extra: { gateway: appConfig } } },
      "expo/fetch": { fetch: () => {} },
      "react-native-auth0": class {
        credentialsManager = {
          clearCredentials: async () => {},
          saveCredentials: async () => {},
        };
        webAuth = {
          authorize: async (params, options) => {
            assert.equal(params.audience, valid.GATEWAY_AUDIENCE);
            calls.push(["authorize", options.customScheme]);
            return {};
          },
          clearSession: async (_, options) => {
            calls.push(["clearSession", options.customScheme]);
          },
        };
      },
    }).client;

    await client.login();
    await client.logout();
    assert.deepEqual(calls, [
      ["authorize", scenario.scheme],
      ["clearSession", scenario.scheme],
    ]);
  }
});

test("Expo generates a single verified Android callback and retains the iOS scheme", (t) => {
  const mobile = fileURLToPath(new URL("../../mobile/", import.meta.url));
  const project = mkdtempSync(join(tmpdir(), "sailfold-auth0-config-"));
  t.after(() => rmSync(project, { recursive: true, force: true }));
  for (const file of ["app.config.js", "package.json", "assets", "plugins"]) {
    cpSync(join(mobile, file), join(project, file), { recursive: true });
  }
  symlinkSync(
    join(mobile, "node_modules"),
    join(project, "node_modules"),
    "junction",
  );
  const raw = execFileSync(
    process.execPath,
    [
      join(project, "node_modules", "expo", "bin", "cli"),
      "config",
      "--type",
      "introspect",
      "--json",
    ],
    {
      cwd: project,
      encoding: "utf8",
      env: {
        ...process.env,
        ...valid,
        APP_VARIANT: "development",
        AUTH0_ANDROID_APP_LINKS: "true",
        EXPO_NO_DOTENV: "1",
        EXPO_NO_TELEMETRY: "1",
      },
    },
  );
  const { android, ios } = JSON.parse(raw)._internal.modResults;
  const app = android.manifest.manifest.application[0];
  const redirect = app.activity.find(
    ({ $ }) =>
      $["android:name"] === "com.auth0.android.provider.RedirectActivity",
  );
  const filters = redirect["intent-filter"];
  assert.equal(filters.length, 1);
  assert.equal(filters[0].$["android:autoVerify"], "true");
  assert.deepEqual(filters[0].data, [
    {
      $: {
        "android:scheme": "https",
        "android:host": valid.AUTH0_DOMAIN,
        "android:path": "/android/app.sailfold.mobile.dev/callback",
      },
    },
  ]);
  const nativeFlag = app["meta-data"].find(
    ({ $ }) => $["android:name"] === "app.sailfold.AUTH0_ANDROID_APP_LINKS",
  );
  assert.equal(nativeFlag.$["android:value"], "true");
  assert.deepEqual(
    ios.infoPlist.CFBundleURLTypes.find(
      (type) => type.CFBundleURLName === "auth0",
    ).CFBundleURLSchemes,
    ["app.sailfold.mobile.dev.auth0"],
  );
});
