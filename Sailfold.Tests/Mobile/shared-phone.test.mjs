// What is kept, and for whom, on a phone that more than one member signs in to.
import assert from "node:assert/strict";
import { test } from "node:test";
import { act, mobileModule, mount, screen } from "./screen.mjs";
import * as gatewayModule from "../../mobile/src/gateway.ts";

const { GatewayError, SessionError, UnlockError } = gatewayModule;

function app(world) {
  return mobileModule("App.tsx", {
    "react-native": {
      Platform: { OS: "ios" },
      AppState: { currentState: "active", addEventListener: () => ({ remove() {} }) },
      useColorScheme: () => "light",
      ActivityIndicator: "ActivityIndicator",
      Image: "Image",
      ScrollView: "ScrollView",
      StatusBar: "StatusBar",
      View: "View",
      Text: "Text",
    },
    "expo-network": { useNetworkState: () => ({ isConnected: true }) },
    "react-native-safe-area-context": { SafeAreaProvider: "Provider", SafeAreaView: "SafeAreaView" },
    "./protection": { protect() {} },
    "./privacy": {
      enforcePrivacy: async () => "ready",
      createCapturePreference: () => async (allowed) => ({ allowed, safe: true }),
    },
    "./native": {
      client: {
        login: async () => {},
        member: async () => world.member,
        logout: async () => {},
        clear: async () => {},
        restore: async () => {},
        ended: async () => world.ended === true,
        gateway: (expired, _member, lock) => {
          world.expire = expired;
          world.lock = lock;
          return {
            connect: async () => {
              if (world.rejected) throw new SessionError();
            },
            close() {},
          };
        },
      },
      server: {
        address: () => "https://gateway.example.invalid",
        change: async () => {},
      },
    },
    "./pushState": {
      disablePush: async () => (world.pushHangs ? new Promise(() => {}) : world.log.push("push-off")),
      retryWithdrawal: async () => {},
    },
    "./recordingShares": {
      recordingShares: {
        clear: async () => {
          if (world.clearFails) throw new Error("Synthetic failure.");
          world.log.push("drafts-cleared");
        },
      },
    },
    "./Workspace": { Workspace: "Workspace" },
    "./SigningOut": { SigningOut: "SigningOut" },
    "./RecordingInbox": { RecordingInbox: () => null },
    "./captureSettings": {
      useCaptureSettings: () => ({ allowed: false, remembered: false, busy: false, error: "", change: async () => {} }),
    },
    "./preferences": { loadAppearance: async () => "system", storeAppearance: async () => {} },
    "../assets/icon.png": "icon",
  }).default;
}

async function signedIn() {
  const world = { log: [], member: "member-a" };
  const view = await mount(app(world), {});
  await view.press("Sign in");
  return { world, view };
}

test("signing out discards shared audio drafts", async () => {
  const { world, view } = await signedIn();
  try {
    await act(async () => view.find("Workspace")[0].logout());
    assert.ok(world.log.includes("drafts-cleared"));
  } finally {
    await view.close();
  }
});

test("a session that ended while the app was closed stops push and keeps shared audio", async () => {
  for (const [ended, log] of [[true, ["push-off"]], [false, []]]) {
    const world = { log: [], member: "member-a", ended };
    const view = await mount(app(world), {});
    try {
      await act(async () => {});
      assert.deepEqual(world.log, log);
    } finally {
      await view.close();
    }
  }
});

test("an expired session discards drafts and stops push", async () => {
  const { world, view } = await signedIn();
  try {
    await act(async () => world.expire("Synthetic expiry."));
    assert.deepEqual(world.log.toSorted(), ["drafts-cleared", "push-off"]);
  } finally {
    await view.close();
  }
});

test("a session rejected while connecting discards drafts and stops push", async () => {
  const world = { log: [], member: "member-a", rejected: true };
  const view = await mount(app(world), {});
  try {
    await view.press("Sign in");
    assert.deepEqual(world.log.toSorted(), ["drafts-cleared", "push-off"]);
  } finally {
    await view.close();
  }
});

test("another member signing in over a locked session starts without the drafts", async () => {
  const { world, view } = await signedIn();
  try {
    await act(async () => world.lock(new UnlockError().message));
    await view.press("Sign in again");
    assert.deepEqual(world.log, [], "the same member keeps their drafts");
    await act(async () => world.lock(new UnlockError().message));
    world.member = "member-b";
    await view.press("Sign in again");
    assert.deepEqual(world.log, ["drafts-cleared"]);
  } finally {
    await view.close();
  }
});

