import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { test } from "node:test";
import { act, mobileModule, mount } from "./screen.mjs";

const React = createRequire(new URL("../../mobile/package.json", import.meta.url))("react");
const recordings = [{ id: "synthetic-recording", counterparty: "Synthetic Caller" }];

/** The playback screen with a synthetic player, a lock that can be changed and the list's actions rendered. */
async function playback(source = async (id) => ({ uri: "https://gateway.example.test/" + id })) {
  const player = {
    log: [],
    pause: () => player.log.push("pause"),
    replace: (next) => player.log.push(next ? "load " + next.uri : "unload"),
    play: () => player.log.push("play"),
  };
  const state = { status: {}, session: { ready: true, revision: 0 } };
  const { RecordingPlayback } = mobileModule("RecordingPlayback.android.tsx", {
    "expo-audio": { useAudioPlayer: () => player, useAudioPlayerStatus: () => state.status },
    "./workspaceState": { useScreenSession: () => state.session },
    "./gateway": { message: (error) => error.message, rows: (data) => data },
    "./Results": {
      Results: ({ project }) =>
        React.createElement(React.Fragment, null, ...project(recordings).map((item) => item.action)),
    },
  });
  const gateway = { has: () => false, recordingAudio: source };
  const view = await mount(RecordingPlayback, { gateway, refreshToken: 0 });
  return {
    player,
    state,
    view,
    gateway,
    titles: () => view.find("Action").map((props) => props.title),
    /** Renders again, as a lock, an account change or a player error does. */
    update: (props = {}) => view.update({ gateway, refreshToken: 0, ...props }),
  };
}

const loaded = "load https://gateway.example.test/synthetic-recording";

test("playing loads the recording with the session's source, and Stop unloads it", async () => {
  const screen = await playback();
  await screen.view.press("Play recording");
  assert.deepEqual(screen.player.log.slice(-2), [loaded, "play"]);
  await screen.view.press("Stop playback");
  assert.deepEqual(screen.player.log.slice(-2), ["pause", "unload"]);
  assert.deepEqual(screen.titles(), ["Play recording"]);
  screen.view.close();
});

for (const [change, apply] of [
  ["a lock", (screen) => ((screen.state.session = { ready: false, revision: 0 }), {})],
  ["a new session", (screen) => ((screen.state.session = { ready: true, revision: 1 }), {})],
  ["an account change", (screen) => ({ gateway: { ...screen.gateway } })],
]) {
  test(`${change} stops playback`, async () => {
    const screen = await playback();
    await screen.view.press("Play recording");
    screen.update(apply(screen));
    assert.deepEqual(screen.player.log.slice(-2), ["pause", "unload"]);
    assert.deepEqual(screen.titles(), ["Play recording"]);
    screen.view.close();
  });
}

test("a source that arrives after a lock or after leaving the screen is never played", async () => {
  for (const leave of [
    (screen) => {
      screen.state.session = { ready: false, revision: 0 };
      screen.update();
    },
    (screen) => screen.view.close(),
  ]) {
    let answer;
    const screen = await playback(() => new Promise((resolve) => (answer = resolve)));
    // Not `press`: that would hold act open until the source arrives.
    let pressed;
    await act(async () => {
      pressed = screen.view.find("Action")[0].onPress();
    });
    leave(screen);
    await act(async () => {
      answer({ uri: "https://gateway.example.test/late" });
      await pressed;
    });
    assert.ok(!screen.player.log.some((entry) => entry === "play" || entry.startsWith("load")), screen.player.log.join());
  }
});

test("a refused source and a player failure are both said", async () => {
  const refused = await playback(async () => {
    throw new Error("Synthetic refusal.");
  });
  await refused.view.press("Play recording");
  assert.deepEqual(refused.view.find("Label").map((props) => props.children), ["Synthetic refusal."]);
  refused.view.close();

  const broken = await playback();
  await broken.view.press("Play recording");
  broken.state.status = { error: "synthetic decoder failure" };
  broken.update();
  assert.match(broken.view.find("Label")[0].children, /couldn’t play this recording/);
  assert.deepEqual(broken.titles(), ["Play recording"]);
  broken.view.close();
});
