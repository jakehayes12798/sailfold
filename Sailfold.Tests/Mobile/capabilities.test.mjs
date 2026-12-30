import { test } from "node:test";
import assert from "node:assert/strict";
import {
  inspectCapabilities,
  describe,
} from "../../mobile/src/deviceStatus.ts";
import { act, mount, screen } from "./screen.mjs";

test("permission changes reflect OS state without implying collection or push registration", () => {
  const [available, allowed, push] = describe({
    health: "available",
    notifications: true,
  });
  assert.match(available, /available on this phone/);
  assert.match(allowed, /No app activity/);
  assert.match(push, /notifications are allowed/);
  const [missing, usage, notifications] = describe({
    health: "update",
    notifications: false,
  });
  assert.match(missing, /update/);
  assert.match(usage, /unless you turn on Usage Access and sync/);
  assert.match(notifications, /notifications are off/);
  assert.doesNotMatch(notifications, /Settings|turn on|enable/i);
  assert.match(describe({ health: "unavailable" })[0], /unavailable/);
});
test("a missing adapter and a failed inspection have distinct privacy-safe recovery paths", async () => {
  const logs = [];
  const report = (...entry) => logs.push(entry);
  assert.match(
    (await inspectCapabilities(null, report))[0],
    /missing.*Install/,
  );
  const failure = await inspectCapabilities(
    {
      async inspect() {
        throw Object.assign(Error("private"), { code: "ERR_CONTEXT_LOST" });
      },
    },
    report,
  );
  assert.match(failure[0], /ERR_CONTEXT_LOST.*device log/);
  assert.deepEqual(logs, [["capability-inspection", "ERR_CONTEXT_LOST"]]);
  assert.doesNotMatch(JSON.stringify(failure), /private/);
});

test("the permission button shows that it is working only for a check the member asked for", async () => {
  const checks = [];
  const Capabilities = screen(
    "Capabilities.android",
    {
      expo: {
        requireOptionalNativeModule: () => ({
          inspect: () => {
            const check = Promise.withResolvers();
            checks.push(check);
            return check.promise;
          },
        }),
      },
      "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
    },
    "Capabilities",
  );
  const view = await mount(Capabilities, {});
  const button = () => view.find("Action")[0];
  const answer = () =>
    act(async () => checks.at(-1).resolve({ health: "available", notifications: true }));
  try {
    assert.equal(button().disabled, true);
    assert.equal(button().busy, false);
    await answer();
    await view.press("Check phone permissions again");
    assert.equal(button().busy, "Checking…");
    await answer();
    assert.equal(button().busy, false);
  } finally {
    await view.close();
  }
});
