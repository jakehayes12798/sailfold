import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";
import { act, mount, screen } from "./screen.mjs";

const require = createRequire(
  new URL("../../mobile/package.json", import.meta.url),
);
const {
  addAudioFilter,
  retainShareIntent,
} = require("./plugins/android-audio-share.js");

test("the generated Android activity accepts only single audio shares and stores warm intents", () => {
  const activity = {};
  addAudioFilter(activity);
  addAudioFilter(activity);
  assert.deepEqual(activity["intent-filter"], [
    {
      action: [{ $: { "android:name": "android.intent.action.SEND" } }],
      category: [{ $: { "android:name": "android.intent.category.DEFAULT" } }],
      data: [{ $: { "android:mimeType": "audio/*" } }],
    },
  ]);
  const template =
    "class MainActivity {\n  override fun onCreate(state: Bundle?) {}\n}";
  const generated = retainShareIntent(template, "kt");
  assert.match(
    generated,
    /ACTION_SEND[\s\S]+setIntent\(intent\)[\s\S]+super\.onNewIntent\(intent\)/,
  );
  assert.equal(retainShareIntent(generated, "kt"), generated);
  assert.throws(
    () => retainShareIntent(template, "java"),
    /Update android-audio-share/,
  );
});

test("temporary drafts handle warm shares, expiry and exact draft discard", async () => {
  let items = [];
  let listener;
  const removed = [];
  const RecordingInbox = screen("RecordingInbox", {
    "./RecordingReview": { RecordingReview: "RecordingReview" },
    "./RecordingPlayback": { RecordingPlayback: "RecordingPlayback" },
    "./recordingShares": {
      recordingShares: {
        snapshot: async () => ({ drafts: items, full: false }),
        discard: async (id) => {
          removed.push(id);
          items = items.filter((item) => item.id !== id);
        },
        subscribe: (handler) => {
          listener = handler;
          return {
            remove: () => {
              listener = undefined;
            },
          };
        },
      },
    },
  });
  const view = await mount(RecordingInbox, { compact: true });
  const labels = () =>
    view
      .find("Label")
      .map(({ children }) => children)
      .join(" ");
  try {
    assert.equal(labels(), "");
    items = [
      { id: "synthetic-ready", state: "ready" },
      { id: "synthetic-expired", state: "unavailable" },
    ];
    await act(async () => listener());
    assert.match(labels(), /audio share is available/);
    assert.match(labels(), /couldn’t open this temporary audio share/);
    assert.doesNotMatch(labels(), /synthetic-(ready|expired)/);
    await act(async () => view.find("Action")[1].onPress());
    assert.deepEqual(removed, ["synthetic-expired"]);
    assert.match(labels(), /audio share is available/);
    assert.doesNotMatch(labels(), /couldn’t open this temporary audio share/);
  } finally {
    await view.close();
  }
  assert.equal(listener, undefined);
});

test("an inbox failure shows and logs a safe code, not the raw error", async () => {
  const RecordingInbox = screen("RecordingInbox", {
    "./RecordingReview": { RecordingReview: "RecordingReview" },
    "./RecordingPlayback": { RecordingPlayback: "RecordingPlayback" },
    "./recordingShares": {
      recordingShares: {
        snapshot: async () => {
          throw Object.assign(new Error("synthetic private text"), { code: "E_SYNTHETIC" });
        },
        discard: async () => {},
        subscribe: () => ({ remove: () => {} }),
      },
    },
  });
  const warn = console.warn;
  const logged = [];
  console.warn = (...args) => logged.push(args);
  let view;
  try {
    view = await mount(RecordingInbox, {});
    const shown = JSON.stringify(view.find("Label").map(({ children }) => children));
    assert.match(shown, /E_SYNTHETIC/);
    assert.doesNotMatch(shown, /synthetic private text/);
    assert.deepEqual(logged, [["Sailfold audio inbox diagnostic", { operation: "snapshot", code: "E_SYNTHETIC" }]]);
  } finally {
    console.warn = warn;
    await view?.close();
  }
});

// The text below the drafts when upload is off: a failed check and a refusal must not read the same.
async function uploadAccessText(recordingFeatures) {
  const RecordingInbox = screen("RecordingInbox", {
    "./RecordingReview": { RecordingReview: "RecordingReview" },
    "./RecordingPlayback": { RecordingPlayback: "RecordingPlayback" },
    "./recordingShares": {
      recordingShares: {
        snapshot: async () => ({ drafts: [{ id: "synthetic-ready", state: "ready" }], full: false }),
        discard: async () => {},
        subscribe: () => ({ remove: () => {} }),
        uploadSource: async () => undefined,
      },
    },
  });
  const view = await mount(RecordingInbox, { gateway: { recordingFeatures, has: () => false } });
  try {
    return view.find("Label").map(({ children }) => [children].flat().join("")).join(" ");
  } finally {
    await view.close();
  }
}

test("a failed upload access check says it could not be checked, without the raw error", async () => {
  const warn = console.warn;
  console.warn = () => {};
  try {
    const shown = await uploadAccessText(async () => {
      throw new Error("synthetic private text");
    });
    assert.match(shown, /Recording upload access could not be checked\. Sailfold could not finish the request\./);
    assert.doesNotMatch(shown, /not available for this sign-in|synthetic private text/);
  } finally {
    console.warn = warn;
  }
});

test("a sign-in without upload access says upload is not available", async () => {
  const shown = await uploadAccessText(async () => ({ upload: false, playback: false }));
  assert.match(shown, /Recording upload is not available for this sign-in\./);
  assert.doesNotMatch(shown, /could not be checked/);
});

// Both ways a draft is removed: the member discards it, or saving a recording clears it.
for (const [operation, from, review, remove] of [
  ["discard", "the draft", false, (view) => view.find("Action").find(({ title }) => title === "Discard draft").onPress()],
  ["discard", "the review", true, (view) => view.find("RecordingReview")[0].discard()],
  ["save-discard", "the review", true, (view) => view.find("RecordingReview")[0].saved("Synthetic saved.")],
]) {
  test(`a failed ${operation} from ${from} shows and logs a safe code`, async () => {
    const RecordingInbox = screen("RecordingInbox", {
      "./RecordingReview": { RecordingReview: "RecordingReview" },
      "./RecordingPlayback": { RecordingPlayback: "RecordingPlayback" },
      "./recordingShares": {
        recordingShares: {
          snapshot: async () => ({ drafts: [{ id: "synthetic-ready", state: "ready" }], full: false }),
          discard: async () => {
            throw Object.assign(new Error("synthetic private text"), { code: "E_SYNTHETIC" });
          },
          subscribe: () => ({ remove: () => {} }),
          uploadSource: async () => undefined,
        },
      },
    });
    const warn = console.warn;
    const logged = [];
    console.warn = (...args) => logged.push(args);
    let view;
    try {
      view = await mount(RecordingInbox, {
        gateway: { recordingFeatures: async () => ({ upload: review, playback: false }), has: () => false },
      });
      await act(async () => remove(view));
      const shown = view.find("Label").map(({ children }) => [children].flat().join("")).join(" ");
      assert.match(shown, /\(code E_SYNTHETIC\)/);
      assert.doesNotMatch(shown, /synthetic private text/);
      assert.deepEqual(logged, [["Sailfold audio inbox diagnostic", { operation, code: "E_SYNTHETIC" }]]);
    } finally {
      console.warn = warn;
      await view?.close();
    }
  });
}
