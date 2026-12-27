import { test } from "node:test";
import assert from "node:assert/strict";
import { act, mount, screen } from "./screen.mjs";
import { GatewayError } from "../../mobile/src/gateway.ts";

const icons = Object.fromEntries(
  ["AppWindow", "BookOpen", "ChefHat", "Film", "Folder", "Gamepad2", "House", "Image", "Inbox", "Music", "Search"]
    .map((name) => [name, name]),
);
const rows = [
  { id: "1", name: "Films", subtitle: "Watch films", url: "https://films.example.test/web", icon: "video", enabled: true },
  { id: "2", name: "Books", subtitle: "", url: null, icon: "books", enabled: true },
  { id: "3", name: "Hidden", subtitle: "", url: "https://hidden.example.test", icon: "app", enabled: false },
  { id: "4", name: "Script", subtitle: "", url: "javascript:alert(1)", icon: "unknown", enabled: true },
];
const writes = ["add_connected_service", "update_connected_service", "reorder_connected_services"];

async function setup({ tools = writes, services = rows, open = async () => {}, answer = () => ({}) } = {}) {
  const calls = [];
  const opened = [];
  const gateway = {
    has: (name) => name === "list_connected_services" || tools.includes(name),
    call: async (name, args) => {
      if (name === "list_connected_services") return { services };
      calls.push([name, args]);
      return answer(name, args);
    },
  };
  const native = {
    Text: "Text",
    View: "View",
    Linking: {
      openURL: async (url) => {
        opened.push(url);
        await open(url);
      },
    },
  };
  const Results = screen("Results", { "react-native": native });
  const Services = screen("Services", { "react-native": native, "./icons": icons, "./Results": { Results } });
  const view = await mount(Services, { gateway });
  // Each row's button is rendered by the real list, which holds it as an element.
  const action = (label) => view.find("Action").find((item) => (item.accessibilityLabel ?? item.title) === label);
  const press = (label) => act(async () => action(label).onPress());
  const type = (label, value) =>
    act(async () => view.find("Field").find((field) => field.label === label).onChangeText(value));
  const text = () => JSON.stringify(view.find("Label").map((label) => label.children));
  return { view, calls, opened, action, press, type, text };
}

test("the launcher lists enabled services with their icons and opens only a saved web address", async () => {
  const { view, opened, action, press, text } = await setup({ tools: [] });
  try {
    assert.match(text(), /Films.*Watch films.*Books.*No address yet.*Script.*not a web address/);
    assert.doesNotMatch(text(), /Hidden/);
    assert.equal(view.find("Film").length, 1);
    assert.equal(view.find("BookOpen").length, 1);
    assert.equal(view.find("AppWindow").length, 1, "an unknown icon falls back to the app icon");
    assert.equal(action("Open Books"), undefined);
    assert.equal(action("Open Script"), undefined);
    assert.equal(action("Manage services"), undefined, "a read account sees no way to change the list");
    await press("Open Films");
    assert.deepEqual(opened, ["https://films.example.test/web"]);
  } finally {
    await view.close();
  }
});

test("an address the phone cannot open is reported with the cause and the next step", async () => {
  const { view, press, text } = await setup({
    open: async () => {
      throw new Error("No activity found.");
    },
  });
  try {
    await press("Open Films");
    assert.match(text(), /Films couldn’t be opened: No activity found\. Check that this phone has a web browser/);
  } finally {
    await view.close();
  }
});

test("a member adds, edits, reorders and disables services", async () => {
  const { view, calls, press, type, text, action } = await setup();
  try {
    await press("Manage services");
    assert.match(text(), /Hidden from the launcher/);
    assert.equal(action("Move Films up").disabled, true);

    await press("Add service");
    assert.match(text(), /has no name/);
    assert.equal(calls.length, 0);

    await press("Start from Recipes");
    await type("Address", "https://recipes.example.test");
    await press("Add service");
    assert.deepEqual(calls.pop(), [
      "add_connected_service",
      { name: "Recipes", subtitle: "Recipes and shopping lists", url: "https://recipes.example.test", icon: "recipes" },
    ]);
    assert.match(text(), /Added Recipes\./);

    await press("Edit Films");
    await type("Name", "Cinema");
    await press("Save changes");
    assert.deepEqual(calls.pop(), [
      "update_connected_service",
      { id: "1", name: "Cinema", subtitle: "Watch films", url: "https://films.example.test/web", icon: "video" },
    ]);

    await press("Move Books up");
    assert.deepEqual(calls.pop(), ["reorder_connected_services", { ids: ["2", "1", "3", "4"] }]);

    await press("Disable Films");
    assert.deepEqual(calls.pop(), ["update_connected_service", { id: "1", enabled: false }]);
    await press("Enable Hidden");
    assert.deepEqual(calls.pop(), ["update_connected_service", { id: "3", enabled: true }]);
  } finally {
    await view.close();
  }
});

test("a refused change keeps the form and shows why, and a repeated add says so", async () => {
  let refuse = true;
  const { view, press, type, text } = await setup({
    answer: () => {
      if (refuse) throw new GatewayError("The address holds a password. Remove it and save again.");
      return { alreadyListed: true };
    },
  });
  try {
    await press("Manage services");
    await type("Name", "Films");
    await press("Add service");
    assert.match(text(), /holds a password/);
    assert.equal(view.find("Field").find((field) => field.label === "Name").value, "Films");
    refuse = false;
    await press("Add service");
    assert.match(text(), /already listed, so nothing was added/);
  } finally {
    await view.close();
  }
});

test("an account without the list is told what to do", async () => {
  const Services = screen("Services", { "./icons": icons });
  const view = await mount(Services, { gateway: { has: () => false } });
  try {
    assert.match(JSON.stringify(view.find("Label").map((label) => label.children)), /Ask your home server operator/);
  } finally {
    await view.close();
  }
});
