import test from "node:test";
import assert from "node:assert/strict";
import {
  capabilities,
  capability,
  capabilityMatrix,
  offered,
  platforms,
  requireSupported,
  UnsupportedCapabilityError,
} from "../../packages/shared/src/capabilities.ts";
import { GatewayError, message } from "../../packages/shared/src/errors.ts";

const everything = { has: () => true };
const nothing = { has: () => false };

test("every capability is unique and states support for each platform", () => {
  assert.equal(new Set(capabilities.map((entry) => entry.id)).size, capabilities.length);
  for (const entry of capabilities) {
    assert.deepEqual(Object.keys(entry.support).sort(), [...platforms].sort(), entry.id);
    for (const support of Object.values(entry.support)) {
      assert.ok(["available", "planned", "unavailable"].includes(support.status), entry.id);
      if (support.status !== "available") assert.ok(support.reason.trim(), entry.id);
      if (support.status === "planned") assert.ok(Number.isInteger(support.issue), entry.id);
    }
  }
});

test("an unsupported capability fails naming the platform and the reason", () => {
  assert.throws(
    () => requireSupported("push-notifications", "ios"),
    (error) => {
      assert.ok(error instanceof UnsupportedCapabilityError && error instanceof GatewayError);
      assert.match(message(error), /Phone push notifications is not available on iOS\. Apple push/);
      return true;
    },
  );
  assert.throws(() => requireSupported("home-preferences", "web"), /web app\..*tracked in issue 121/);
  assert.throws(() => capability("no-such-thing"), /no capability named no-such-thing/);
  assert.equal(requireSupported("push-notifications", "android").id, "push-notifications");
});

test("filtering offers only what the platform supports and the Gateway listed", () => {
  const ids = (platform, gateway) => offered(platform, gateway).map((entry) => entry.id);
  assert.deepEqual(
    ids("ios", { has: (tool) => tool === "list_pets" }).filter((id) => capability(id).tools.length),
    ["pets"],
  );
  assert.ok(ids("android", nothing).every((id) => capability(id).tools.length === 0));
  assert.ok(!ids("ios", everything).includes("push-notifications"));
  assert.ok(ids("android", everything).includes("push-notifications"));
  // The web offers only its built screens, however much the Gateway lists.
  assert.deepEqual(ids("web", everything), [
    "health-reminders",
    "health-records",
    "finance-accounts",
    "pet-care-due",
    "pets",
    "pet-record",
    "profile-photos",
    "profile-photo-editing",
    "record-media",
    "record-media-upload",
    "health-visibility",
    "finance-visibility",
    "health-sharing",
    "health-access-log",
    "guided-questions",
    "local-chat",
    "activity-feed",
    "app-events",
    "services-launcher",
    "approvals",
    "reminder-monitor",
    "bank-connections",
    "portal-connections",
    "credit-report-import",
    "browser-notifications",
    "call-recording-playback",
    "data-explorer",
  ]);
  // Neither the chat nor the explorer is a Gateway tool; the web app asks the Gateway whether the household turned chat
  // on, and whether this member is a named administrator.
  assert.deepEqual(ids("web", nothing), ["guided-questions", "local-chat", "data-explorer"]);
});

test("the matrix marks a difference the owner has not reviewed", () => {
  const row = (title) => capabilityMatrix().split("\n").find((line) => line.startsWith("| " + title + " |"));
  assert.match(row("Sync Android app usage"), /Needs owner review\. \|$/);
  assert.doesNotMatch(row("Sync Health Connect summaries"), /Needs owner review/);
});

test("a capability needs all of its tools", () => {
  const partial = { has: (tool) => tool === "get_mobile_authority" };
  assert.ok(!offered("android", partial).some((entry) => entry.id === "reminder-monitor"));
});
