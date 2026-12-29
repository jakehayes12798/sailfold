import assert from "node:assert/strict";
import { test } from "node:test";
import { discardQueue } from "../../mobile/src/durableQueue.ts";
import { Gateway, RequestOutcomeUnknown } from "../../mobile/src/gateway.ts";
import { deliverQueue, healthCollector, syncSummaries } from "../../mobile/src/healthSync.ts";
import { heartRateSource, sleepSource, stepSource, workoutSource } from "../../mobile/src/healthSources.ts";
import {
  drainQueue, enqueueBatch, maxQueuedBatches, queuedCount, readQueue,
} from "../../mobile/src/uploadQueue.ts";
import { mobileModule, mount } from "./screen.mjs";

function memoryStore(initial = new Map()) {
  return {
    saved: initial,
    async load(account) { return initial.get(account) ?? null; },
    async save(account, value) { value === null ? initial.delete(account) : initial.set(account, value); },
  };
}

const checkpoint = "synthetic-day-window";
const batchId = "11111111-1111-4111-8111-111111111111";
const receipt = { ingestRunId: batchId, added: 1, updated: 0, skipped: 0, rejected: 0 };
const item = {
  kind: "steps",
  sourceKey: "steps:2030-01-01",
  dataOrigin: "app.sailfold.mobile",
  start: "2030-01-01T00:00:00+00:00",
  end: "2030-01-02T00:00:00+00:00",
  total: { value: 75, unit: "steps" },
};
const pending = { checkpoint, batchId, items: [item] };

// The step collector over a fake native adapter and a queue.
const steps = (adapter, queue) => ({ source: stepSource, queue, ...adapter });

test("an interrupted upload replays the identical saved batch after a restart and clears the queue after a verified receipt", async () => {
  let saved;
  let shouldFail = true;
  let permissionChecks = 0;
  const payloads = [];
  const adapter = {
    async prepare() { return saved ??= pending; },
    async confirm() { permissionChecks++; },
    async finish(_account, marker) { assert.equal(marker, saved.checkpoint); saved = undefined; },
  };
  const gateway = {
    async importHealthSummaries(batch, guard) {
      await guard();
      payloads.push(batch);
      if (shouldFail) throw new RequestOutcomeUnknown("Synthetic network loss.");
      return receipt;
    },
  };
  const disk = memoryStore();
  await assert.rejects(syncSummaries(gateway, steps(adapter, disk), "synthetic account", () => true), /network loss/);
  assert.equal(saved, undefined, "the collector checkpoint is released once the batch is durably queued");
  assert.equal(await queuedCount(disk, stepSource, "synthetic account"), 1);

  // A new process sees only what is on disk.
  const restarted = memoryStore(disk.saved);
  shouldFail = false;
  assert.match(await deliverQueue(gateway, steps(adapter, restarted), "synthetic account", () => true), /finished/);
  assert.deepEqual(payloads[0], payloads[1]);
  assert.equal(await queuedCount(restarted, stepSource, "synthetic account"), 0);
  assert.equal(disk.saved.size, 0);
  assert.equal(permissionChecks, 2);
});

test("saving the same batch twice, as after a crash before the checkpoint was cleared, queues it once", async () => {
  const disk = memoryStore();
  const batch = { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [item] };
  await enqueueBatch(disk, stepSource, "a", batch);
  await enqueueBatch(disk, stepSource, "a", batch);
  assert.equal(await queuedCount(disk, stepSource, "a"), 1);
  assert.equal(await queuedCount(disk, stepSource, "b"), 0, "another account sees nothing");
});

