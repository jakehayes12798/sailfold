const {
  AndroidConfig,
  withAndroidManifest,
  withAppBuildGradle,
} = require("expo/config-plugins");

const signingScript =
  "apply from: rootProject.file('../plugins/android-app-links-signing.gradle')";

module.exports = function withAndroidAuth0AppLinks(
  config,
  { domain, customScheme },
) {
  const callbackPath = "/android/" + config.android.package + "/callback";
  config = withAndroidManifest(config, (mod) => {
    const main = AndroidConfig.Manifest.getMainApplicationOrThrow(
      mod.modResults,
    );
    const redirect = main.activity?.find(
      (activity) =>
        activity.$["android:name"] ===
        "com.auth0.android.provider.RedirectActivity",
    );
    const filters = redirect?.["intent-filter"];
    const filter = filters?.[0];
    const callbacks = filter?.data ?? [];
    if (
      filters?.length !== 1 ||
      callbacks.length === 0 ||
      callbacks.some(
        ({ $: data }) =>
          data?.["android:host"] !== domain ||
          !(
            (data["android:scheme"] === customScheme &&
              data["android:pathPrefix"] === callbackPath) ||
            (data["android:scheme"] === "https" &&
              data["android:path"] === callbackPath)
          ),
      )
    ) {
      throw Error(
        "Cannot configure the verified Android Auth0 callback. Place the Sailfold App Links plugin before the supported Auth0 Expo plugin in app.config.js, then regenerate Android with expo prebuild --clean.",
      );
    }

    filter.$ = { ...filter.$, "android:autoVerify": "true" };
    filter.data = [
      {
        $: {
          "android:scheme": "https",
          "android:host": domain,
          "android:path": callbackPath,
        },
      },
    ];
    main["meta-data"] ??= [];
    AndroidConfig.Manifest.addMetaDataItemToMainApplication(
      main,
      "app.guardianeye.AUTH0_ANDROID_APP_LINKS",
      "true",
    );
    return mod;
  });

  return withAppBuildGradle(config, (mod) => {
    if (mod.modResults.language !== "groovy") {
      throw Error(
        "Cannot configure Auth0 App Links signing in a non-Groovy Android app build. Regenerate Android with the supported Expo template before building Sailfold Dev.",
      );
    }
    if (!mod.modResults.contents.includes(signingScript)) {
      mod.modResults.contents += "\n" + signingScript + "\n";
    }
    return mod;
  });
};