test("a new member is not let in while the last member's drafts cannot be discarded", async () => {
  const world = { log: [], member: "member-a" };
  const view = await mount(app(world), {});
  try {
    await view.press("Sign in");
    await act(async () => world.lock(new UnlockError().message));
    world.member = "member-b";
    world.clearFails = true;
    await view.press("Sign in again");
    assert.equal(view.find("Workspace").length, 0);
    assert.match(JSON.stringify(view.find("Label").map((label) => label.children)), /another member shared/);
    world.clearFails = false;
    await view.press("Try connecting again");
    assert.equal(view.find("Workspace").length, 1);
    assert.ok(world.log.includes("drafts-cleared"));
  } finally {
    await view.close();
  }
});

test("a push token that cannot be withdrawn does not hold up the next sign-in", async (context) => {
  const world = { log: [], member: "member-a", pushHangs: true };
  const view = await mount(app(world), {});
  try {
    await view.press("Sign in");
    await act(async () => world.expire("Synthetic expiry."));
    context.mock.timers.enable({ apis: ["setTimeout"] });
    const signingIn = view.press("Sign in again");
    for (let turn = 0; turn < 5; turn++) await new Promise((done) => setImmediate(done));
    context.mock.timers.tick(5000);
    await signingIn;
    context.mock.timers.reset();
    assert.equal(view.find("Workspace").length, 1);
  } finally {
    await view.close();
  }
});

test("pet list photos are dropped when the app leaves the screen", async () => {
  const view = await inSession("PictureCard", imageModules, {
    title: "Fixture cat",
    detail: "",
    placeholder: "No profile photo",
    load: async () => "data:image/jpeg;base64,/9j/",
  });
  try {
    assert.equal(view.find("Image").length, 1);
    await view.become({ ready: false });
    assert.equal(view.find("Image").length, 0);
    await view.become({ ready: true, revision: 1 });
    assert.equal(view.find("Image").length, 1);
  } finally {
    await view.close();
  }
});

test("changing the server address discards shared audio drafts", async () => {
  const world = { log: [], member: "member-a" };
  const view = await mount(app(world), {});
  try {
    await act(async () => view.find("ServerAddressForm")[0].change("https://other.example.invalid"));
    assert.deepEqual(world.log, ["drafts-cleared"]);
  } finally {
    await view.close();
  }
});

test("clearing the inbox discards every draft the phone holds", async () => {
  let drafts = [{ id: "first" }, { id: "second" }];
  const { recordingShares } = mobileModule("recordingShares.ts", {
    expo: {
      requireOptionalNativeModule: () => ({
        getRecordingShares: async () => ({ drafts, full: false }),
        discardRecordingShare: async (id) => {
          drafts = drafts.filter((draft) => draft.id !== id);
        },
        addListener: () => ({ remove() {} }),
      }),
    },
  });
  await recordingShares.clear();
  assert.deepEqual(drafts, []);
});

const photoId = "33333333-3333-4333-8333-333333333333";
const photos = mobileModule("photos.ts", { "./gateway": gatewayModule });

function photoServer(kind) {
  const world = { lost: false };
  world.gateway = {
    has: () => true,
    async call() {
      if (world.lost) throw new GatewayError("Synthetic refusal.");
      return [{ id: photoId, kind, fileName: "synthetic.jpg", caption: "Synthetic caption" }];
    },
    async photoContent() {
      return { type: "image/jpeg", bytes: new Uint8Array([255, 216, 255]) };
    },
  };
  return world;
}

/** Mounts a component whose screen session the test can change. */
async function inSession(name, dependencies, props) {
  const session = { ready: true, revision: 0 };
  const Component = screen(name, { ...dependencies, "./workspaceState": { useScreenSession: () => ({ ...session }) } });
  const view = await mount(Component, props);
  return {
    ...view,
    async become(next) {
      Object.assign(session, next);
      await view.update({ ...props });
      await act(async () => {});
    },
  };
}

const imageModules = {
  "react-native": { Image: "Image", View: "View", Text: "Text" },
  "./gateway": gatewayModule,
  "./photos": photos,
  "./photoPicker": { photoPicker: null },
  "./VideoPlayer": { VideoPlayer: "VideoPlayer" },
};

