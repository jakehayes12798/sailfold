import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, screen } from "./screen.mjs";

test("phone chat shows source failures and partial records after asking", async () => {
  const LocalChatPanel = screen("LocalChatPanel");
  const sent = [];
  const gateway = {
    async chatStatus() { return { enabled: true }; },
    async askChat(question) {
      sent.push(question);
      return {
        answer: "Synthetic result.",
        sources: [{ tool: "list_pets", arguments: "{}", records: "Synthetic source data.", failed: true, truncated: true }],
      };
    },
  };
  const view = await mount(LocalChatPanel, { gateway });
  try {
    await act(() => view.find("Field")[0].onChangeText(" Synthetic question "));
    await view.press("Ask");
    assert.deepEqual(sent, ["Synthetic question"]);
    assert.ok(view.find("Label").some((label) => label.children === "Synthetic result."));
    assert.ok(view.find("Label").some((label) => /partial results/.test(label.children)));
    await view.press("Show source lookups");
    assert.ok(view.find("Label").some((label) => label.children === "Synthetic source data."));
  } finally {
    await view.close();
  }
});

test("a cancelled question cannot publish a late answer", async () => {
  const LocalChatPanel = screen("LocalChatPanel");
  let complete;
  let signal;
  const gateway = {
    async chatStatus() { return { enabled: true }; },
    askChat(_question, cancellation) {
      signal = cancellation;
      return new Promise((resolve) => { complete = resolve; });
    },
  };
  const view = await mount(LocalChatPanel, { gateway });
  try {
    await act(() => view.find("Field")[0].onChangeText("Synthetic question"));
    const send = view.find("Action").find((action) => action.title === "Ask");
    await act(() => { void send.onPress(); });
    await view.press("Cancel question");
    assert.equal(signal.aborted, true);
    await act(() => complete({ answer: "Late synthetic answer.", sources: [] }));
    assert.ok(view.find("Label").every((label) => label.children !== "Late synthetic answer."));
  } finally {
    await view.close();
  }
});

const proposal = {
  proposalId: "11111111-1111-4111-8111-111111111111",
  idempotencyKey: "22222222-2222-4222-8222-222222222222",
  hash: "a".repeat(64),
  action: "pause_personal_reminder_monitor",
  effect: "Pause the synthetic monitor across this login.",
};

const reviews = [
  [proposal, "Pause reminder checks", "applied"],
  [{ ...proposal, action: "set_goal_state", effect: "Pause Synthetic Reading from May 2 through May 4." },
    "Change goal state", "applied"],
  [{ ...proposal, action: "set_commitment_status", effect: "Change Synthetic Chore from open to done." },
    "Update commitment status", "applied"],
  [{ ...proposal, action: "add_to_watch_list", effect: "Keep Synthetic Feature on the shared household watch list." },
    "Add to household watch list", "unchanged"],
];
const decisions = reviews.flatMap((review) => ["approve", "decline"].map((choice) => [...review, choice]));

for (const [review, heading, outcome, choice] of decisions) {
  test(`phone chat waits for the member to ${choice} the ${review.action} proposal`, async () => {
    const LocalChatPanel = screen("LocalChatPanel");
    const calls = [];
    const gateway = {
      has: () => true,
      async chatStatus() { return { enabled: true }; },
      async askChat() { return { answer: "Review the pending change.", sources: [], proposal: review }; },
      async call(tool, args) {
        calls.push([tool, args]);
        return {
          action: review.action, id: review.proposalId,
          receiptId: "33333333-3333-4333-8333-333333333333",
          outcome: choice === "approve" ? outcome : "denied",
        };
      },
    };
    const view = await mount(LocalChatPanel, { gateway });
    try {
      await act(() => view.find("Field")[0].onChangeText("Prepare a synthetic change"));
      await view.press("Ask");
      assert.ok(view.find("Label").some((label) => label.children === heading && label.kind === "heading"));
      assert.ok(view.find("Label").some((label) => label.children === review.effect));
      assert.deepEqual(calls, []);
      await view.press(choice === "approve" ? "Approve change" : "Decline change");
      assert.deepEqual(calls, choice === "approve" ? [[
        "confirm_sailfold_action",
        { proposalId: review.proposalId, hash: review.hash, idempotencyKey: review.idempotencyKey },
      ]] : [["deny_sailfold_action", { proposalId: review.proposalId }]]);
      const receipt = choice === "decline" ? "Denied, nothing changed"
        : outcome === "unchanged" ? "Already matched your request. Nothing changed." : "Completed";
      assert.ok(view.find("Label").some((label) => label.children === receipt));
      assert.ok(view.find("Action").every((action) => action.title !== "Approve change"));
    } finally {
      await view.close();
    }
  });
}

test("a reply lost after approval leaves only a retry of the same pending request", async () => {
  const LocalChatPanel = screen("LocalChatPanel");
  const calls = [];
  const gateway = {
    has: () => true,
    async chatStatus() { return { enabled: true }; },
    async askChat() { return { answer: "Review the pause.", sources: [], proposal }; },
    async call(tool, args) {
      calls.push([tool, args]);
      if (calls.length === 1) throw new Error("Synthetic connection interrupted.");
      return {
        action: proposal.action, id: proposal.proposalId,
        receiptId: "33333333-3333-4333-8333-333333333333", outcome: "applied",
      };
    },
  };
  const view = await mount(LocalChatPanel, { gateway });
  try {
    await act(() => view.find("Field")[0].onChangeText("Pause my reminders"));
    await view.press("Ask");
    await view.press("Approve change");
    assert.ok(view.find("Action").every((action) => action.title !== "Decline change"));
    await view.press("Retry approval");
    assert.equal(calls.length, 2);
    assert.deepEqual(calls[1], calls[0]);
    assert.ok(view.find("Label").some((label) => label.children === "Completed"));
  } finally {
    await view.close();
  }
});
