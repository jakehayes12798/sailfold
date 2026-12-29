import { test } from "node:test";
import assert from "node:assert/strict";
import { act, mount, screen } from "./screen.mjs";
import { light } from "../../packages/shared/src/tokens.ts";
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

test("Home shows the most urgent reminder above the list and never repeats it there", async () => {
  const { mounted, opened } = home();
  const view = await mounted;
  try {
    assert.equal(view.find("FeatureCard").length, 0, "nothing is called urgent or clear before loading");
    const data = [
      { item: "Later", dueOn: day(5), status: "upcoming" },
      { item: "Soonest", dueOn: day(2), status: "upcoming" },
    ];
    await load(view, data);
    const [card] = view.find("FeatureCard");
    assert.equal(card.state, "due");
    assert.match(card.title, /^Soonest is due /);
    assert.deepEqual(view.find("Results")[0].project(data).map((row) => row.title), ["Later"]);
    await view.press("Open reminders");
    assert.deepEqual(opened, [["Lenses", "Health"]]);
  } finally {
    view.close();
  }
});

test("Home shows the overdue and all-clear states, and drops the card when the answer goes away", async () => {
  const view = await home().mounted;
  try {
    await load(view, [{ item: "Late", dueOn: day(-1), status: "overdue" }]);
    assert.equal(view.find("FeatureCard")[0].state, "overdue");
    assert.equal(view.find("FeatureCard")[0].daysOverdue, 1);
    await load(view, []);
    assert.equal(view.find("FeatureCard")[0].state, "clear");
    await load(view, undefined);
    assert.equal(view.find("FeatureCard").length, 0);
    await load(view, "not reminders");
    assert.equal(view.find("FeatureCard").length, 0, "an unreadable answer claims nothing");
  } finally {
    view.close();
  }
});

test("the card states its condition in words with an icon, and draws no brand art beside it", async () => {
  const FeatureCard = screen("FeatureCard", {
    "react-native": { Text: "Text", View: "View" },
    "./ui": { usePalette: () => light },
  });
  for (const [state, words, icon] of [
    [{ state: "due" }, "Needs you first", "CircleAlert"],
    [{ state: "overdue", daysOverdue: 3 }, "Overdue by 3 days", "CircleAlert"],
    [{ state: "clear" }, "Nothing needs you today", "CircleCheck"],
  ]) {
    const view = await mount(FeatureCard, { ...state, title: "Example title", detail: "Example source." });
    try {
      const text = view.find("Text");
      assert.deepEqual(text.map((props) => props.children), [words, "Example title", "Example source."]);
      assert.equal(text[1].accessibilityRole, "header");
      assert.equal(view.find(icon).length, 1);
      // The style guide keeps the glider's face off results, so the card holds only its chip, title and source.
      assert.equal(view.find("Svg").length + view.find("SvgXml").length, 0);
    } finally {
      view.close();
    }
  }
});
