import assert from "node:assert/strict";
import { test } from "node:test";
import { mount, screen } from "./screen.mjs";

const event = (n, url) => ({
  id: `00000000-0000-4000-8000-00000000000${n}`,
  type: "system.alert",
  title: `Synthetic event ${n}`,
  detail: "Synthetic detail",
  url,
  receivedAt: "2026-12-01T10:00:00Z",
});

test("events from other apps are listed, and only a web address can be opened", async () => {
  const opened = [];
  const AppEvents = screen("AppEvents", {
    "react-native": { Linking: { openURL: async (url) => opened.push(url) } },
  });
  const view = await mount(AppEvents, { gateway: {} });
  const [results] = view.find("Results");
  assert.equal(results.tool, "list_webhook_events");
  assert.deepEqual(results.args, { limit: 50 });
  const items = results.project({
    events: [event(1, "https://apps.example.test/one"), event(2, "intent://synthetic")],
  });
  assert.deepEqual(items.map((item) => [item.title, item.value]), [
    ["Synthetic event 1", "System alert"],
    ["Synthetic event 2", "System alert"],
  ]);
  assert.match(items[0].detail, /Synthetic detail/);
  assert.equal(items[1].action, null);
  assert.equal(items[0].action.props.accessibilityLabel, "Open Synthetic event 1");
  items[0].action.props.onPress();
  assert.deepEqual(opened, ["https://apps.example.test/one"]);
  view.close();
});
