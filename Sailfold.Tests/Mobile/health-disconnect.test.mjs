// Disconnecting a health system on the phone, through the real Connections screen and a synthetic Gateway.
import { test } from "node:test";
import assert from "node:assert/strict";
import { connections } from "../../packages/shared/src/handoffs.ts";
import { healthDisconnectText } from "../../packages/shared/src/healthConnections.ts";
import { GatewayError } from "../../mobile/src/gateway.ts";
import { act, mobileModule, mount, screen } from "./screen.mjs";

const mine = "12345678-0000-4000-8000-000000000001";
const proposalId = "12345678-0000-4000-8000-000000000003";
const effect = "Disconnect this one health system connection. Kept: records and documents.";
const action = "disconnect_health_connection";
const data = {
  connections: [
    { person: "Alex", provider: "Example Health", status: "active", connectionId: mine, canDisconnect: true },
    { person: "Sam", provider: "Other Health", status: "active", connectionId: proposalId, canDisconnect: false },
  ],
};

async function open({ outcome = "applied", has = () => true, fail = {}, denied = {} } = {}) {
  const calls = [];
  const replies = {
    prepare_sailfold_action: {
      proposalId, idempotencyKey: proposalId, hash: "a".repeat(64), action, effect,
      expiresAt: "2099-01-01T00:00:00Z",
    },
    confirm_sailfold_action: { action, id: proposalId, receiptId: proposalId, outcome },
    deny_sailfold_action: denied,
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
    "./HealthDisconnect": mobileModule("HealthDisconnect.tsx"),
  });
  const view = await mount(Integrations, { gateway });
  const health = () => view.find("Results").find((r) => r.tool === "list_health_providers");
  const rows = () => health().project(data);
  const labels = () => view.find("Label").map((l) => [l.children].flat().join("")).join("\n");
  const titles = () => view.find("Action").map((a) => a.title);
  const choose = () => act(async () => rows()[0].action.props.onPress());
  return { view, calls, health, rows, labels, titles, choose };
}

test("only a manageable connection offers Disconnect, and only to an account that can approve", async () => {
  const [own, shared] = connections(data, false);
  assert.deepEqual([own.disconnect, shared.disconnect], [mine, ""]);

  const allowed = await open();
  assert.equal(allowed.rows()[0].action.props.title, "Disconnect Alex · Example Health");
  assert.equal(allowed.rows()[1].action, null);
  await allowed.view.close();

  const readOnly = await open({ has: (tool) => !tool.startsWith("confirm_") });
  assert.equal(readOnly.rows()[0].action, null);
  await readOnly.view.close();
});

test("the effect is shown before anything is approved, and Cancel changes nothing", async () => {
  const { view, calls, labels, titles, choose } = await open();
  await choose();
  assert.match(labels(), /Kept: records and documents/);
  assert.deepEqual(calls, [["prepare_sailfold_action", { action, target: mine }]]);

  await view.press("Cancel");
  assert.deepEqual(calls.map(([tool]) => tool), ["prepare_sailfold_action", "deny_sailfold_action"]);
  assert.match(labels(), /Cancelled\. Nothing was changed\./);
  assert.ok(!titles().includes("Disconnect"));
  await view.close();
});

test("approving disconnects, reports it and reads the list again", async () => {
  const { view, calls, health, labels, choose } = await open();
  const before = health().refreshToken;
  await choose();
  await view.press("Disconnect");
  assert.equal(calls[1][0], "confirm_sailfold_action");
  assert.match(labels(), /Imported records are kept/);
  assert.equal(health().refreshToken, before + 1);
  await view.close();
});

test("an outcome that did not disconnect names the cause and next step", async () => {
  for (const outcome of ["cleanup-pending", "sync-running", "resource-changed", "expired"]) {
    const { view, labels, choose } = await open({ outcome });
    await choose();
    await view.press("Disconnect");
    assert.ok(labels().includes(healthDisconnectText(outcome)));
    assert.match(healthDisconnectText(outcome), /Disconnect/);
    await view.close();
  }
  assert.match(healthDisconnectText("something-new"), /update Sailfold/);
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
  assert.match(labels(), /result is not known\. Synthetic timeout\..*Send the approval again\. If it keeps failing/);
  delete fail.confirm_sailfold_action;
  await view.press("Send the approval again");
  assert.deepEqual(calls[2], calls[1]);
  assert.match(labels(), /Imported records are kept/);
  await view.close();
});

test("Cancel says it is cancelling, never that it is disconnecting", async () => {
  let answer;
  const { view, choose } = await open({ denied: new Promise((resolve) => (answer = resolve)) });
  await choose();
  const working = () => view.find("Action").filter((a) => a.busy).map((a) => a.busy);
  await act(async () => void view.find("Action").find((a) => a.title === "Cancel").onPress());
  assert.deepEqual(working(), ["Cancelling…"]);
  await act(async () => answer({}));
  await view.close();
});
