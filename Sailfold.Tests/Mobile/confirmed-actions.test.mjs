import assert from "node:assert/strict";
import { test } from "node:test";
import { confirmPause, preparePause } from "../../mobile/src/monitor.ts";

const proposalId = "12345678-0000-4000-8000-000000000001";
const idempotencyKey = "12345678-0000-4000-8000-000000000002";
const receiptId = "12345678-0000-4000-8000-000000000003";
const hash = "a".repeat(64);
const action = "pause_personal_reminder_monitor";
const proposal = {
  proposalId, idempotencyKey, hash, action, effect: "Pause the example monitor.",
  expiresAt: "2099-01-01T00:00:00Z",
};

test("pause preparation and confirmation use one bound proof", async () => {
  const calls = [];
  const gateway = {
    async call(tool, args) {
      calls.push([tool, args]);
      return tool === "prepare_guardianeye_action" ? proposal
        : { action, id: proposalId, receiptId, outcome: "applied" };
    },
  };
  const review = await preparePause(gateway);
  assert.equal(review.effect, proposal.effect);
  assert.deepEqual(calls, [["prepare_guardianeye_action", { action }]]);
  assert.equal((await confirmPause(gateway, review)).applied, true);
  assert.deepEqual(calls[1], ["confirm_guardianeye_action", { proposalId, idempotencyKey, hash }]);
});

test("an expired proposal or mismatched receipt cannot confirm a pause", async () => {
  await assert.rejects(preparePause({
    call: async () => ({ ...proposal, expiresAt: "2001-01-01T00:00:00Z" }),
  }), /expired/);
  await assert.rejects(confirmPause({
    call: async () => ({ action, id: idempotencyKey, receiptId, outcome: "applied" }),
  }, proposal), /did not match/);
  assert.equal((await confirmPause({
    call: async () => ({ action, id: proposalId, receiptId, outcome: "resource-changed" }),
  }, proposal)).applied, false);
});
