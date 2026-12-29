import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";
import { careChanged } from "../../mobile/src/careWrites.ts";

test("a kept pet care list asks again when shown after care was marked done, and other lists do not", async () => {
  let ready = true;
  const Results = screen("Results", {
    "./workspaceState": { useScreenSession: () => ({ ready, revision: 0 }) },
    "./gateway": gatewayModule,
  });
  const asked = [];
  const gateway = { has: () => true, call: async (tool) => (asked.push(tool), []) };
  const views = [];
  const props = (tool) => ({ gateway, tool, title: tool, project: () => [] });
  for (const tool of ["get_upcoming_due", "get_health_reminders"]) views.push([await mount(Results, props(tool)), tool]);
  const show = async (shown) => {
    ready = shown;
    for (const [view, tool] of views) await view.update(props(tool));
  };
  try {
    await show(false);
    await act(async () => careChanged());
    assert.equal(asked.length, 2, "a hidden list waits until it is shown");
    await show(true);
    assert.deepEqual(asked, ["get_upcoming_due", "get_health_reminders", "get_upcoming_due"]);
  } finally {
    for (const [view] of views) await view.close();
  }
});
