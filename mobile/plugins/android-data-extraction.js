const fs = require("node:fs");
const path = require("node:path");
const { withAndroidManifest, withDangerousMod } = require("expo/config-plugins");

const name = "sailfold_data_extraction_rules";
const domains = [
  "root",
  "file",
  "database",
  "sharedpref",
  "external",
  "device_root",
  "device_file",
  "device_database",
  "device_sharedpref",
];
const excluded = domains
  .map((domain) => `    <exclude domain="${domain}" path="." />`)
  .join("\n");
// android:allowBackup="false" does not stop device-to-device transfer on every phone maker's devices.
const rules = `<?xml version="1.0" encoding="utf-8"?>
<data-extraction-rules>
  <cloud-backup>
${excluded}
  </cloud-backup>
  <device-transfer>
${excluded}
  </device-transfer>
</data-extraction-rules>
`;

function referenceRules(manifest) {
  const application = manifest.manifest.application?.[0];
  if (!application)
    throw new Error(
      "The generated AndroidManifest.xml has no <application> element. Update android-data-extraction for the Expo manifest template before building.",
    );
  application.$["android:dataExtractionRules"] = "@xml/" + name;
  return manifest;
}

module.exports = (config) =>
  withDangerousMod(
    withAndroidManifest(config, (result) => {
      result.modResults = referenceRules(result.modResults);
      return result;
    }),
    [
      "android",
      async (result) => {
        const directory = path.join(
          result.modRequest.platformProjectRoot,
          "app/src/main/res/xml",
        );
        await fs.promises.mkdir(directory, { recursive: true });
        await fs.promises.writeFile(path.join(directory, name + ".xml"), rules);
        return result;
      },
    ],
  );

module.exports.rules = rules;
module.exports.referenceRules = referenceRules;
