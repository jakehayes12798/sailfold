import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount } from "./screen.mjs";

test("screenshot opt-in survives reopening and remains scoped to the same account", async () => {
  const saved = new Map();
  let blockCount = 0;
  let setting;
  const { useCaptureSettings } = mobileModule("captureSettings.ts", {
    "./preferences": {
      loadCaptureAllowed: async (member) => saved.get(member) === true,
      storeCaptureAllowed: async (member, allowed) => saved.set(member, allowed),
    },
  });
  function Probe({ member }) {
    setting = useCaptureSettings(member, async () => { blockCount++; });
    return null;
  }

  let view = await mount(Probe, { member: "fixture-a" });
  assert.equal(setting.allowed, false);
  await act(() => setting.change(true));
  assert.equal(setting.allowed, true);
  await view.close();

  view = await mount(Probe, { member: "fixture-a" });
  try {
    assert.equal(setting.allowed, true);
    await view.update({ member: "fixture-b" });
    assert.equal(setting.allowed, false);
    await view.update({ member: "fixture-a" });
    assert.equal(setting.allowed, true);
    await act(() => setting.change(false));
    assert.equal(blockCount, 1);
    assert.equal(saved.get("fixture-a"), false);
    assert.equal(setting.remembered, false);
  } finally {
    await view.close();
  }
});

test("a failed opt-out write keeps capture blocked and offers a retry", async () => {
  let stored = true;
  let canSave = false;
  let blocked = false;
  let setting;
  const { useCaptureSettings } = mobileModule("captureSettings.ts", {
    "./preferences": {
      loadCaptureAllowed: async () => stored,
      storeCaptureAllowed: async (_, allowed) => {
        assert.equal(blocked, true);
        if (!canSave) throw Error("synthetic device write failure");
        stored = allowed;
      },
    },
  });
  function Probe() {
    setting = useCaptureSettings("fixture-member", async () => { blocked = true; });
    return null;
  }
  const view = await mount(Probe, {});
  try {
    await act(() => setting.change(false));
    assert.equal(setting.allowed, false);
    assert.equal(setting.remembered, true);
    assert.match(setting.error, /couldn’t save/);
    canSave = true;
    await act(() => setting.change(false));
    assert.equal(stored, false);
    assert.equal(setting.remembered, false);
    assert.equal(setting.error, "");
  } finally {
    await view.close();
  }
});
