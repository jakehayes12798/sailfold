// Disconnecting a bank on the phone, through the real Connections screen and a synthetic Gateway.
import { test } from "node:test";
import assert from "node:assert/strict";
import { bankDisconnectText } from "../../packages/shared/src/bankConnections.ts";
import { connections } from "../../packages/shared/src/handoffs.ts";
import { GatewayError } from "../../mobile/src/gateway.ts";
import { act, mobileModule, mount, screen } from "./screen.mjs";

const item = "12345678-0000-4000-8000-000000000001";
const proposalId = "12345678-0000-4000-8000-000000000003";
const effect = "Disconnect Example Person's Example Bank connection. Saved accounts stay as history.";
const action = "disconnect_bank_connection";
const data = { connections: [{ itemId: item, institution: "Example Bank", status: "active" }] };

async function open({ outcome = "applied", has = () => true, fail = {} } = {}) {
  const calls = [];
  const replies = {
    prepare_sailfold_action: {
      proposalId, idempotencyKey: proposalId, hash: "a".repeat(64), action, effect,
      expiresAt: "2099-01-01T00:00:00Z",
    },
    confirm_sailfold_action: { action, id: proposalId, receiptId: proposalId, outcome },
    deny_sailfold_action: {},
  };
  const gateway = {
    has,
    call: async (tool, args) => {
      calls.push([tool, args]);
      if (fail[tool]) throw new GatewayError(fail[tool]);
      return replies[tool];
    },
  };
  const Integrations = screen("Integrations", {
    "./Handoff": { Handoff: "Handoff" },
    "./Disconnect": mobileModule("Disconnect.tsx"),
  });
  const view = await mount(Integrations, { gateway });
  const banks = () => view.find("Results").find((r) => r.tool === "list_plaid_connections");
  const rows = () => banks().project(data);
  const labels = () => view.find("Label").map((l) => [l.children].flat().join("")).join("\n");
  const titles = () => view.find("Action").map((a) => a.title);
  const choose = () => act(async () => rows()[0].action.props.children.filter(Boolean).at(-1).props.onPress());
  const offers = () => [rows()[0].action.props.children].flat().filter(Boolean).map((a) => a.props.title);
  return { view, calls, banks, offers, labels, titles, choose };
}

test("a bank offers Disconnect only to an account that can approve", async () => {
  const allowed = await open();
  assert.deepEqual(allowed.offers(), ["Disconnect Example Bank"]);
  await allowed.view.close();

  const readOnly = await open({ has: (tool) => !tool.startsWith("confirm_") });
  assert.deepEqual(readOnly.offers(), []);
  await readOnly.view.close();
});

test("an unfinished disconnection says to choose Disconnect again", () => {
  const [stuck] = connections({ connections: [{ itemId: item, status: "disconnect-pending" }] }, true);
  assert.match(stuck.value, /Choose Disconnect to finish/);
  assert.equal(stuck.disconnect, item);
});

test("a disconnected bank offers Disconnect only while its credential still needs cleaning up", () => {
  const rows = connections(
    {
      connections: [
        { itemId: item, status: "disconnected", lastError: null },
        { itemId: item, status: "disconnected", lastError: "Synthetic cleanup failure." },
      ],
    },
    true,
  );
  assert.deepEqual(rows.map((row) => row.disconnect), ["", item]);
  assert.match(rows[0].value, /^Disconnected\. Saved accounts stay as history\./);
  assert.match(rows[1].value, /Choose Disconnect to finish/);
});

test("an outcome that did not finish says what to do next", () => {
  for (const outcome of ["disconnect-pending", "cleanup-pending", "provider-failed", "resource-changed", "expired"])
    assert.match(bankDisconnectText(outcome), /Disconnect/);
});

test("the effect is shown before anything is approved, and Cancel changes nothing", async () => {
  const { view, calls, labels, titles, choose } = await open();
  await choose();
  assert.match(labels(), /Saved accounts stay as history/);
  assert.deepEqual(calls, [["prepare_sailfold_action", { action, target: item }]]);

  await view.press("Cancel");
  assert.deepEqual(calls.map(([tool]) => tool), ["prepare_sailfold_action", "deny_sailfold_action"]);
  assert.match(labels(), /Last approval: Denied, nothing changed\./);
  assert.ok(!titles().includes("Disconnect"));
  await view.close();
});

test("approving disconnects through the confirmed action and reads the list again", async () => {
  const { view, calls, banks, labels, choose } = await open();
  const before = banks().refreshToken;
  await choose();
  await view.press("Disconnect");
  assert.deepEqual(calls.map(([tool]) => tool), ["prepare_sailfold_action", "confirm_sailfold_action"]);
  assert.match(labels(), /Last approval: Completed\./);
  assert.equal(banks().refreshToken, before + 1);
  await view.close();
});

test("a failure to prepare states the cause and next step, and approves nothing", async () => {
  const { view, calls, labels, titles, choose } = await open({
    fail: { prepare_sailfold_action: "Synthetic refusal." },
  });
  await choose();
  assert.match(labels(), /Nothing was changed\. Synthetic refusal\..*Refresh the list/);
  assert.ok(!titles().includes("Disconnect"));
  await view.press("Close");
  assert.equal(calls.length, 1);
  await view.close();
});

test("an unanswered approval can be sent again with the same proof", async () => {
  const fail = { confirm_sailfold_action: "Synthetic timeout." };
  const { view, calls, labels, choose } = await open({ fail });
  await choose();
  await view.press("Disconnect");
  assert.match(labels(), /result is not known\. Synthetic timeout\./);
  delete fail.confirm_sailfold_action;
  await view.press("Send the approval again");
  assert.deepEqual(calls[2], calls[1]);
  assert.match(labels(), /Last approval: Completed\./);
  await view.close();
});

test("a sign-in that cannot approve is not told to choose a button it does not have", () => {
  const data = {
    connections: [
      { itemId: item, status: "disconnect-pending" },
      { itemId: item, status: "disconnected", lastError: "cleanup pending" },
    ],
  };
  for (const row of connections(data, true, false, false))
    assert.match(row.value, /sign in with an account that can approve changes/);
  const [health] = connections(
    { connections: [{ connectionId: "1", status: "disconnecting", canDisconnect: true }] },
    false, false, false,
  );
  assert.match(health.value, /sign in with an account that can approve changes/);
});
