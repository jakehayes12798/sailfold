import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";
import { mount, screen } from "./screen.mjs";

const require = createRequire(new URL("../../mobile/package.json", import.meta.url));
const { createElement, Fragment } = require("react");
const currentId = "10000000-0000-4000-8000-000000000001";

test("the current device needs exact server confirmation before local sign-out", async () => {
  const requests = [];
  const revocations = [];
  let matching = false;
  const data = [{ id: currentId, label: "Synthetic Android", current: true }];
  const Devices = screen("Devices", {
    "./Results": {
      Results: ({ project }) => createElement(Fragment, null, project(data)[0].action),
    },
  });
  const view = await mount(Devices, {
    gateway: {
      has: (tool) => tool === "revoke_mobile_device",
      async call(tool, args) {
        requests.push([tool, args]);
        return { id: matching ? currentId : "different-session" };
      },
    },
    signOut: (revoke) => { revocations.push(revoke); },
  });
  try {
    await view.press("Sign out this device");
    assert.deepEqual(requests, []);
    await view.press("Cancel");
    assert.deepEqual(requests, []);
    await view.press("Sign out this device");
    await view.press("Confirm sign-out");
    assert.equal(revocations.length, 1);
    assert.deepEqual(requests, [], "the app runs the revocation behind its sign-out screen");
    await assert.rejects(revocations[0](), /didn’t confirm this session/);
    matching = true;
    await revocations[0]();
    assert.deepEqual(requests, [
      ["revoke_mobile_device", { id: currentId }],
      ["revoke_mobile_device", { id: currentId }],
    ]);
  } finally {
    await view.close();
  }
});