test("a failed batch stops the drain, keeps order, and later batches are not sent ahead of it", async () => {
  const disk = memoryStore();
  const second = { ...pending, batchId: "22222222-2222-4222-8222-222222222222" };
  await enqueueBatch(disk, stepSource, "a", { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [item] });
  await enqueueBatch(disk, stepSource, "a", { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId: second.batchId, items: [item] });
  const sent = [];
  const result = await drainQueue(disk, stepSource, "a", async (batch) => {
    sent.push(batch.batchId);
    if (batch.batchId === batchId) throw new Error("synthetic server error");
  });
  assert.deepEqual(sent, [batchId]);
  assert.equal(result.remaining, 2);
  assert.match(result.failure.message, /synthetic server error/);
  const next = await drainQueue(disk, stepSource, "a", async (batch) => { sent.push(batch.batchId); });
  assert.deepEqual(sent, [batchId, batchId, second.batchId]);
  assert.equal(next.sent, 2);
  assert.equal(await queuedCount(disk, stepSource, "a"), 0);
});

test("a crash after one batch is delivered does not resend it", async () => {
  const disk = memoryStore();
  for (const id of [batchId, "22222222-2222-4222-8222-222222222222"])
    await enqueueBatch(disk, stepSource, "a", { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId: id, items: [item] });
  const sent = [];
  await drainQueue(disk, stepSource, "a", async (batch) => {
    sent.push(batch.batchId);
    if (sent.length === 2) throw new Error("synthetic crash");
  });
  assert.deepEqual(sent, [batchId, "22222222-2222-4222-8222-222222222222"]);
  assert.equal(await queuedCount(disk, stepSource, "a"), 1);
});

test("a damaged or tampered saved queue is refused with a recovery step and can be discarded", async () => {
  const bad = [
    "not json",
    JSON.stringify({ version: 2, batches: [] }),
    JSON.stringify({ version: 1, batches: [{ sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId: "nope", items: [item] }] }),
    JSON.stringify({ version: 1, batches: [{ sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [{ ...item, dataOrigin: "other.app" }] }] }),
  ];
  for (const text of bad) {
    const disk = memoryStore(new Map([["a", text]]));
    await assert.rejects(readQueue(disk, stepSource, "a"), /could not be read\. Discard the pending uploads/);
    await assert.rejects(drainQueue(disk, stepSource, "a", async () => assert.fail("must not send")), /could not be read/);
    await discardQueue(disk, "a");
    assert.equal(await queuedCount(disk, stepSource, "a"), 0);
  }
});

test("a full queue refuses another batch and says how to recover", async () => {
  const disk = memoryStore();
  for (let i = 0; i < maxQueuedBatches; i++)
    await enqueueBatch(disk, stepSource, "a", { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId: "00000000-0000-4000-8000-" + String(i).padStart(12, "0"), items: [item] });
  await assert.rejects(
    enqueueBatch(disk, stepSource, "a", { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [item] }),
    /already holds 20 step uploads.*discard/,
  );
  assert.equal(await queuedCount(disk, stepSource, "a"), maxQueuedBatches);
});

test("stale account, revoked permission, malformed data, and incomplete receipt never lose or corrupt queued data", async () => {
  let active = true;
  let permit = true;
  let drafted = pending;
  let send = 0;
  const adapter = {
    async prepare() { return drafted; },
    async confirm() {
      if (!permit) throw Error("Synthetic permission revoked");
    },
    async finish() {},
  };
  const gateway = {
    async importHealthSummaries(_batch, guard) {
      await guard();
      send++;
      return { ...receipt, added: 2 };
    },
  };
  const disk = memoryStore();
  active = false;
  await assert.rejects(syncSummaries(gateway, steps(adapter, disk), "example", () => active), /account or screen changed/);
  assert.equal(await queuedCount(disk, stepSource, "example"), 0);
  active = true;
  drafted = { ...pending, items: [{ ...item, total: { value: -1, unit: "steps" } }] };
  await assert.rejects(syncSummaries(gateway, steps(adapter, disk), "example", () => active), /invalid step summary/);
  assert.equal(await queuedCount(disk, stepSource, "example"), 0, "malformed collector output is never saved");
  drafted = pending;
  permit = false;
  await assert.rejects(syncSummaries(gateway, steps(adapter, disk), "example", () => active), /verify step access/);
  assert.equal(await queuedCount(disk, stepSource, "example"), 1, "revoked permission keeps the batch but sends nothing");
  assert.equal(send, 0);
  permit = true;
  await assert.rejects(deliverQueue(gateway, steps(adapter, disk), "example", () => active), /incomplete step sync receipt/);
  assert.equal(send, 1);
  assert.equal(await queuedCount(disk, stepSource, "example"), 1, "an incomplete receipt keeps the batch for a retry");
});

