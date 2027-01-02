import { test } from "node:test";
import assert from "node:assert/strict";
import { grants, revoke } from "../../packages/shared/src/grants.ts";
const id = "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa";
test("health shares retain direction, tier and expiration", () => {
  const [sent, received] = grants({
    sharedByYouOrYourChildren: [
      {
        records: "Example",
        with: "Recipient",
        shareId: id,
        includesSensitive: true,
      },
    ],
    sharedWithYou: [{ records: "Another", expires: "2030-02-02" }],
  });
  assert.match(sent.title, /Recipient/);
  assert.match(sent.detail, /sensitive/);
  assert.match(received.title, /with you/);
  assert.match(received.detail, /Expires/);
});
test("only the selected share can be revoked and the response must match", async () => {
  const calls = [];
  const gateway = {
    has: () => false,
    call: async (...args) => {
      calls.push(args);
      return { revoked: id };
    },
  };
  await assert.rejects(revoke(gateway, ""), /Refresh/);
  await revoke(gateway, id);
  assert.deepEqual(calls, [["revoke_health_share", { shareId: id }]]);
  await assert.rejects(
    revoke({ has: () => false, call: async () => ({ revoked: "other" }) }, id),
    /did not confirm/,
  );
});

import { act, mount, screen } from "./screen.mjs";
import { RequestOutcomeUnknown } from "../../mobile/src/gateway.ts";
test("Sharing keeps an uncertain revocation in context and checks server state without another write", async () => {
  const Household = screen("Household", {
    "./RecordingInbox": { RecordingInbox: () => null },
    "./recordingShares": { recordingShares: undefined },
    "./Authority": { Authority: "Authority" },
    "./Devices": { Devices: "Devices" },
    "./Capabilities": { Capabilities: "Capabilities" },
    "./HealthSummaries": { HealthSummaries: "HealthSummaries" },
    "./AppUsage": { AppUsage: "AppUsage" },
    "./Integrations": { Integrations: "Integrations" },
    "./Services": { Services: "Services" },
    "./SharingOverview": { SharingOverview: "Overview" },
    "./HouseholdLocation": { HouseholdLocationScreen: "HouseholdLocation" },
  });
  const calls = [];
  let reject;
  let listed;
  const gateway = {
    has: (name) => !name.endsWith("_sailfold_action"),
    call: async (...args) => {
      calls.push(args);
      if (args[0] === "list_health_shares")
        return new Promise((resolve) => {
          listed = () => resolve({ sharedByYouOrYourChildren: [], sharedWithYou: [] });
        });
      return new Promise((_, fail) => {
        reject = fail;
      });
    },
  };
  const view = await mount(Household, { gateway, detail: "Sharing" });
  const select = async () =>
    act(async () =>
      view
        .find("Results")[0]
        .project({
          sharedByYouOrYourChildren: [{ shareId: id }],
          sharedWithYou: [],
        })[0]
        .action.props.onPress(),
    );
  try {
    await select();
    await view.press("Cancel");
    assert.equal(calls.length, 0);
    await select();
    const confirm = view
      .find("Action")
      .find((action) => action.title === "Revoke this share").onPress;
    let pending;
    await act(async () => {
      pending = confirm();
      await confirm();
    });
    assert.deepEqual(calls, [["revoke_health_share", { shareId: id }]]);
    assert.equal(
      view.find("Action").find((action) => action.title === "Revoke this share")
        .disabled,
      true,
    );
    await act(async () => {
      reject(
        new RequestOutcomeUnknown("Request timed out. Refresh the grants."),
      );
      await pending;
    });
    assert.ok(
      view
        .find("Label")
        .some((row) => String(row.children).includes("timed out")),
    );
    assert.ok(
      view
        .find("DecisionModal")
        .some((modal) => modal.title === "Revoke Health access?"),
    );
    const check = () =>
      view.find("Action").find((action) => action.title === "Check whether access was removed");
    assert.equal(check().busy, false);
    let checking;
    await act(async () => {
      checking = check().onPress();
    });
    // The pressed button stays in place and says it is working until the list is read.
    assert.equal(check()?.busy, "Checking…");
    await act(async () => {
      listed();
      await checking;
    });
    assert.deepEqual(calls, [
      ["revoke_health_share", { shareId: id }],
      ["list_health_shares"],
    ]);
    assert.ok(
      view
        .find("Label")
        .some((row) =>
          String(row.children).includes("no longer listed as active"),
        ),
    );
  } finally {
    await view.close();
  }
});

const proof = {
  proposalId: "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
  hash: "c".repeat(64),
  idempotencyKey: "dddddddd-dddd-dddd-dddd-dddddddddddd",
};
// A registered native session is refused the direct tool, so only prepare and confirm are listed.
function native(outcome, calls = []) {
  return {
    has: (name) => name.endsWith("_sailfold_action"),
    call: async (name, args) => {
      calls.push([name, args]);
      if (name === "prepare_sailfold_action")
        return { ...proof, action: "revoke_health_share", effect: "Withdraw.", expiresAt: "2999-01-01T00:00:00Z" };
      return { action: "revoke_health_share", id: proof.proposalId, outcome, receiptId: "eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee" };
    },
  };
}
test("a native session revokes a share through prepare and confirm", async () => {
  const calls = [];
  await revoke(native("applied", calls), id);
  assert.deepEqual(calls, [
    ["prepare_sailfold_action", { action: "revoke_health_share", target: id }],
    ["confirm_sailfold_action", proof],
  ]);
  await assert.rejects(revoke(native("resource-changed"), id), /changed/);
  await assert.rejects(revoke(native("expired"), id), /expired/);
  await assert.rejects(revoke(native("other"), id), /did not confirm/);
});
