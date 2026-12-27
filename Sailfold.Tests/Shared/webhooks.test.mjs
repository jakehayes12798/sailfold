import assert from "node:assert/strict";
import { test } from "node:test";
import { appEvents, webhookIssued, webhookSetup } from "../../packages/shared/src/webhooks.ts";

test("app events keep only web links and skip rows that cannot be shown", () => {
  const events = appEvents({
    events: [
      { id: "1", type: "media.added", title: "Added: Sample Film", url: "https://apps.example.test/1", receivedAt: "2026-01-31T00:00:00Z" },
      { id: "2", type: "system.alert", title: "Alert", url: "javascript:alert(1)" },
      { id: "3", type: "system.alert" },
    ],
  });
  assert.deepEqual(events.map((event) => [event.id, event.url]), [["1", "https://apps.example.test/1"], ["2", ""]]);
});

test("unsupported setup and issue answers are refused with a next step", () => {
  assert.throws(() => webhookSetup({}), /unsupported webhook information/);
  assert.throws(() => webhookIssued({ address: "https://gateway.example.test/x" }), /unsupported webhook information/);
  assert.equal(webhookIssued({ address: "a", secretHeader: "b", signingSecret: null }).signingSecret, "");
});