test("the upload uses the configured gateway route after rechecking consent", async () => {
  const request = [];
  let refreshed = false;
  const gateway = new Gateway(
    "https://gateway.example.invalid",
    async () => { refreshed = true; return "synthetic"; },
    async (url, options) => {
      request.push({ url, options });
      return new Response(JSON.stringify(receipt), { headers: { "Content-Type": "application/json" } });
    },
    () => assert.fail("Unexpected session invalidation"),
  );
  const batch = { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [item] };
  const result = await gateway.importHealthSummaries(batch, async () => assert.equal(refreshed, true));
  assert.deepEqual(result, receipt);
  assert.equal(request[0].url, "https://gateway.example.invalid/api/v1/health/connect/import");
  assert.equal(request[0].options.redirect, "error");
  assert.equal(request[0].options.credentials, "omit");
  assert.equal(request[0].options.headers.Authorization, "Bearer synthetic");
  assert.deepEqual(JSON.parse(request[0].options.body), batch);
});

test("an expired permission check cannot send the upload", async (context) => {
  context.mock.timers.enable({ apis: ["setTimeout"] });
  const check = Promise.withResolvers();
  const gateway = new Gateway(
    "https://gateway.example.invalid",
    async () => "synthetic",
    async () => assert.fail("A timed-out upload must not send"),
    () => assert.fail("Unexpected session invalidation"),
  );
  const batch = { sourceSystem: "health_connect", collectorVersion: "mobile-steps-1", batchId, items: [item] };
  const attempt = gateway.importHealthSummaries(batch, () => check.promise);
  context.mock.timers.tick(15000);
  check.resolve();
  await assert.rejects(attempt, /timed out before it could be sent/);
});

test("opening the Android card never collects or uploads without an explicit tap", async () => {
  let prepared = 0;
  let uploaded = 0;
  let disk = null;
  const { HealthSummaries } = mobileModule("HealthSummaries.android.tsx", {
    expo: { requireOptionalNativeModule: () => ({
      inspectHealthSync: async (kind) => ({ available: true, granted: kind === "steps", pending: false }),
      prepareHealthSync: async () => { prepared++; return pending; },
      confirmHealthRead: async () => {},
      finishHealthSync: async () => {},
      loadUploadQueue: async (kind) => kind === "steps" ? disk : null,
      saveUploadQueue: async (_kind, _account, value) => { disk = value; },
    }) },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
  });
  const view = await mount(HealthSummaries, {
    gateway: {
      origin: "https://gateway.example.invalid",
      async importHealthSummaries(_batch, guard) { await guard(); uploaded++; return receipt; },
    },
    member: "example member",
  });
  try {
    assert.equal(prepared, 0);
    assert.equal(uploaded, 0);
    await view.press("Sync last 7 days");
    assert.equal(prepared, 1);
    assert.equal(uploaded, 1);
    assert.equal(disk, null, "a delivered batch leaves the saved queue empty");
  } finally {
    await view.close();
  }
});

