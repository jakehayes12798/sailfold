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
