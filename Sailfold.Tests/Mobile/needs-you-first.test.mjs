import { test } from "node:test";
import assert from "node:assert/strict";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";
import { views } from "../../packages/shared/src/lensViews.ts";

const reminders = views.find((view) => view.tool === "get_health_reminders");

function home() {
  const Home = screen("Home", {
    "@sailfold/shared/dashboard": {
      dashboard: () => [reminders],
      people: [],
      pinnedFirst: (cards) => cards,
    },
    "./preferences": { loadPin: async () => "", storePin: async () => {}, pinFailure: () => "" },
    "./Authority": { MonitorSignal: "MonitorSignal" },
  });
  const opened = [];
  return { opened, mounted: mount(Home, { gateway: {}, open: (...route) => opened.push(route) }) };
}

const day = (offset) => {
  const date = new Date();
  date.setDate(date.getDate() + offset);
  return [date.getFullYear(), date.getMonth() + 1, date.getDate()].map((part) => String(part).padStart(2, "0")).join("-");
};

async function load(view, data) {
  await act(async () => view.find("Results")[0].onData(data));
}

const sail = (view) => view.find("Sail")[0];

test("Home lists what needs the member in the header and only what is ahead below it", async () => {
  const { mounted, opened } = home();
  const view = await mounted;
  try {
    assert.equal(sail(view).heading, undefined, "nothing is called urgent or clear before loading");
    const data = [
      { item: "Ahead", dueOn: day(5), status: "upcoming" },
      { item: "Today", dueOn: day(0), status: "upcoming" },
      { item: "Late", dueOn: day(-3), status: "overdue" },
    ];
    await load(view, data);
    assert.equal(sail(view).heading, "2 need you");
    assert.deepEqual(sail(view).needs.map((need) => [need.item, need.daysOverdue]), [["Late", 3], ["Today", 0]]);
    assert.deepEqual(view.find("Results")[0].project(data).map((row) => row.title), ["Ahead"]);
    await view.press("Open reminders");
    assert.deepEqual(opened, [["Lenses", "Health"]]);
  } finally {
    view.close();
  }
});

test("Home lists three and counts the rest, says when nothing needs you, and claims nothing without an answer", async () => {
  const view = await home().mounted;
  try {
    await load(view, [1, 2, 3, 4, 5].map((n) => ({ item: "Late " + n, dueOn: day(-n), status: "overdue" })));
    assert.equal(sail(view).needs.length, 3);
    assert.equal(sail(view).more, 2);
    await load(view, []);
    assert.equal(sail(view).heading, "Nothing needs you today");
    await load(view, undefined);
    assert.equal(sail(view).heading, undefined);
    await load(view, "not reminders");
    assert.equal(sail(view).heading, undefined, "an unreadable answer claims nothing");
  } finally {
    view.close();
  }
});

/** Home with the real reminder list, so a request can be left pending or made to fail. */
async function homeRequesting(call) {
  const session = { useScreenSession: () => ({ ready: true, revision: 0 }) };
  const { Results } = mobileModule("Results.tsx", {
    "./workspaceState": session,
    "./gateway": gatewayModule,
    "./careWrites": { useCareWrites: () => 0 },
  });
  const Home = screen("Home", {
    "./Results": { Results },
    "./workspaceState": session,
    "./preferences": { loadPin: async () => "", storePin: async () => {}, pinFailure: () => "" },
    "./Authority": { MonitorSignal: "MonitorSignal" },
  });
  return mount(Home, { gateway: { has: (tool) => tool === "get_health_reminders", call }, open() {} });
}

const labels = (view, kind) =>
  view.find("Label").filter((label) => label.kind === kind).map((label) => [label.children].flat().join(""));

test("Home shows that reminders are loading and calls nothing urgent or clear meanwhile", async () => {
  let answer;
  const view = await homeRequesting(() => new Promise((resolve) => (answer = resolve)));
  try {
    assert.deepEqual(labels(view, "status"), [`Loading ${reminders.title}…`]);
    assert.equal(sail(view).heading, undefined);
    assert.ok(view.find("Action").find((action) => action.title === "Refresh").disabled);
    await act(async () => answer([]));
    assert.deepEqual(labels(view, "alert"), []);
    assert.equal(sail(view).heading, "Nothing needs you today");
  } finally {
    await view.close();
  }
});

test("Home says why reminders did not load, claims nothing, and its retry asks again", async () => {
  let fail = true;
  const view = await homeRequesting(async () => {
    if (fail) throw new gatewayModule.GatewayError("Synthetic refusal.");
    return [];
  });
  try {
    assert.deepEqual(labels(view, "alert"), [`${reminders.title} couldn’t load. Synthetic refusal.`]);
    assert.equal(sail(view).heading, undefined);
    assert.ok(!view.find("Action").some((action) => action.title === "Open reminders"));
    fail = false;
    await view.press("Try again");
    assert.deepEqual(labels(view, "alert"), []);
    assert.equal(sail(view).heading, "Nothing needs you today");
  } finally {
    await view.close();
  }
});