test("an offline sync leaves a saved upload that the card offers to send, then discard clears", async () => {
  let disk = null;
  let online = false;
  const { HealthSummaries } = mobileModule("HealthSummaries.android.tsx", {
    expo: { requireOptionalNativeModule: () => ({
      inspectHealthSync: async (kind) => ({ available: true, granted: kind === "steps", pending: false }),
      prepareHealthSync: async () => pending,
      confirmHealthRead: async () => {},
      finishHealthSync: async () => {},
      loadUploadQueue: async (kind) => kind === "steps" ? disk : null,
      saveUploadQueue: async (_kind, _account, value) => { disk = value; },
    }) },
    "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
  });
  const view = await mount(HealthSummaries, {
    gateway: {
      origin: "https://gateway.example.invalid",
      async importHealthSummaries(_batch, guard) {
        await guard();
        if (!online) throw new RequestOutcomeUnknown("Synthetic network loss.");
        return receipt;
      },
    },
    member: "example member",
  });
  try {
    await view.press("Sync last 7 days");
    assert.notEqual(disk, null, "the batch is on disk although the upload failed");
    await view.press("Send saved uploads");
    assert.notEqual(disk, null);
    online = true;
    await view.press("Send saved uploads");
    assert.equal(disk, null);
  } finally {
    await view.close();
  }
});

const nap = {
  kind: "sleep",
  sourceKey: "synthetic-nap",
  dataOrigin: "com.example.tracker",
  start: "2030-01-01T13:00:00-05:00",
  end: "2030-01-01T13:25:00-05:00",
  total: { value: 1500, unit: "s" },
};
const night = {
  ...nap,
  sourceKey: "synthetic-night",
  start: "2029-12-31T23:00:00-05:00",
  end: "2030-01-01T06:30:00-05:00",
  total: { value: 27000, unit: "s" },
};

/** A native module over in-memory checkpoints and queues, with per-kind access. */
function fakeBridge(drafts, granted = new Set(Object.keys(drafts))) {
  const queues = new Map();
  const checkpoints = new Map();
  return {
    queues,
    checkpoints,
    granted,
    inspectHealthSync: async (kind) => ({ available: true, granted: granted.has(kind), pending: checkpoints.has(kind) }),
    requestHealthRead: async () => false,
    prepareHealthSync: async (kind) => {
      if (!checkpoints.has(kind)) checkpoints.set(kind, drafts[kind]);
      return checkpoints.get(kind);
    },
    confirmHealthRead: async (kind, details) => {
      if (!granted.has(kind) || details.some((name) => ["resting", "distance", "energy"].includes(name) && !granted.has(name)))
        throw Error("Synthetic revoked");
    },
    finishHealthSync: async (kind) => { checkpoints.delete(kind); },
    loadUploadQueue: async (kind) => queues.get(kind) ?? null,
    saveUploadQueue: async (kind, _account, value) => { value === null ? queues.delete(kind) : queues.set(kind, value); },
  };
}

test("sleep sessions upload with their source identity and offsets, and stage data never leaves the phone", async () => {
  const bridge = fakeBridge({ sleep: { checkpoint, batchId, items: [{ ...night, stages: ["synthetic"] }, nap] } });
  const sent = [];
  const gateway = {
    async importHealthSummaries(batch, guard) {
      await guard();
      sent.push(batch);
      return { ...receipt, added: batch.items.length };
    },
  };
  await syncSummaries(gateway, healthCollector(bridge, sleepSource), "a", () => true);
  assert.deepEqual(sent, [{ sourceSystem: "health_connect", collectorVersion: "mobile-sleep-1", batchId, items: [night, nap] }]);
});

test("invalid sleep output is refused before it is saved or sent", async () => {
  const bad = [
    [{ ...nap, kind: "steps" }],
    [{ ...nap, sourceKey: " " }],
    [{ ...nap, dataOrigin: "nodots" }],
    [{ ...nap, end: nap.start }],
    [{ ...nap, start: "2030-01-01T13:00:00" }],
    [{ ...nap, total: { value: 25, unit: "min" } }],
    [{ ...nap, total: { value: -1, unit: "s" } }],
    [nap, nap],
    Array.from({ length: 501 }, (_, i) => ({ ...nap, sourceKey: "s" + i })),
  ];
  for (const items of bad) {
    const bridge = fakeBridge({ sleep: { checkpoint, batchId, items } });
    await assert.rejects(
      syncSummaries(
        { importHealthSummaries: async () => assert.fail("must not send") },
        healthCollector(bridge, sleepSource), "a", () => true,
      ),
      /invalid sleep summary\. Discard the pending sync/,
    );
    assert.equal(bridge.queues.size, 0);
  }
});

