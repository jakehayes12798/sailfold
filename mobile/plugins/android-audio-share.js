const {
  AndroidConfig,
  withAndroidManifest,
  withMainActivity,
} = require("expo/config-plugins");

const action = "android.intent.action.SEND";
const marker = "GuardianEye audio share";

function addAudioFilter(activity) {
  const filters = (activity["intent-filter"] ??= []);
  if (
    filters.some(
      (filter) =>
        filter.action?.some((item) => item.$["android:name"] === action) &&
        filter.data?.some((item) => item.$["android:mimeType"] === "audio/*"),
    )
  )
    return;
  filters.push({
    action: [{ $: { "android:name": action } }],
    category: [{ $: { "android:name": "android.intent.category.DEFAULT" } }],
    data: [{ $: { "android:mimeType": "audio/*" } }],
  });
}

function retainShareIntent(contents, language) {
  if (contents.includes(marker)) return contents;
  const onCreate = /^  override fun onCreate\(/m;
  if (
    language !== "kt" ||
    !onCreate.test(contents) ||
    /override\s+fun\s+onNewIntent\s*\(/.test(contents)
  ) {
    throw new Error(
      "Could not register the Android audio-share callback. Update android-audio-share for the generated MainActivity before building.",
    );
  }
  return contents.replace(onCreate, (original) =>
    [
      "  // " + marker,
      "  override fun onNewIntent(intent: android.content.Intent) {",
      "    if (intent.action == android.content.Intent.ACTION_SEND) {",
      "      setIntent(intent)",
      "    }",
      "    super.onNewIntent(intent)",
      "  }",
      "",
      original,
    ].join("\n"),
  );
}

module.exports = (config) => {
  config = withAndroidManifest(config, (result) => {
    addAudioFilter(
      AndroidConfig.Manifest.getMainActivityOrThrow(result.modResults),
    );
    return result;
  });
  return withMainActivity(config, (result) => {
    const { contents, language } = result.modResults;
    result.modResults.contents = retainShareIntent(contents, language);
    return result;
  });
};

module.exports.addAudioFilter = addAudioFilter;
module.exports.retainShareIntent = retainShareIntent;
