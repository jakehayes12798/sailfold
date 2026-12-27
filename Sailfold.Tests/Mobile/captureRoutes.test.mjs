import { test } from "node:test";
import assert from "node:assert/strict";
import {
  availableRoutes,
  captureRoutes,
  suggestRoute,
} from "../../mobile/src/captureRoutes.ts";
import { screen, mount } from "./screen.mjs";

const other = {
  id: "other",
  lens: "Health",
  title: "Other (Health)",
  tool: "other_tool",
  summary: "synthetic",
  keywords: ["credit", "lab"],
  target: { kind: "report" },
};

test("only routes the member can call are offered", () => {
  assert.deepEqual(availableRoutes({ has: () => false }), []);
  assert.equal(availableRoutes({ has: () => true }).length, captureRoutes.length);
});

test("a clear description suggests one destination, and a tie or no match suggests nothing", () => {
  const [finance] = captureRoutes;
  assert.equal(suggestRoute(captureRoutes, "My Experian credit report").suggested, finance);
  assert.deepEqual(suggestRoute(captureRoutes, "vet invoice"), { ambiguous: true });
  assert.deepEqual(suggestRoute(captureRoutes, ""), { ambiguous: true });
  const tie = suggestRoute([finance, other], "credit");
  assert.deepEqual(tie, { ambiguous: true });
  assert.equal(suggestRoute([finance, other], "credit report").suggested, finance);
});

test("capture never opens an upload link until the member picks a destination and confirms", async () => {
  const calls = [];
    const Capture = screen("Capture", { "./Handoff": { Handoff: "Handoff" } });
  const gateway = { has: () => true, call: async (...a) => calls.push(a) };
  const view = await mount(Capture, { gateway });
  try {
    assert.deepEqual(view.find("Handoff"), []);
    await view.press("Credit report (Finance)");
    const [handoff] = view.find("Handoff");
    assert.equal(handoff.kind, "report");
    assert.equal(handoff.initialConfirm, true);
    assert.deepEqual(calls, []);
    handoff.dismiss();
  } finally {
    await view.close();
  }
});

test("capture shows nothing without a route the member may use", async () => {
  const Capture = screen("Capture", { "./Handoff": { Handoff: "Handoff" } });
  const view = await mount(Capture, { gateway: { has: () => false } });
  try {
    assert.deepEqual(view.find("Card"), []);
  } finally {
    await view.close();
  }
});