const day = {
  kind: "heart_rate",
  sourceKey: "heart_rate:2030-01-01",
  dataOrigin: "app.sailfold.mobile",
  start: "2030-01-01T00:00:00+00:00",
  end: "2030-01-02T00:00:00+00:00",
  minimum: { value: 50, unit: "bpm" },
  resting: { value: 55, unit: "bpm" },
};

test("a heart rate day keeps only the statistics it has, never samples, and revoked resting access sends nothing", async () => {
  const bridge = fakeBridge(
    { heart_rate: { checkpoint, batchId, items: [{ ...day, samples: [{ value: 61 }] }] } },
    new Set(["heart_rate"]),
  );
  const sent = [];
  const gateway = {
    async importHealthSummaries(batch, guard) {
      await guard();
      sent.push(batch);
      return receipt;
    },
  };
  const collector = () => healthCollector(bridge, heartRateSource);
  await assert.rejects(syncSummaries(gateway, collector(), "a", () => true), /verify heart rate access/);
  assert.equal(sent.length, 0);
  bridge.granted.add("resting");
  await deliverQueue(gateway, collector(), "a", () => true);
  assert.deepEqual(sent, [{ sourceSystem: "health_connect", collectorVersion: "mobile-heart-rate-1", batchId, items: [day] }]);
});

test("invalid heart rate output is refused before it is saved or sent", async () => {
  const { minimum, resting, ...empty } = day;
  const bad = [
    [empty],
    [{ ...day, minimum: { value: 50, unit: "Hz" } }],
    [{ ...day, resting: { value: 55.5, unit: "bpm" } }],
    [{ ...day, sourceKey: "heart_rate:2030-01-02" }],
    [{ ...day, dataOrigin: "com.example.other" }],
    [day, day],
  ];
  for (const items of bad) {
    const bridge = fakeBridge({ heart_rate: { checkpoint, batchId, items } });
    await assert.rejects(
      syncSummaries(
        { importHealthSummaries: async () => assert.fail("must not send") },
        healthCollector(bridge, heartRateSource), "a", () => true,
      ),
      /invalid heart rate summary/,
    );
    assert.equal(bridge.queues.size, 0);
  }
});

const run = {
  ...nap,
  kind: "workout",
  sourceKey: "synthetic-run",
  activity: { system: "urn:android:health-connect:exercise-type", code: "56", display: "running" },
  distance: { value: 4012.5, unit: "m" },
};

test("a workout keeps its source activity coding and no route, and missing energy stays absent", async () => {
  const bridge = fakeBridge(
    { workout: { checkpoint, batchId, items: [{ ...run, route: [{ latitude: 0, longitude: 0 }] }] } },
    new Set(["workout"]),
  );
  const sent = [];
  const gateway = {
    async importHealthSummaries(batch, guard) {
      await guard();
      sent.push(batch);
      return receipt;
    },
  };
  const collector = () => healthCollector(bridge, workoutSource);
  await assert.rejects(syncSummaries(gateway, collector(), "a", () => true), /verify workout access/);
  assert.equal(sent.length, 0, "revoked distance access sends nothing");
  bridge.granted.add("distance");
  await deliverQueue(gateway, collector(), "a", () => true);
  assert.deepEqual(sent, [{ sourceSystem: "health_connect", collectorVersion: "mobile-workout-1", batchId, items: [run] }]);
});

