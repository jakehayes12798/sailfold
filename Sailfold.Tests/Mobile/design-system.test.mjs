// The parts of docs/design/web-design-system.md that the phone app draws itself (Issue #293).
import assert from "node:assert/strict";
import { test } from "node:test";
import { createRequire } from "node:module";
import { act, mobileModule, mount, screen } from "./screen.mjs";

const palette = {
  accent: "accent", onAccent: "onAccent", attention: "attention", attentionSoft: "attentionSoft",
  muted: "muted", sunk: "sunk", control: "control",
};
const flat = (style) => Object.assign({}, ...[style].flat(Infinity).filter(Boolean));

test("a working button shows a spinner and its words, takes no press and keeps its look", async () => {
  const { Action } = mobileModule("ui.tsx", {
    "react-native": {
      AccessibilityInfo: {}, ActivityIndicator: "ActivityIndicator", Modal: "Modal", Pressable: "Pressable",
      ScrollView: "ScrollView", Text: "Text", TextInput: "TextInput", View: "View", useColorScheme: () => "light",
    },
    "./workspaceState": { useScreenSession: () => ({ ready: true }) },
  });
  const props = { title: "Confirm", primary: true, disabled: true, onPress() {} };
  const view = await mount(Action, { ...props, busy: "Saving…" });
  try {
    const [button] = view.find("Pressable");
    assert.equal(view.find("ActivityIndicator").length, 1);
    assert.equal(view.find("Text")[0].children, "Saving…");
    assert.equal(button.disabled, true);
    assert.equal(button.accessibilityState.busy, true);
    assert.equal(button.accessibilityLabel, "Confirm, Saving…");
    assert.equal(button.style({ pressed: false }).borderStyle, "solid");

    await view.update({ ...props, busy: false });
    assert.equal(view.find("ActivityIndicator").length, 0);
    assert.equal(view.find("Text")[0].children, "Confirm");
    assert.equal(view.find("Pressable")[0].style({ pressed: false }).borderStyle, "dashed");
  } finally {
    await view.close();
  }
});

test("each due row on the sail header has a toned chip with an icon and words", async () => {
  const { Sail } = mobileModule("Sail.tsx", {
    "react-native-svg": { default: "Svg", Path: "Path", __esModule: true },
    "./ui": { usePalette: () => palette },
  });
  const need = (key, who, daysOverdue) => ({ key, who, daysOverdue, item: key, dueOn: "2027-01-05" });
  const view = await mount(Sail, {
    title: "Pets",
    needs: [need("late", "Pixel", 3), need("today", "", 0), need("ahead", "", -4)],
  });
  try {
    const icons = ["CircleAlert", "Clock", "Calendar"].map((name) => view.find(name));
    assert.deepEqual(icons.map((found) => found.map((icon) => icon.color)), [["attention"], ["attention"], ["muted"]]);
    const chips = view.find("View").map((node) => flat(node.style)).filter((style) => style.borderRadius === 999);
    assert.deepEqual(chips.map((style) => style.backgroundColor), ["attentionSoft", "attentionSoft", "sunk"]);
    const words = view.find("Text").map((node) => [node.children].flat().join(""));
    for (const said of ["Overdue by 3 days", "Due today", "Due Tuesday, January 5", "Pixel · due Tuesday, January 5"])
      assert.ok(words.includes(said), said + " is missing from " + words.join(" | "));
  } finally {
    await view.close();
  }
});

test("Settings has a sail header, and only the choice being saved shows as working", async () => {
  const Settings = screen("Settings", { "react-native": { ScrollView: "ScrollView" } });
  const props = { appearance: "system", busy: false, error: "", chooseAppearance: async () => {} };
  const view = await mount(Settings, props);
  try {
    assert.equal(view.find("Sail")[0].title, "Settings");
    await act(async () => view.press("Dark"));
    await view.update({ ...props, busy: true });
    assert.deepEqual(view.find("Action").filter((action) => action.busy).map((action) => action.title), ["Dark"]);
  } finally {
    await view.close();
  }
});

test("a working button keeps the row it names in its accessibility label", async () => {
  const Action = mobileModule("ui.tsx", {
    "react-native": { Pressable: "Pressable", Text: "Text", ActivityIndicator: "ActivityIndicator", useColorScheme: () => "light" },
    "./workspaceState": { useScreenSession: () => ({}) },
  }).Action;
  const view = await mount(Action, { title: "Mark read", accessibilityLabel: "Mark Synthetic as read", busy: "Marking as read…", onPress() {} });
  try {
    assert.equal(view.find("Pressable")[0].accessibilityLabel, "Mark Synthetic as read, Marking as read…");
  } finally {
    await view.close();
  }
});

test("confirming a reminder pause marks only the confirmation button as working", async () => {
  const React = createRequire(new URL("../../mobile/package.json", import.meta.url))("react");
  let finish;
  const receipt = new Promise((resolve) => { finish = resolve; });
  const Authority = screen("Authority", {
    "./Results": { Results: ({ project }) => React.createElement("View", null, project({})[0].action) },
    "@sailfold/shared/monitor": {
      authority: () => ({ state: "active", choices: ["pause"], version: "synthetic-version", history: [] }),
      preparePause: async () => ({ effect: "Pause synthetic reminders." }),
      confirmPause: () => receipt,
      label: (operation) => operation === "pause" ? "Pause reminders" : operation,
    },
  });
  const view = await mount(Authority, { gateway: { has: () => true } });
  try {
    await view.press("Pause reminders");
    const confirm = view.find("Action").find(({ title }) => title === "Confirm pause");
    let confirmation;
    await act(() => { confirmation = confirm.onPress(); });
    const working = view.find("Action").filter(({ busy }) => busy);
    assert.deepEqual(working.map(({ title }) => title), ["Confirm pause"]);
    await act(async () => {
      finish({ applied: true, message: "Paused." });
      await confirmation;
    });
  } finally {
    await view.close();
  }
});