test("record photos are dropped when the app leaves the screen and when the list can no longer load", async () => {
  const world = photoServer("pet");
  const view = await inSession("RecordPhotos", imageModules, {
    gateway: world.gateway,
    target: { kind: "pet", recordId: photoId, title: "Fixture cat" },
    close() {},
  });
  const text = () => JSON.stringify(view.find("Label").map((label) => label.children));
  try {
    await view.press("View");
    assert.equal(view.find("Image").length, 1);
    await view.become({ ready: false });
    assert.equal(view.find("Image").length, 0);
    assert.doesNotMatch(text(), /Synthetic caption/);
    await view.become({ ready: true, revision: 1 });
    assert.match(text(), /Synthetic caption/);
    await view.press("View");
    world.lost = true;
    await view.become({ revision: 2 });
    assert.equal(view.find("Image").length, 0);
    assert.doesNotMatch(text(), /Synthetic caption/);
  } finally {
    await view.close();
  }
});

test("a profile photo is dropped when the app leaves the screen and when it can no longer load", async () => {
  const world = photoServer("profile");
  const view = await inSession("ProfilePhoto", imageModules, { gateway: world.gateway, subjectId: photoId });
  try {
    assert.equal(view.find("Image").length, 1);
    await view.become({ ready: false });
    assert.equal(view.find("Image").length, 0);
    await view.become({ ready: true, revision: 1 });
    assert.equal(view.find("Image").length, 1);
    world.lost = true;
    await view.become({ revision: 2 });
    assert.equal(view.find("Image").length, 0);
  } finally {
    await view.close();
  }
});

test("issued webhook values are forgotten once the screen is left, and can be shared together first", async () => {
  const shared = [];
  const view = await inSession(
    "AppEventSetup",
    {
      "react-native": { Text: "Text", Share: { share: async ({ message }) => shared.push(message) } },
      "./gateway": { message: (error) => error.message },
    },
    {
      gateway: {
        webhookGuide: async () => ({
          configured: false,
          addressTemplate: "https://gateway.example.test/api/webhooks/inbound/{token}",
          signatureAvailable: false,
          secretHeaderName: "X-Webhook-Secret",
          eventTypes: [],
          samples: [],
          steps: [],
        }),
        issueWebhook: async () => ({
          address: "https://gateway.example.test/api/webhooks/inbound/synthetic",
          secretHeader: "synthetic-secret",
          signingSecret: "synthetic-signing",
        }),
      },
      canWrite: true,
    },
  );
  const values = () => view.find("Text").map((text) => text.children);
  try {
    await view.press("Issue address and secrets");
    await view.press("Copy or share all");
    for (const value of ["inbound/synthetic", "synthetic-secret", "synthetic-signing"])
      assert.ok(shared[0].includes(value), value);
    await view.become({ ready: false });
    assert.ok(!values().includes("synthetic-secret"));
    await view.become({ ready: true, revision: 1 });
    assert.ok(!values().includes("synthetic-secret"));
    assert.ok(!values().includes("synthetic-signing"));
  } finally {
    await view.close();
  }
});

test("Health Connect refuses another member's phone and only the owner is offered the release", async () => {
  const released = [];
  let owner = "another";
  const refusal = () => {
    throw Object.assign(Error("refused"), { code: "ERR_PHONE_OTHER_ACCOUNT" });
  };
  const { HealthSummaries } = mobileModule("HealthSummaries.android.tsx", {
    expo: {
      requireOptionalNativeModule: () => ({
        inspectHealthSync: async (kind) => ({ available: true, granted: kind === "steps", pending: false }),
        prepareHealthSync: async () => refusal(),
        loadUploadQueue: async () => null,
        releasePhone: async (account) => (owner === "another" ? refusal() : released.push(account)),
      }),
    },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
  });
  let refreshes = 0;
  const view = await mount(HealthSummaries, {
    gateway: { origin: "https://gateway.example.invalid" },
    member: "example member",
    onReleased: () => refreshes++,
  });
  const text = () => JSON.stringify(view.find("Label").map((label) => label.children));
  try {
    await view.press("Sync last 7 days");
    assert.match(text(), /belongs to another Sailfold member/);
    await view.press("Release this phone");
    await view.press("Confirm release");
    assert.match(text(), /Only the member/);
    assert.deepEqual(released, []);
    owner = "mine";
    await view.press("Release this phone");
    assert.deepEqual(released, [], "nothing is released before confirming");
    await view.press("Confirm release");
    assert.equal(released.length, 1);
    assert.equal(refreshes, 1, "only a release that succeeded refreshes the other cards");
  } finally {
    await view.close();
  }
});
