import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, screen } from "./screen.mjs";
import { Gateway, SessionError } from "../../mobile/src/gateway.ts";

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

test("chat status can be checked again after the Gateway configuration is corrected", async () => {
  const LocalChatPanel = screen("LocalChatPanel");
  let checks = 0;
  const gateway = {
    async chatStatus() {
      return ++checks === 1
        ? { enabled: false, problem: "The synthetic chat model setting is invalid." }
        : { enabled: true };
    },
  };
  const view = await mount(LocalChatPanel, { gateway });
  try {
    assert.ok(view.find("Label").some((label) => label.kind === "alert"));
    await view.press("Check chat availability again");
    assert.equal(checks, 2);
    assert.equal(view.find("Label").some((label) => label.kind === "alert"), false);
    assert.equal(view.find("Field").length, 1);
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

test("leaving the Ask page keeps the question in flight and the proposal awaiting a decision", async () => {
  const session = { ready: true, revision: 0 };
  const LocalChatPanel = screen("LocalChatPanel", { "./workspaceState": { useScreenSession: () => ({ ...session }) } });
  let complete;
  let signal;
  const gateway = {
    has: () => true,
    async chatStatus() { return { enabled: true }; },
    askChat(_question, cancellation) {
      signal = cancellation;
      return new Promise((resolve) => { complete = resolve; });
    },
  };
  const view = await mount(LocalChatPanel, { gateway });
  try {
    await act(() => view.find("Field")[0].onChangeText("Pause my reminders"));
    const send = view.find("Action").find((action) => action.title === "Ask");
    await act(() => { void send.onPress(); });
    session.ready = false;
    await view.update({ gateway });
    assert.equal(signal.aborted, false);
    await act(() => complete({ answer: "Review the pause.", sources: [], proposal }));
    session.ready = true;
    await view.update({ gateway });
    assert.ok(view.find("Label").some((label) => label.children === proposal.effect));
    assert.ok(view.find("Action").some((action) => action.title === "Approve change"));
    session.revision = 1;
    await view.update({ gateway });
    assert.ok(view.find("Label").every((label) => label.children !== proposal.effect));
  } finally {
    await view.close();
  }
});

/** A real phone gateway whose home server is the given reply, recording what it was sent and why the session ended. */
function phone(reply) {
  const calls = [];
  const ended = [];
  const gateway = new Gateway("https://gateway.example.test", async () => "synthetic", async (url, options) => {
    calls.push([options.method, url, options.body]);
    return reply(options);
  }, (reason) => ended.push(reason));
  return { gateway, calls, ended };
}
const live = () => new AbortController().signal;
const problem = (status, detail) =>
  new Response(JSON.stringify({ detail }), { status, headers: { "content-type": "application/problem+json" } });
const chatUrl = "https://gateway.example.test/api/v1/mobile/chat";

test("the phone reads chat status and answers from the mobile chat route", async () => {
  const status = phone(() => Response.json({ enabled: true, problem: null }));
  assert.deepEqual(await status.gateway.chatStatus(live()), { enabled: true, problem: undefined });
  const source = { tool: "list_pets", records: "Synthetic records.", arguments: "{}", truncated: false, failed: false };
  const asked = phone(() => Response.json({ answer: "Synthetic answer.", sources: [source], proposal: null }));
  assert.deepEqual(await asked.gateway.askChat("Synthetic question", live()),
    { answer: "Synthetic answer.", sources: [source], proposal: undefined });
  assert.deepEqual(status.calls, [["GET", chatUrl, undefined]]);
  assert.deepEqual(asked.calls, [["POST", chatUrl, JSON.stringify({ question: "Synthetic question" })]]);
});

test("a Gateway without the chat route means chat is off, while asking it reports the failure", async () => {
  const { gateway } = phone(() => new Response(null, { status: 404 }));
  assert.deepEqual(await gateway.chatStatus(live()), { enabled: false, problem: undefined });
  await assert.rejects(gateway.askChat("Synthetic question", live()), /HTTP 404/);
});

test("the phone rejects a refused, incomplete or unreadable chat answer and names the next step", async () => {
  for (const [reply, pattern] of [
    [() => problem(502, "The synthetic model server is stopped. Start it."), /model server is stopped/],
    [() => Response.json({ answer: " ", sources: [] }), /incomplete chat answer\. Retry/],
    [() => Response.json({ answer: "Synthetic answer." }), /incomplete chat answer\. Retry/],
    [() => Response.json({ answer: "Synthetic answer.", sources: [{ tool: "list_pets" }] }), /unreadable chat source\. Retry/],
    [() => Response.json({ answer: "Synthetic answer.", sources: [], proposal: { action: "set_goal_state" } }),
      /invalid or expired proposal\. Ask again/],
  ]) {
    const { gateway, ended } = phone(reply);
    await assert.rejects(gateway.askChat("Synthetic question", live()), pattern);
    assert.deepEqual(ended, []);
  }
});

test("aborting a chat request cancels what was sent", async () => {
  for (const request of [(gateway, signal) => gateway.chatStatus(signal), (gateway, signal) => gateway.askChat("Synthetic question", signal)]) {
    let sent;
    const started = new Promise((resolve) => { sent = resolve; });
    let cancelled = false;
    const { gateway } = phone((options) => new Promise((_resolve, reject) => {
      options.signal.addEventListener("abort", () => { cancelled = true; reject(new Error("aborted")); });
      sent();
    }));
    const stop = new AbortController();
    const pending = assert.rejects(request(gateway, stop.signal), /timed out or was cancelled/);
    await started;
    stop.abort();
    await pending;
    assert.equal(cancelled, true);
  }
});

test("a 401 on either chat request ends the phone session", async () => {
  for (const request of [(gateway) => gateway.chatStatus(live()), (gateway) => gateway.askChat("Synthetic question", live())]) {
    const { gateway, ended } = phone(() => new Response(null, { status: 401 }));
    await assert.rejects(request(gateway), SessionError);
    assert.equal(ended.length, 1);
    assert.equal(gateway.closed, true);
  }
});