test("invalid workout output is refused before it is saved or sent", async () => {
  const bad = [
    [{ ...run, activity: undefined }],
    [{ ...run, activity: { ...run.activity, system: "urn:synthetic:other" } }],
    [{ ...run, activity: { ...run.activity, code: "run" } }],
    [{ ...run, distance: { value: -1, unit: "m" } }],
    [{ ...run, energy: { value: 10, unit: "kJ" } }],
    [run, run],
  ];
  for (const items of bad) {
    const bridge = fakeBridge({ workout: { checkpoint, batchId, items } });
    await assert.rejects(
      syncSummaries(
        { importHealthSummaries: async () => assert.fail("must not send") },
        healthCollector(bridge, workoutSource), "a", () => true,
      ),
      /workout/,
    );
    assert.equal(bridge.queues.size, 0);
  }
});

// What each session or daily collector adds beyond steps, with the access a full item needs.
const collectors = [
  { source: sleepSource, draft: night, access: ["sleep"] },
  { source: heartRateSource, draft: day, access: ["heart_rate", "resting"] },
  { source: workoutSource, draft: run, access: ["workout", "distance"] },
];

for (const { source, draft, access } of collectors) {
  const { kind, noun } = source;

  test("an offline " + noun + " upload replays unchanged after a restart, and revoking " + noun + " access sends nothing and leaves steps working", async () => {
    const bridge = fakeBridge({
      [kind]: { checkpoint, batchId, items: [draft] },
      steps: { checkpoint, batchId: "33333333-3333-4333-8333-333333333333", items: [item] },
    }, new Set([...access, "steps"]));
    const sent = [];
    let online = false;
    const gateway = {
      async importHealthSummaries(batch, guard) {
        await guard();
        sent.push(batch);
        if (!online) throw new RequestOutcomeUnknown("Synthetic network loss.");
        return receipt;
      },
    };
    // A new collector over the same storage stands for the app after a restart.
    const collector = () => healthCollector(bridge, source);
    await assert.rejects(syncSummaries(gateway, collector(), "a", () => true), /network loss/);
    assert.equal(await queuedCount(collector().queue, source, "a"), 1);
    online = true;
    bridge.granted.delete(kind);
    await assert.rejects(deliverQueue(gateway, collector(), "a", () => true), new RegExp("verify " + noun + " access"));
    assert.equal(sent.length, 1, "revoked access sends nothing");
    assert.equal(await queuedCount(collector().queue, source, "a"), 1);
    await syncSummaries(gateway, healthCollector(bridge, stepSource), "a", () => true);
    assert.equal(sent.at(-1).collectorVersion, "mobile-steps-1");
    bridge.granted.add(kind);
    await deliverQueue(gateway, collector(), "a", () => true);
    assert.deepEqual(sent.at(-1), sent[0]);
    assert.deepEqual(sent[0].items, [draft]);
    assert.equal(bridge.queues.size, 0);
  });

  test("denied " + noun + " access is explained on its card and offers no sync", async () => {
    const bridge = fakeBridge({ [kind]: pending }, new Set());
    const { HealthSummaries } = mobileModule("HealthSummaries.android.tsx", {
      expo: { requireOptionalNativeModule: () => bridge },
      "./workspaceState": { useScreenSession: () => ({ ready: true, revision: 1 }) },
    });
    const view = await mount(HealthSummaries, {
      gateway: { origin: "https://gateway.example.invalid" },
      member: "example member",
    });
    try {
      assert.ok(view.find("Label").some((label) => String(label.children).includes("Access to " + noun + " data is off")));
      assert.ok(view.find("Action").every((action) => action.title.startsWith("Allow ")));
      await view.press("Allow " + noun + " access");
      const still = noun[0].toUpperCase() + noun.slice(1) + " access is still off";
      assert.ok(view.find("Label").some((label) => String(label.children).includes(still)));
      assert.equal(bridge.checkpoints.size + bridge.queues.size, 0, "nothing is collected or saved");
    } finally {
      await view.close();
    }
  });
}
