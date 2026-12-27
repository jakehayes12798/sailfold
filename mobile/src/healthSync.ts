import { GatewayError, object, type Gateway } from "./gateway.ts";
import { reportInvalid, type HealthItem, type HealthKind, type HealthSource } from "./healthSources.ts";
import { drainQueue, enqueueBatch, type UploadQueueStore } from "./uploadQueue.ts";

export type HealthSyncStatus = { available: boolean; granted: boolean; pending: boolean };

/** The native module's health functions. Every one is scoped to a single kind. */
export type HealthBridge = {
  inspectHealthSync(kind: HealthKind, account: string): Promise<HealthSyncStatus>;
  requestHealthRead(kind: HealthKind): Promise<boolean>;
  prepareHealthSync(kind: HealthKind, account: string): Promise<unknown>;
  confirmHealthRead(kind: HealthKind, details: string[]): Promise<void>;
  finishHealthSync(kind: HealthKind, account: string, checkpoint: string | null): Promise<void>;
  loadUploadQueue(kind: HealthKind, account: string): Promise<string | null>;
  saveUploadQueue(kind: HealthKind, account: string, value: string | null): Promise<void>;
};

export type HealthBatch = {
  sourceSystem: "health_connect";
  collectorVersion: string;
  batchId: string;
  items: HealthItem[];
};

/** One kind's collector and saved uploads. */
export type HealthCollector = {
  source: HealthSource;
  inspect(account: string): Promise<HealthSyncStatus>;
  request(): Promise<boolean>;
  prepare(account: string): Promise<unknown>;
  /** Rechecks access for the kind and for each optional detail about to be sent. */
  confirm(details: string[]): Promise<void>;
  finish(account: string, checkpoint: string | null): Promise<void>;
  queue: UploadQueueStore;
};

export function healthCollector(bridge: HealthBridge, source: HealthSource): HealthCollector {
  const { kind } = source;
  return {
    source,
    inspect: (account) => bridge.inspectHealthSync(kind, account),
    request: () => bridge.requestHealthRead(kind),
    prepare: (account) => bridge.prepareHealthSync(kind, account),
    confirm: (details) => bridge.confirmHealthRead(kind, details),
    finish: (account, checkpoint) => bridge.finishHealthSync(kind, account, checkpoint),
    queue: {
      load: (account) => bridge.loadUploadQueue(kind, account),
      save: (account, value) => bridge.saveUploadQueue(kind, account, value),
    },
  };
}

const uuid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

function collect(source: HealthSource, value: unknown) {
  const pending = object(value);
  if (
    typeof pending.checkpoint !== "string" || !pending.checkpoint || pending.checkpoint.length > 200 ||
    typeof pending.batchId !== "string" || !uuid.test(pending.batchId)
  ) throw reportInvalid(source.noun);
  return { checkpoint: pending.checkpoint, batchId: pending.batchId, items: source.items(pending.items) };
}

export function requireCurrent(current: () => boolean, noun: string) {
  if (!current())
    throw new GatewayError(
      noun[0]!.toUpperCase() + noun.slice(1) +
        " sync paused because the active account or screen changed. Reopen Devices in the same account to retry.",
    );
}

/** Checks a gateway receipt against the number of items sent; throws a recoverable error if it is incomplete. */
export function verifyReceipt(value: unknown, sent: number, noun: string) {
  const receipt = object(value);
  const counts = [receipt.added, receipt.updated, receipt.skipped];
  if (
    typeof receipt.ingestRunId !== "string" || !uuid.test(receipt.ingestRunId) ||
    receipt.rejected !== 0 ||
    !counts.every((n) => typeof n === "number" && Number.isSafeInteger(n) && n >= 0) ||
    (counts as number[]).reduce((sum, count) => sum + count, 0) !== sent
  ) throw new GatewayError(
    "The home server returned an incomplete " + noun + " sync receipt. Reopen Devices and retry the same sync.",
  );
}

/**
 * Collects one batch, saves it in the durable upload queue, clears the collector checkpoint,
 * then tries to deliver the queue. A failed delivery leaves the frozen batch queued for a retry.
 */
export async function syncSummaries(
  gateway: Pick<Gateway, "importHealthSummaries">,
  collector: HealthCollector,
  account: string,
  current: () => boolean,
) {
  const { source } = collector;
  requireCurrent(current, source.noun);
  const { checkpoint, batchId, items } = collect(source, await collector.prepare(account));
  requireCurrent(current, source.noun);
  if (items.length === 0) {
    await collector.finish(account, checkpoint);
    return source.nothingFound;
  }
  await enqueueBatch(collector.queue, source, account, {
    sourceSystem: "health_connect",
    collectorVersion: source.collectorVersion,
    batchId,
    items,
  });
  await collector.finish(account, checkpoint);
  return deliverQueue(gateway, collector, account, current);
}

/** Delivers every queued batch of one kind in order. */
export async function deliverQueue(
  gateway: Pick<Gateway, "importHealthSummaries">,
  collector: HealthCollector,
  account: string,
  current: () => boolean,
) {
  const { source } = collector;
  requireCurrent(current, source.noun);
  const result = await drainQueue(collector.queue, source, account, async (batch) => {
    verifyReceipt(await gateway.importHealthSummaries(batch, async () => {
      requireCurrent(current, source.noun);
      try {
        await collector.confirm([...new Set(batch.items.flatMap((item) => Object.keys(item)))]);
      } catch {
        throw new GatewayError(
          "Android could not verify " + source.noun +
            " access. Check permissions in Health Connect and retry the pending sync.",
        );
      }
      requireCurrent(current, source.noun);
    }), batch.items.length, source.noun);
  });
  if (result.failure) throw result.failure;
  return result.sent === 0
    ? "No saved " + source.noun + " uploads were waiting."
    : source.noun[0]!.toUpperCase() + source.noun.slice(1) + " sync finished. Check recent records in the Health Lens.";
}
