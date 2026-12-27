import assert from "node:assert/strict";
import { test } from "node:test";
import { RequestOutcomeUnknown } from "../../mobile/src/gateway.ts";
import { deliverUsage, queuedUsage, syncUsage, usageBatch } from "../../mobile/src/usageSync.ts";
import { mobileModule, mount } from "./screen.mjs";

const report = (collectedAt, dates = ["2030-01-01"], extra = {}) => ({
  sourceSystem: "android_usage_stats",
  collectorVersion: "mobile-usage-1",
  deviceId: "11111111-1111-4111-8111-111111111111",
  usageAccess: "granted",
  collectedAt,
  timeZone: "Etc/UTC",
  days: dates.map((date) => ({
    date,
    start: date + "T00:00:00+00:00",
    end: date + "T23:00:00+00:00",
    complete: true,
    totalSeconds: 60,
    apps: [{ package: "example.synthetic.app", seconds: 60, label: "Synthetic app" }],
  })),
  ...extra,
});

function phone(reports, saved = new Map()) {
  return {
    saved,
    async collectUsage() { return reports.shift(); },
    async loadUsageQueue(account) { return saved.get(account) ?? null; },
    async saveUsageQueue(account, value) { value === null ? saved.delete(account) : saved.set(account, value); },
  };
}

function server() {
  const sent = [];
  const state = { sent, offline: false };
  state.importAppUsage = async (batch, guard) => {
    await guard();
    if (state.offline) throw new RequestOutcomeUnknown("Synthetic network loss.");
    sent.push(batch);
    return { added: batch.days.length, updated: 0, skipped: 0, rejected: 0 };
  };
  return state;
}

test("an offline sync is saved and replayed identically after a restart", async () => {
  const bridge = phone([report("2030-01-02T01:00:00+00:00")]);
  const gateway = server();
  gateway.offline = true;
  await assert.rejects(syncUsage(gateway, bridge, "a", () => true), /network loss/);
  assert.equal(await queuedUsage(bridge, "a"), 1);
  assert.equal(await queuedUsage(bridge, "b"), 0, "another account sees nothing");

  const restarted = phone([], bridge.saved);
  gateway.offline = false;
  assert.match(await deliverUsage(gateway, restarted, "a", () => true), /finished/);
  assert.deepEqual(gateway.sent, [usageBatch(report("2030-01-02T01:00:00+00:00"))]);
  assert.equal(restarted.saved.size, 0);
});

test("a newer report replaces a queued one it covers, and keeps one holding older days", async () => {
  const bridge = phone([
    report("2030-01-02T01:00:00+00:00", ["2030-01-01"]),
    report("2030-01-02T02:00:00+00:00", ["2030-01-01"]),
    report("2030-01-09T01:00:00+00:00", ["2030-01-08"]),
  ]);
  const gateway = server();
  gateway.offline = true;
  for (let i = 0; i < 3; i++) await assert.rejects(syncUsage(gateway, bridge, "a", () => true));
  assert.equal(await queuedUsage(bridge, "a"), 2);
  gateway.offline = false;
  await deliverUsage(gateway, bridge, "a", () => true);
  assert.deepEqual(gateway.sent.map((batch) => batch.collectedAt), ["2030-01-02T02:00:00+00:00", "2030-01-09T01:00:00+00:00"]);
});

test("a revoked report says so, and a damaged report or receipt is refused", async () => {
  const gateway = server();
  const revoked = report("2030-01-02T01:00:00+00:00", [], { usageAccess: "revoked" });
  assert.match(await syncUsage(gateway, phone([revoked]), "a", () => true), /Usage Access is off/);
  assert.equal(gateway.sent[0].usageAccess, "revoked");

  assert.throws(() => usageBatch(report("2030-01-02T01:00:00+00:00", ["2030-01-01"], { usageAccess: "revoked" })), /invalid/);
  const bad = report("2030-01-02T01:00:00+00:00");
  bad.days[0].apps[0].seconds = 61;
  assert.throws(() => usageBatch(bad), /invalid/);

  const bridge = phone([report("2030-01-02T01:00:00+00:00")]);
  const short = { async importAppUsage() { return { added: 0, updated: 0, skipped: 0, rejected: 0 }; } };
  await assert.rejects(syncUsage(short, bridge, "a", () => true), /incomplete app usage sync receipt/);
  assert.equal(await queuedUsage(bridge, "a"), 1);
});

test("the card shows permission required until Usage Access is on, then syncs", async () => {
  let granted = false;
  let opened = 0;
  const gateway = server();
  const bridge = {
    ...phone([report("2030-01-02T01:00:00+00:00")]),
    async inspectUsage() { return { granted, registered: false }; },
    async openUsageAccess() { opened++; },
  };
  const { AppUsage } = mobileModule("AppUsage.android.tsx", {
    expo: { requireOptionalNativeModule: () => bridge },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
  });
  const view = await mount(AppUsage, { gateway: { ...gateway, origin: "https://home.example.invalid" }, member: "a" });
  assert.ok(view.find("Label").some((label) => String(label.children).includes("Permission required")));
  assert.ok(!view.find("Action").some((action) => action.title === "Sync app usage"));
  await view.press("Open Usage Access settings");
  assert.equal(opened, 1);
  granted = true;
  await view.press("Check again");
  await view.press("Sync app usage");
  assert.equal(gateway.sent.length, 1);
  view.close();
});
