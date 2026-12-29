import { createRequire } from "node:module";
import { readFileSync } from "node:fs";

const root = new URL("../../mobile/", import.meta.url);
const fromMobile = createRequire(new URL("package.json", root));
const React = fromMobile("react");
const { transformSync } = fromMobile("esbuild");
const renderer = fromMobile("react-test-renderer");
globalThis.IS_REACT_ACT_ENVIRONMENT = true;
export const { act } = React;

// TypeScript 7 has no JavaScript compiler API, so esbuild turns the app's TypeScript into CommonJS for these tests.
export function commonJs(source, require) {
  const { code } = transformSync(source, {
    loader: "tsx",
    format: "cjs",
    target: "es2022",
    jsx: "automatic",
  });
  const module = { exports: {} };
  new Function("require", "module", "exports", code)(require, module, module.exports);
  return module.exports;
}

// Load a mobile module with substitutes for the native bridge.
export function mobileModule(file, dependencies = {}) {
  const source = readFileSync(new URL("src/" + file, root), "utf8");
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
    "./Sail": { Sail: "Sail" },
    "./Health": { Health: "Health" },
    "./Pets": { Pets: "Pets", PetPage: "PetPage" },
    "./Mark": { Mark: "Mark", Lockup: "Lockup" },
    "./ServerAddressForm": { ServerAddressForm: "ServerAddressForm" },
    // What native.ts needs to keep and switch the server address.
    "expo-file-system": { Paths: {}, File: class { exists = false; } },
    "./push": { pushDevice: null },
    "./recordingShares": { recordingShares: undefined },
    "./pushState": { disablePush: async () => {}, retryWithdrawal: async () => {} },
    "./AppEvents": { AppEvents: "AppEvents" },
    "./AppEventSetup": { AppEventSetup: "AppEventSetup" },
    "./HealthDisconnect": { HealthDisconnect: "HealthDisconnect" },
    "./icons": Object.fromEntries(
      ["Activity", "Calendar", "CircleAlert", "CircleCheck", "Clock", "Heart", "House", "LayoutGrid", "MessageCircle", "PawPrint", "Users", "Wallet"]
        .map((name) => [name, name]),
    ),
    ...dependencies,
  };
  const load = (id) =>
    Object.hasOwn(modules, id)
      ? modules[id]
      : fromMobile(id.startsWith(".") ? "./src/" + id.slice(2) + ".ts" : id);
  return commonJs(source, load);
}

// Mount the real screen with host components in place of the native bridge.
export function screen(name, dependencies = {}, component = name) {
  return mobileModule(name + ".tsx", dependencies)[component];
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

/**
 * App.tsx with a synthetic phone around it, so a new App import needs one stub here.
 * `onAppState` receives the AppState listener, and `modules` adds or replaces substitutes.
 */
export function appModule({
  client,
  server,
  platform = "ios",
  network = () => ({ isConnected: true }),
  onAppState = () => {},
  modules = {},
}) {
  return mobileModule("App.tsx", {
    "react-native": {
      Platform: { OS: platform },
      AppState: {
        currentState: "active",
        addEventListener: (_, listen) => {
          onAppState(listen);
          return { remove: () => onAppState(undefined) };
        },
      },
      useColorScheme: () => "light",
      ActivityIndicator: "ActivityIndicator",
      Image: "Image",
      ScrollView: "ScrollView",
      StatusBar: "StatusBar",
      View: "View",
      Text: "Text",
    },
    "expo-network": { useNetworkState: network },
    "react-native-safe-area-context": { SafeAreaProvider: "Provider", SafeAreaView: "SafeAreaView" },
    "./protection": { protect() {} },
    "./privacy": {
      enforcePrivacy: async () => "ready",
      createCapturePreference: () => async (allowed) => ({ allowed, safe: true }),
    },
    "./native": { client, server },
    "./Workspace": { Workspace: "Workspace" },
    "./SigningOut": { SigningOut: "SigningOut" },
    "./RecordingInbox": { RecordingInbox: () => null },
    "./captureSettings": {
      useCaptureSettings: () => ({
        allowed: false, remembered: false, busy: false, error: "", change: async () => {},
      }),
    },
    "./preferences": { loadAppearance: async () => "system", storeAppearance: async () => {} },
    ...modules,
  }).default;
}

/** Mounts a fresh `appModule`. */
export const mountApp = (overrides) => mount(appModule(overrides), {});
