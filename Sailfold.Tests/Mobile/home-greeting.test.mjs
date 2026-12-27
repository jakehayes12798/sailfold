import { test } from "node:test";
import assert from "node:assert/strict";
import { act, mount, screen } from "./screen.mjs";

const Home = screen("Home", {
  "./Authority": { MonitorSignal: "MonitorSignal" },
  "./preferences": { loadPin: async () => "", storePin: async () => {}, pinFailure: () => "" },
  "react-native": { View: "View" },
});

const named = (firstName) => ({
  has: (tool) => tool === "get_my_first_name",
  call: async () => ({ firstName }),
});
const props = (gateway) => ({ gateway, member: "fixture-member", open() {} });
const greetings = (view) =>
  view
    .find("Label")
    .filter((label) => label.kind === "heading")
    .map((label) => [label.children].flat().join(""));

test("Home greets the signed-in person once, by first name, at the top", async () => {
  const view = await mount(Home, props(named("Rowan")));
  try {
    assert.deepEqual(greetings(view), ["Hello, Rowan"]);
    assert.equal(view.find("Label")[0].kind, "heading");
  } finally {
    await view.close();
  }
});

test("Home greets neutrally without a name, without the tool, and when the request fails", async () => {
  const warn = console.warn;
  console.warn = () => {};
  try {
    for (const gateway of [
      named(null),
      named("  "),
      { has: () => false, call: async () => assert.fail("an unlisted tool was called") },
      { has: () => true, call: async () => { throw new Error("offline"); } },
    ]) {
      const view = await mount(Home, props(gateway));
      assert.deepEqual(greetings(view), ["Hello"]);
      await view.close();
    }
  } finally {
    console.warn = warn;
  }
});

test("another account never sees the earlier name, even before its own arrives", async () => {
  const view = await mount(Home, props(named("Rowan")));
  let answer;
  const slow = {
    has: () => true,
    call: () => new Promise((resolve) => (answer = resolve)),
  };
  try {
    await view.update(props(slow));
    assert.deepEqual(greetings(view), []);
    await act(async () => answer({ firstName: "Sage" }));
    assert.deepEqual(greetings(view), ["Hello, Sage"]);
  } finally {
    await view.close();
  }
});

test("sign-out leaves no name behind", async () => {
  const signedIn = await mount(Home, props(named("Rowan")));
  await signedIn.close();
  const next = await mount(Home, props(named(null)));
  try {
    assert.deepEqual(greetings(next), ["Hello"]);
  } finally {
    await next.close();
  }
});
