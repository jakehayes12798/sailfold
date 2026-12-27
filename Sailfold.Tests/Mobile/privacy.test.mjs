import { test } from "node:test";
import assert from "node:assert/strict";
import { createCapturePreference, enforcePrivacy } from "../../mobile/src/privacy.ts";
test("capture and switcher failures block the session with distinct safe diagnostics", async () => {
  const ok = async () => {};
  const fail = async () => {
    throw Object.assign(Error("private details"), { code: "ERR_NATIVE" });
  };
  const logs = [];
  const report = (...args) => logs.push(args);
  assert.equal(await enforcePrivacy({ capture: ok }), "ready");
  assert.equal(await enforcePrivacy({ capture: ok, switcher: ok }), "ready");
  assert.equal(
    await enforcePrivacy({ capture: fail, switcher: fail }, report),
    "blocked",
  );
  assert.equal(
    await enforcePrivacy({ capture: ok, switcher: fail }, report),
    "blocked",
  );
  assert.deepEqual(logs, [
    ["capture", "ERR_NATIVE"],
    ["switcher", "ERR_NATIVE"],
  ]);
});

test("screenshots default to protected and opt-in protects Recents before releasing capture", async () => {
  const calls = [];
  const setAllowed = createCapturePreference({
    capture: async () => calls.push("block"),
    prepareCapture: async () => calls.push("protect preview"),
    allowCapture: async () => calls.push("allow"),
  });
  assert.deepEqual(await setAllowed(false), { allowed: false, safe: true });
  assert.deepEqual(calls, []);
  assert.deepEqual(await setAllowed(true), { allowed: true, safe: true });
  assert.deepEqual(calls, ["protect preview", "allow"]);
  assert.deepEqual(await setAllowed(false), { allowed: false, safe: true });
  assert.deepEqual(calls, ["protect preview", "allow", "block"]);
});

test("failure to protect Recents leaves capture blocked", async () => {
  let allowed = 0;
  const errors = [];
  const setAllowed = createCapturePreference({
    capture: async () => {},
    prepareCapture: async () => { throw Error("example preview failure"); },
    allowCapture: async () => { allowed++; },
  }, (stage) => errors.push(stage));
  const result = await setAllowed(true);
  assert.equal(allowed, 0);
  assert.equal(result.allowed, false);
  assert.equal(result.safe, true);
  assert.match(result.error, /app-switcher/);
  assert.deepEqual(errors, ["capture-preview-protection"]);
});

test("a queued background reset runs after an in-flight opt-in", async () => {
  const release = Promise.withResolvers();
  const calls = [];
  const setAllowed = createCapturePreference({
    capture: async () => calls.push("block"),
    prepareCapture: async () => calls.push("protect preview"),
    allowCapture: async () => {
      await release.promise;
      calls.push("allow");
    },
  });
  const enable = setAllowed(true);
  const disable = setAllowed(false);
  release.resolve();
  await enable;
  assert.deepEqual(await disable, { allowed: false, safe: true });
  assert.deepEqual(calls, ["protect preview", "allow", "block"]);
});

test("failed native release recovers protection or reports that content must be hidden", async () => {
  const reports = [];
  let restoreFails = false;
  const setAllowed = createCapturePreference({
    capture: async () => { if (restoreFails) throw Error("example restore failure"); },
    prepareCapture: async () => {},
    allowCapture: async () => { throw Error("example release failure"); },
  }, (stage) => reports.push(stage));
  assert.equal((await setAllowed(true)).safe, true);
  restoreFails = true;
  assert.equal((await setAllowed(true)).safe, false);
  assert.deepEqual(reports, ["allow-capture", "allow-capture", "restore-capture"]);
});
