import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mount, screen } from "./screen.mjs";

const petId = "11111111-1111-4111-8111-111111111111";
const tool = "ask_hosted_about_pet";

test("selected pet Ask prefers the local model without hosted permission or fallback", async () => {
  const HostedPetAsk = screen("HostedPetAsk");
  const calls = [];
  const gateway = {
    has: (name) => name === tool || name === "ask_local_about_pet",
    async call(name, args) {
      calls.push([name, args]);
      throw new Error("Synthetic local outage.");
    },
  };
  const view = await mount(HostedPetAsk, { gateway, petId, openRecord() {} });
  try {
    await act(() => view.find("Field")[0].onChangeText("Synthetic question"));
    await view.press("Ask local model");
    assert.deepEqual(calls, [["ask_local_about_pet", { petId, question: "Synthetic question", history: [] }]]);
    assert.ok(view.find("Label").some((label) => label.kind === "alert"));
    assert.ok(view.find("Action").every((action) => action.title !== "Review hosted sharing"));
  } finally {
    await view.close();
  }
});

test("the local model button shows that it is working until the answer arrives", async () => {
  const HostedPetAsk = screen("HostedPetAsk");
  const reply = Promise.withResolvers();
  const gateway = { has: (name) => name === "ask_local_about_pet", call: () => reply.promise };
  const view = await mount(HostedPetAsk, { gateway, petId, openRecord() {} });
  const button = () => view.find("Action").find((action) => action.title === "Ask local model");
  try {
    await act(() => view.find("Field")[0].onChangeText("Synthetic question"));
    assert.equal(button().busy, false);
    // view.press would wait for the answer, so the press is started and left running.
    await act(() => {
      void button().onPress();
    });
    assert.equal(button().busy, "Asking…");
    await act(async () => reply.reject(new Error("Synthetic local outage.")));
    assert.equal(button().busy, false);
  } finally {
    await view.close();
  }
});

test("selected pet Ask needs explicit hosted sharing and identifies the source separately", async () => {
  const HostedPetAsk = screen("HostedPetAsk");
  const calls = [];
  let opened = 0;
  const gateway = {
    has: (name) => name === tool,
    async call(name, args) {
      calls.push([name, args]);
      return { petId, answer: "Fixture model answer.", source: "Selected pet record" };
    },
  };
  const view = await mount(HostedPetAsk, { gateway, petId, openRecord() { opened++; } });
  try {
    await act(() => view.find("Field")[0].onChangeText(" When was the last visit? "));
    await view.press("Review hosted sharing");
    assert.deepEqual(calls, []);
    await view.press("Cancel");
    assert.deepEqual(calls, []);
    await view.press("Review hosted sharing");
    await view.press("Send question and pet facts");
    assert.deepEqual(calls, [[tool, { petId, question: "When was the last visit?", shareWithHostedModel: true, history: [] }]]);
    assert.ok(view.find("Label").some((label) => label.children === "AI-generated answer"));
    assert.ok(view.find("Label").some((label) => label.children === "Source context: selected pet record"));
    await view.press("Review source pet record");
    assert.equal(opened, 1);
  } finally {
    await view.close();
  }
});

test("selected pet Ask rejects a hosted answer associated with another pet", async () => {
  const HostedPetAsk = screen("HostedPetAsk");
  const gateway = {
    has: (name) => name === tool,
    async call() {
      return { petId: "different-pet", answer: "Unrelated synthetic answer", source: "Selected pet record" };
    },
  };
  const view = await mount(HostedPetAsk, { gateway, petId, openRecord() {} });
  try {
    await act(() => view.find("Field")[0].onChangeText("Example question"));
    await view.press("Review hosted sharing");
    await view.press("Send question and pet facts");
    assert.ok(view.find("Label").some((label) => /did not match/.test(label.children)));
    assert.ok(!view.find("Label").some((label) => label.children === "Unrelated synthetic answer"));
  } finally {
    await view.close();
  }
});

test("a follow-up keeps the same pet and sends earlier turns until a new conversation", async () => {
  const HostedPetAsk = screen("HostedPetAsk");
  const calls = [];
  const gateway = {
    has: (name) => name === tool,
    async call(name, args) {
      calls.push(args);
      return { petId, answer: `Fixture answer ${calls.length}`, source: "Selected pet record" };
    },
  };
  const view = await mount(HostedPetAsk, { gateway, petId, openRecord() {} });
  try {
    for (const text of ["When was the last visit?", "What about rabies?"]) {
      await act(() => view.find("Field")[0].onChangeText(text));
      await view.press("Review hosted sharing");
      await view.press("Send question and pet facts");
    }
    assert.equal(calls[1].petId, petId);
    assert.deepEqual(calls[1].history, [{ question: "When was the last visit?", answer: "Fixture answer 1" }]);
    await view.press("New conversation");
    await act(() => view.find("Field")[0].onChangeText("Third question"));
    await view.press("Review hosted sharing");
    await view.press("Send question and pet facts");
    assert.deepEqual(calls[2].history, []);
  } finally {
    await view.close();
  }
});
