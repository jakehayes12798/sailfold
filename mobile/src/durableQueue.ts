import { GatewayError, object, rows } from "./gateway.ts";

/** Durable per-account text storage behind a platform adapter (Android SharedPreferences today). */
export type UploadQueueStore = {
  load(account: string): Promise<string | null>;
  /** Saves the text, or removes the entry when `value` is null. Must resolve only after the write is durable. */
  save(account: string, value: string | null): Promise<void>;
};

/** What differs between the kinds of upload that wait in a queue. */
export type QueueFormat<Batch> = {
  /** Validates one saved entry and returns a clean copy; throws when it is damaged. */
  parse(entry: Record<string, unknown>): Batch;
  /** True when the new batch is already queued, so adding it again changes nothing. */
  same(queued: Batch, next: Batch): boolean;
  /** True when the new batch replaces everything the queued one would send. */
  replaces?(next: Batch, queued: Batch): boolean;
  unreadable(): GatewayError;
  full(): GatewayError;
};

/** Most batches kept per account. */
export const maxQueuedBatches = 20;

/** Reads the saved queue, validating every batch so a damaged or tampered entry is never sent. */
export async function readBatches<Batch>(
  store: UploadQueueStore,
  format: QueueFormat<Batch>,
  account: string,
): Promise<Batch[]> {
  const text = await store.load(account);
  if (text === null) return [];
  try {
    const saved = object(JSON.parse(text));
    if (saved.version !== 1) throw format.unreadable();
    return rows(saved.batches).map((entry) => format.parse(entry));
  } catch {
    throw format.unreadable();
  }
}

async function writeBatches<Batch>(store: UploadQueueStore, account: string, batches: Batch[]) {
  await store.save(account, batches.length ? JSON.stringify({ version: 1, batches }) : null);
}

/** Saves a batch before any upload is attempted and returns how many are waiting. */
export async function addBatch<Batch>(
  store: UploadQueueStore,
  format: QueueFormat<Batch>,
  account: string,
  batch: Batch,
) {
  const queued = await readBatches(store, format, account);
  if (queued.some((entry) => format.same(entry, batch))) return queued.length;
  const kept = queued.filter((entry) => !format.replaces?.(batch, entry));
  if (kept.length >= maxQueuedBatches) throw format.full();
  await writeBatches(store, account, [...kept, batch]);
  return kept.length + 1;
}

/**
 * Sends queued batches oldest first. A batch leaves the queue only after `send` resolves, so a crash,
 * timeout or lost response replays the identical batch; the gateway skips it as a duplicate. The first
 * failure stops the drain so later batches keep their order.
 */
export async function drainBatches<Batch>(
  store: UploadQueueStore,
  format: QueueFormat<Batch>,
  account: string,
  send: (batch: Batch) => Promise<void>,
) {
  let batches = await readBatches(store, format, account);
  let sent = 0;
  while (batches.length) {
    try {
      await send(batches[0]!);
    } catch (failure) {
      return { sent, remaining: batches.length, failure };
    }
    batches = batches.slice(1);
    await writeBatches(store, account, batches);
    sent++;
  }
  return { sent, remaining: 0, failure: undefined };
}

/** Deletes every saved batch for the account. */
export async function discardQueue(store: UploadQueueStore, account: string) {
  await store.save(account, null);
}
