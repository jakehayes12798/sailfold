import { createRequire } from "node:module";
import { readFileSync } from "node:fs";

const root = new URL("../../mobile/", import.meta.url);
const fromMobile = createRequire(new URL("package.json", root));
const React = fromMobile("react");
const ts = fromMobile("typescript");
const renderer = fromMobile("react-test-renderer");
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
export const { act } = React;

// Load a mobile module with substitutes for the native bridge.
export function mobileModule(file, dependencies = {}) {
  const source = readFileSync(new URL("src/" + file, root), "utf8");
  const { outputText } = ts.transpileModule(source, {
    compilerOptions: {
      module: ts.ModuleKind.CommonJS,
      target: ts.ScriptTarget.ES2022,
      jsx: ts.JsxEmit.ReactJSX,
      esModuleInterop: true,
    },
  });
  const exports = {};
  const modules = {
    "./ui": {
      Action: "Action", Label: "Label", Card: "Card", Field: "Field",
      DecisionModal: "DecisionModal", Waiting: "Waiting", usePalette: () => ({}),
    },
    "react-native": { Text: "Text", View: "View" },
    "./Results": { Results: "Results" },
    "./Capture": { Capture: "Capture" },
    "./RecordPhotos": { RecordPhotos: "RecordPhotos" },
    "./PeoplePhotos": { PeoplePhotos: "PeoplePhotos" },
    "./ProfilePhoto": { ProfilePhoto: "ProfilePhoto", loadProfilePhoto: async () => undefined },
    "./PictureCard": { PictureCard: "PictureCard" },
    "./FeatureCard": { FeatureCard: "FeatureCard" },
    "./Mark": { Mark: "Mark", Lockup: "Lockup" },
    "./ServerAddressForm": { ServerAddressForm: "ServerAddressForm" },
    // What native.ts needs to keep and switch the server address.
    "expo-file-system": { Paths: {}, File: class { exists = false; } },
    "./push": { pushDevice: null },
    "./pushState": { disablePush: async () => {} },
    "./AppEvents": { AppEvents: "AppEvents" },
    "./AppEventSetup": { AppEventSetup: "AppEventSetup" },
    "./icons": Object.fromEntries(
      ["Activity", "CircleAlert", "CircleCheck", "Heart", "House", "LayoutGrid", "MessageCircle", "PawPrint", "Users", "Wallet"]
        .map((name) => [name, name]),
    ),
    ...dependencies,
  };
  const load = (id) =>
    Object.hasOwn(modules, id)
      ? modules[id]
      : fromMobile(id.startsWith(".") ? "./src/" + id.slice(2) + ".ts" : id);
  new Function("require", "exports", outputText)(load, exports);
  return exports;
}

// Mount the real screen with host components in place of the native bridge.
export function screen(name, dependencies = {}) {
  return mobileModule(name + ".tsx", dependencies)[name];
}
export async function mount(Component, props) {
  let tree;
  await act(async () => {
    tree = renderer.create(React.createElement(Component, props));
  });
  return {
    find: (type) => tree.root.findAllByType(type).map((node) => node.props),
    press: async (title) =>
      act(async () => {
        await tree.root
          .find((node) => node.type === "Action" && node.props.title === title)
          .props.onPress();
      }),
    update: (next) =>
      act(() => tree.update(React.createElement(Component, next))),
    close: () => act(() => tree.unmount()),
  };
}

export function trackResults(mounted) {
  return function Results(props) {
    React.useEffect(() => {
      mounted();
    }, []);
    return React.createElement("Results", props);
  };
}
