import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";
import { act, mount, mobileModule, screen } from "./screen.mjs";

const require = createRequire(new URL("../../mobile/package.json", import.meta.url));
const { createElement, Fragment } = require("react");

function sharedUi(ready, focused) {
  return mobileModule("ui.tsx", {
    "react-native": {
      AccessibilityInfo: { sendAccessibilityEvent: (_, event) => focused.push(event) },
      Modal: "Modal",
      Pressable: "Pressable",
      ScrollView: "ScrollView",
      Text: "Text",
      TextInput: "TextInput",
      View: "View",
      useColorScheme: () => "light",
    },
    "./workspaceState": { useScreenSession: () => ({ ready: ready(), revision: 0 }) },
  });
}

test("a decision modal hides with its screen and back closes it only when idle", async () => {
  let ready = true;
  let dismissed = 0;
  const { DecisionModal } = sharedUi(() => ready, []);
  const props = { title: "Confirm", dismiss: () => dismissed++, children: null };
  const view = await mount(DecisionModal, props);
  try {
    assert.equal(view.find("Modal")[0].visible, true);
    view.find("Modal")[0].onRequestClose();
    assert.equal(dismissed, 1);
    await view.update({ ...props, busy: true });
    view.find("Modal")[0].onRequestClose();
    assert.equal(dismissed, 1, "back does nothing while a request is in progress");
    ready = false;
    await view.update({ ...props });
    assert.equal(view.find("Modal")[0].visible, false, "hidden screens show no modal");
  } finally {
    await view.close();
  }
});

test("a proposed schedule opens once, closes without a change and can be reopened", async () => {
  const calls = [];
  const version = "20000000-0000-4000-8000-000000000001";
  const record = {
    state: "pending",
    scope: "My Health reminders",
    trigger: "Synthetic trigger.",
    version,
    intervalDays: 1,
    expiresAt: "2099-01-01T00:00:00Z",
    history: [],
  };
  const Authority = screen("Authority", {
    "./Results": {
      Results: ({ project }) => createElement(Fragment, null, project(record)[0].action),
    },
  });
  const props = {
    gateway: {
      has: (tool) => ["get_mobile_authority", "change_mobile_monitor"].includes(tool),
      call: async (tool) => calls.push(tool),
    },
  };
  const titles = (view) => view.find("Action").map((action) => action.title);
  const view = await mount(Authority, props);
  try {
    assert.equal(view.find("DecisionModal").length, 1);
    assert.ok(titles(view).includes("Approve this schedule"));
    await view.press("Not now");
    assert.deepEqual(calls, []);
    assert.equal(view.find("DecisionModal").length, 0);
    assert.ok(!titles(view).includes("Approve this schedule"), "no inline copy of the buttons");
    assert.equal(view.find("Waiting").length, 1);
    await act(async () => view.find("Waiting")[0].review());
    assert.equal(view.find("DecisionModal").length, 1);
    await act(async () => view.find("DecisionModal")[0].dismiss());
  } finally {
    await view.close();
  }
  const later = await mount(Authority, props);
  try {
    assert.equal(later.find("DecisionModal").length, 0, "a dismissed proposal stays closed");
    assert.equal(later.find("Waiting").length, 1);
    assert.deepEqual(calls, []);
  } finally {
    await later.close();
  }
});
