const { withMainActivity } = require("expo/config-plugins");

const secureWindow =
  "window.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)";
const firstReactMount = /^([\t ]*)super\.onCreate\(null\)[\t ]*$/m;

function protectActivity(contents, language) {
  if (language !== "kt" || !firstReactMount.test(contents)) {
    throw new Error(
      "Could not protect the generated Android activity. Update secure-android-window for the Expo MainActivity template before building.",
    );
  }
  if (contents.includes(secureWindow)) return contents;
  // A new Activity has a new Window, while Expo's capture keys can outlive it.
  return contents.replace(
    firstReactMount,
    (original, indent) => indent + secureWindow + "\n" + original,
  );
}

module.exports = (config) =>
  withMainActivity(config, (result) => {
    const { contents, language } = result.modResults;
    result.modResults.contents = protectActivity(contents, language);
    return result;
  });

module.exports.protectActivity = protectActivity;
