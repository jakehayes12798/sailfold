// Native callbacks and the JS client use the same build-time values.
const release = process.env.APP_VARIANT === "production";
const id = release ? "app.sailfold.mobile" : "app.sailfold.mobile.dev";
const domain = process.env.AUTH0_DOMAIN || "login.example.invalid";
const clientId = process.env.AUTH0_CLIENT_ID || "";
const audience = process.env.GATEWAY_AUDIENCE || "";
const origin = process.env.GATEWAY_ORIGIN || "";
const configured = !!(
  process.env.AUTH0_DOMAIN &&
  clientId &&
  origin &&
  audience
);
const customScheme = id + ".auth0";
// Firebase configuration stays outside source control; without it the build has no push.
const firebase = process.env.GOOGLE_SERVICES_JSON || "";
if (firebase && !require("node:fs").existsSync(firebase))
  throw Error(
    "GOOGLE_SERVICES_JSON does not point to a file. Set it to the path of the google-services.json downloaded from your Firebase project for " +
      id +
      ", or unset it to build without push notifications.",
  );
const appLinksSetting = process.env.AUTH0_ANDROID_APP_LINKS || "false";
if (appLinksSetting !== "true" && appLinksSetting !== "false")
  throw Error(
    "Invalid AUTH0_ANDROID_APP_LINKS. Set true for the verified Sailfold Dev callback or false to use the custom scheme.",
  );
const androidAppLinks = appLinksSetting === "true";
if (release && androidAppLinks)
  throw Error(
    "AUTH0_ANDROID_APP_LINKS is currently supported only for Sailfold Dev. Set it to false for production builds.",
  );
if (!/^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$/.test(domain))
  throw Error(
    "Invalid AUTH0_DOMAIN. Enter the lowercase Auth0 hostname without a scheme or path.",
  );
if (
  origin &&
  (!/^https:\/\/[a-z0-9.-]+(:[0-9]+)?$/.test(origin) ||
    new URL(origin).origin !== origin)
)
  throw Error(
    "Invalid GATEWAY_ORIGIN. Use a canonical HTTPS origin without a path or trailing slash.",
  );
const hasConfiguration = !!(
  process.env.AUTH0_DOMAIN ||
  process.env.AUTH0_CLIENT_ID ||
  process.env.GATEWAY_ORIGIN ||
  process.env.GATEWAY_AUDIENCE
);
if ((release || hasConfiguration || androidAppLinks) && !configured)
  throw Error(
    "Mobile Auth0 configuration incomplete. Set AUTH0_DOMAIN, AUTH0_CLIENT_ID, GATEWAY_ORIGIN and GATEWAY_AUDIENCE to the tenant, native client ID, Gateway origin and Auth0 API Identifier before building.",
  );

// Sailfold's two typefaces, built into the app (docs/brand/sailfold/STYLE-GUIDE.md). Licenses: assets/fonts.
const googleFont = (family, weight, file) => ({
  weight,
  path: `./node_modules/@expo-google-fonts/${family}/${file}`,
});
const fonts = [
  {
    fontFamily: "Instrument Sans",
    fontDefinitions: [
      googleFont("instrument-sans", 400, "400Regular/InstrumentSans_400Regular.ttf"),
      googleFont("instrument-sans", 600, "600SemiBold/InstrumentSans_600SemiBold.ttf"),
    ],
  },
  {
    fontFamily: "Bricolage Grotesque",
    fontDefinitions: [
      googleFont("bricolage-grotesque", 500, "500Medium/BricolageGrotesque_500Medium.ttf"),
      googleFont("bricolage-grotesque", 700, "700Bold/BricolageGrotesque_700Bold.ttf"),
    ],
  },
];

module.exports = {
  name: release ? "Sailfold" : "Sailfold Dev",
  slug: "sailfold",
  version: "0.1.0",
  platforms: ["android", "ios"],
  userInterfaceStyle: "automatic",
  icon: "./assets/icon.png",
  android: {
    package: id,
    adaptiveIcon: {
      foregroundImage: "./assets/adaptive-icon.png",
      monochromeImage: "./assets/adaptive-icon-mono.png",
      backgroundColor: "#EEEFF8",
    },
    allowBackup: false,
    ...(firebase ? { googleServicesFile: firebase } : {}),
    blockedPermissions: [
      "android.permission.RECORD_AUDIO",
      // Only needed for scheduled local notifications, which the app does not use.
      "android.permission.RECEIVE_BOOT_COMPLETED",
      "android.permission.READ_EXTERNAL_STORAGE",
      "android.permission.WRITE_EXTERNAL_STORAGE",
      // Declared by Expo's template and unused. Debug builds keep it from their own manifest.
      "android.permission.SYSTEM_ALERT_WINDOW",
    ],
  },
  ios: { bundleIdentifier: id, supportsTablet: true },
  plugins: [
    // Expo runs manifest mods in reverse order, so Auth0 creates the redirect first.
    ...(androidAppLinks
      ? [["./plugins/withAndroidAuth0AppLinks", { domain, customScheme }]]
      : []),
    ["react-native-auth0", { domain, customScheme }],
    ["expo-build-properties", { android: { minSdkVersion: 26 } }],
    ["expo-font", { android: { fonts }, ios: { fonts: fonts.flatMap((font) => font.fontDefinitions.map((face) => face.path)) } }],
    "./plugins/secure-android-window",
    "./plugins/android-data-extraction",
    "./plugins/android-audio-share",
    [
      "expo-audio",
      {
        microphonePermission: false,
        recordAudioAndroid: false,
        enableBackgroundPlayback: false,
        enableBackgroundRecording: false,
      },
    ],
    // Mods run in reverse order, so listing this first removes the entitlement after it is added.
    "./plugins/without-ios-push",
    ["expo-notifications", { defaultChannel: "care-reminders", icon: "./assets/notification-icon.png", color: "#3D4475" }],
    // The sign-in screen that follows is always dark, so the splash is too.
    ["expo-splash-screen", { image: "./assets/splash.png", imageWidth: 160, backgroundColor: "#0C0D1D" }],
  ],
  extra: {
    gateway: configured
      ? { domain, clientId, origin, audience, customScheme }
      : null,
    push: !!firebase,
  },
};
