import { test } from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { readdirSync, readFileSync } from "node:fs";
import { dark, light } from "../../packages/shared/src/tokens.ts";
import { mobileModule, mount } from "./screen.mjs";
import * as art from "../../mobile/src/brandArt.ts";

const read = (path) => readFileSync(new URL("../../" + path, import.meta.url), "utf8");
const require = createRequire(import.meta.url);
const appConfig = require.resolve("../../mobile/app.config.js");
function config(env) {
  const previous = process.env;
  try {
    process.env = env;
    delete require.cache[appConfig];
    return require(appConfig);
  } finally {
    process.env = previous;
  }
}
const release = {
  APP_VARIANT: "production",
  AUTH0_DOMAIN: "login.example.test",
  AUTH0_CLIENT_ID: "native-example",
  GATEWAY_ORIGIN: "https://gateway.example.test",
  GATEWAY_AUDIENCE: "https://gateway.example.test/mcp",
};

test("the app is Sailfold under the chosen Android ids", () => {
  const dev = config({});
  const prod = config(release);
  assert.deepEqual([dev.name, dev.android.package], ["Sailfold Dev", "app.sailfold.mobile.dev"]);
  assert.deepEqual([prod.name, prod.android.package], ["Sailfold", "app.sailfold.mobile"]);
});

test("the brand art in the mobile app is the approved art, unchanged", () => {
  for (const [name, master] of [
    ["lockup", "lockup"],
    ["lockupDark", "lockup-dark"],
    ["markSmall", "mark-small"],
    ["markSmallDark", "mark-small-dark"],
  ])
    assert.equal(
      art[name],
      read(`docs/brand/sailfold/${master}.svg`).trim(),
      `mobile/src/brandArt.ts is out of date for ${master}.svg. Run node scripts/build-brand-icons.mjs.`,
    );
});

test("every icon and splash image the build names is a square PNG of the expected size", () => {
  const app = config({});
  const plugin = (name) => app.plugins.find((entry) => entry[0] === name)[1];
  for (const [path, size] of [
    [app.icon, 1024],
    [app.android.adaptiveIcon.foregroundImage, 1024],
    [app.android.adaptiveIcon.monochromeImage, 1024],
    [plugin("expo-splash-screen").image, 1024],
    [plugin("expo-notifications").icon, 96],
  ]) {
    const png = readFileSync(new URL("../../mobile/" + path, import.meta.url));
    assert.deepEqual([png.readUInt32BE(16), png.readUInt32BE(20)], [size, size], path);
  }
});

test("every typeface a screen asks for is built into the app", () => {
  const fonts = config({}).plugins.find(([name]) => name === "expo-font")[1];
  const built = new Map(
    fonts.android.fonts.map((family) => [family.fontFamily, family.fontDefinitions.map((face) => String(face.weight))]),
  );
  for (const style of Object.values(mobileModule("type.ts").type))
    assert.ok(built.get(style.fontFamily)?.includes(style.fontWeight), `${style.fontFamily} ${style.fontWeight}`);
  for (const file of readdirSync(new URL("../../mobile/src/", import.meta.url)))
    for (const [, family] of read("mobile/src/" + file).matchAll(/fontFamily: "([^"]+)"/g))
      assert.ok(built.has(family), `mobile/src/${file} uses ${family}, which app.config.js does not build in`);
  for (const face of fonts.ios.fonts)
    assert.ok(readFileSync(new URL("../../mobile/" + face, import.meta.url)).length > 0, face);
});

test("the header mark and lockup follow the theme, and only the lockup is announced", async () => {
  for (const [palette, mark, lockup] of [
    [light, art.markSmall, art.lockup],
    [dark, art.markSmallDark, art.lockupDark],
  ]) {
    const { Mark, Lockup } = mobileModule("Mark.tsx", {
      "react-native-svg": { SvgXml: "SvgXml" },
      "./ui": { usePalette: () => palette },
      "./brandArt": art,
    });
    const header = await mount(Mark, { size: 32 });
    const signIn = await mount(Lockup, { height: 56 });
    try {
      assert.equal(header.find("SvgXml")[0].xml, mark);
      assert.equal(header.find("SvgXml")[0].accessible, false);
      assert.equal(signIn.find("SvgXml")[0].xml, lockup);
      assert.equal(signIn.find("View")[0].accessibilityLabel, "Sailfold");
    } finally {
      header.close();
      signIn.close();
    }
  }
});

test("no screen text in the app still says GuardianEye", () => {
  // The Auth0 scopes keep the old name: they are granted permissions, which renaming would take away (docs/rename-to-sailfold.md).
  const old = /GuardianEye(?!:(?:read|write)\b)/i;
  const folders = ["mobile/src/", "mobile/modules/device-capabilities/android/src/main/java/app/sailfold/capabilities/"];
  for (const folder of folders)
    for (const file of readdirSync(new URL("../../" + folder, import.meta.url)))
      assert.doesNotMatch(read(folder + file), old, folder + file);
});
