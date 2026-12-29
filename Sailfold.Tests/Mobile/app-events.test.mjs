import assert from "node:assert/strict";
import { test } from "node:test";
import { mount, screen } from "./screen.mjs";

const guide = {
  configured: false,
  addressTemplate: "https://gateway.example.test/api/webhooks/inbound/{token}",
  signatureAvailable: false,
  secretHeaderName: "X-Webhook-Secret",
  eventTypes: ["system.alert"],
  samples: ['{"id":"sample-4"}'],
  steps: ["Issue the address."],
};

test("issuing shows the values once, and replacing them asks first", async () => {
  const issued = [];
  let configured = false;
  const gateway = {
    webhookGuide: async () => ({ ...guide, configured }),
    issueWebhook: async (replace) => {
      issued.push(replace);
      configured = true;
      return { address: "https://gateway.example.test/api/webhooks/inbound/synthetic", secretHeader: "synthetic-secret" };
    },
  };
  const AppEventSetup = screen("AppEventSetup", {
    "react-native": { Text: "Text", Share: {} },
    "./gateway": { message: (error) => error.message },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(AppEventSetup, { gateway, canWrite: true });
  const shown = () => view.find("Text").map((props) => props.children);

  await view.press("Issue address and secrets");
  assert.ok(shown().includes("synthetic-secret"));
  await view.press("Replace address and secrets");
  assert.deepEqual(issued, [false], "nothing is replaced before confirming");
  await view.press("Replace them");
  assert.deepEqual(issued, [false, true]);
  view.close();
});

test("a read-only member is shown no way to issue or replace the values", async () => {
  const AppEventSetup = screen("AppEventSetup", {
    "react-native": { Text: "Text", Share: {} },
    "./gateway": { message: (error) => error.message },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 0 }) },
  });
  const view = await mount(AppEventSetup, { gateway: { webhookGuide: async () => guide }, canWrite: false });
  assert.deepEqual(
    view.find("Action").map((props) => props.title).filter((title) => /Issue|Replace/.test(title)),
    [],
  );
  view.close();
});
