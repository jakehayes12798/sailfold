import { addBatch, drainBatches, maxQueuedBatches, readBatches, type QueueFormat, type UploadQueueStore } from "./durableQueue.ts";
import { GatewayError } from "./gateway.ts";
import type { HealthSource } from "./healthSources.ts";
import type { HealthBatch } from "./healthSync.ts";

export { maxQueuedBatches, type UploadQueueStore };

const uuid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;

/** One health kind's queue: batches are identified by their id. Seven days per batch makes the limit several months of offline use. */
function format(source: HealthSource): QueueFormat<HealthBatch> {
  const unreadable = () => new GatewayError(
    "The saved " + source.noun +
      " uploads on this phone could not be read. Discard the pending uploads in Devices, then sync again.",
  );
  return {
    unreadable,
    full: () => new GatewayError(
      "This phone already holds " + maxQueuedBatches +
        " " + source.noun + " uploads that the home server has not accepted. Reconnect to the home server and retry, or discard the pending uploads in Devices.",
    ),
    same: (queued, next) => queued.batchId === next.batchId,
    parse: (entry) => {
      if (
        entry.sourceSystem !== "health_connect" || entry.collectorVersion !== source.collectorVersion ||
        typeof entry.batchId !== "string" || !uuid.test(entry.batchId)
      ) throw unreadable();
      return {
        sourceSystem: "health_connect",
        collectorVersion: source.collectorVersion,
        batchId: entry.batchId,
        items: source.items(entry.items),
      };
    },
  };
}

/** Reads one kind's saved queue. */
export const readQueue = (store: UploadQueueStore, source: HealthSource, account: string) =>
  readBatches(store, format(source), account);

/** Saves a batch before upload. Repeating the call after a crash adds nothing. */
export const enqueueBatch = (store: UploadQueueStore, source: HealthSource, account: string, batch: HealthBatch) =>
  addBatch(store, format(source), account, batch);

/** Counts the batches waiting for delivery. */
export async function queuedCount(store: UploadQueueStore, source: HealthSource, account: string) {
  return (await readQueue(store, source, account)).length;
}

/** Deletes every saved batch for the account. */
export async function discardQueue(store: UploadQueueStore, account: string) {
  await store.save(account, null);
}

/** Sends one kind's queued batches oldest first. */
export const drainQueue = (
  store: UploadQueueStore,
  source: HealthSource,
  account: string,
  send: (batch: HealthBatch) => Promise<void>,
) => drainBatches(store, format(source), account, send);
