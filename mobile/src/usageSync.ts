import { addBatch, drainBatches, maxQueuedBatches, readBatches, type QueueFormat, type UploadQueueStore } from "./durableQueue.ts";
import { GatewayError, object, rows, type Gateway } from "./gateway.ts";
import { requireCurrent } from "./healthSync.ts";

export type AppUsageTotal = { package: string; seconds: number; label?: string; category?: string };
export type UsageDay = {
  date: string;
  start: string;
  end: string;
  complete: boolean;
  totalSeconds: number;
  apps: AppUsageTotal[];
};
export type UsageBatch = {
  sourceSystem: "android_usage_stats";
  collectorVersion: string;
  deviceId: string;
  usageAccess: "granted" | "revoked";
  collectedAt: string;
  timeZone: string;
  days: UsageDay[];
};

export const usageCollectorVersion = "mobile-usage-1";
const noun = "app usage";

/** The native module's usage functions. */
export type UsageBridge = {
  inspectUsage(account: string): Promise<{ granted: boolean; registered: boolean }>;
  openUsageAccess(): Promise<void>;
  /** Returns the current upload. With access off it carries no days and says so. */
  collectUsage(account: string): Promise<unknown>;
  resetUsageDevice(account: string): Promise<void>;
  loadUsageQueue(account: string): Promise<string | null>;
  saveUsageQueue(account: string, value: string | null): Promise<void>;
};

const invalid = () => new GatewayError(
  "The Android collector produced an invalid app usage report. Discard the pending uploads and try again. If it repeats, update Sailfold.",
);
const uuid = /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i;
const timestamp = /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d$/;
const packageName = /^[A-Za-z]\w*(\.\w+)*$/;

const text = (value: unknown, maximum: number): value is string =>
  typeof value === "string" && value.trim().length > 0 && value.length <= maximum &&
  !/[\u0000-\u001f\u007f-\u009f]/.test(value);
const count = (value: unknown): value is number =>
  typeof value === "number" && Number.isSafeInteger(value) && value >= 0;

/** Validates a report from the collector or the saved queue and returns a copy holding only the fields that are sent. */
export function usageBatch(value: unknown): UsageBatch {
  const report = object(value);
  const { deviceId, usageAccess, collectedAt, timeZone } = report;
  if (
    report.sourceSystem !== "android_usage_stats" || report.collectorVersion !== usageCollectorVersion ||
    typeof deviceId !== "string" || !uuid.test(deviceId) ||
    (usageAccess !== "granted" && usageAccess !== "revoked") ||
    typeof collectedAt !== "string" || !timestamp.test(collectedAt) || !text(timeZone, 64)
  ) throw invalid();
  const days = rows(report.days).map((day): UsageDay => {
    const { date, start, end, complete, totalSeconds } = day;
    if (
      typeof date !== "string" || !/^\d{4}-\d\d-\d\d$/.test(date) ||
      typeof start !== "string" || !timestamp.test(start) || !start.startsWith(date) ||
      typeof end !== "string" || !timestamp.test(end) || typeof complete !== "boolean" || !count(totalSeconds)
    ) throw invalid();
    const apps = rows(day.apps).map((app): AppUsageTotal => {
      if (
        typeof app.package !== "string" || app.package.length > 255 || !packageName.test(app.package) ||
        !count(app.seconds) || app.seconds < 1 || app.seconds > totalSeconds ||
        (app.label !== undefined && !text(app.label, 100)) ||
        (app.category !== undefined && !text(app.category, 20))
      ) throw invalid();
      return {
        package: app.package,
        seconds: app.seconds,
        ...(app.label === undefined ? {} : { label: app.label as string }),
        ...(app.category === undefined ? {} : { category: app.category as string }),
      };
    });
    if (apps.length > 500) throw invalid();
    return { date, start, end, complete, totalSeconds, apps };
  });
  if (days.length > 31 || (usageAccess === "revoked" && days.length > 0)) throw invalid();
  return {
    sourceSystem: "android_usage_stats",
    collectorVersion: usageCollectorVersion,
    deviceId,
    usageAccess,
    collectedAt,
    timeZone,
    days,
  };
}

/**
 * The offline queue. The server replaces a day only with a newer collection, so a queued report whose days are all in a
 * newer one has nothing left to send and is dropped.
 */
const queueFormat: QueueFormat<UsageBatch> = {
  parse: usageBatch,
  same: (queued, next) => queued.deviceId === next.deviceId && queued.collectedAt === next.collectedAt,
  replaces: (next, queued) =>
    queued.deviceId === next.deviceId &&
    queued.days.every((day) => next.days.some((newer) => newer.date === day.date)),
  unreadable: () => new GatewayError(
    "The saved app usage uploads on this phone could not be read. Discard the pending uploads in Devices, then sync again.",
  ),
  full: () => new GatewayError(
    "This phone already holds " + maxQueuedBatches +
      " app usage uploads that the home server has not accepted. Reconnect to the home server and retry, or discard the pending uploads in Devices.",
  ),
};

export const usageQueue = (bridge: UsageBridge): UploadQueueStore => ({
  load: (account) => bridge.loadUsageQueue(account),
  save: (account, value) => bridge.saveUsageQueue(account, value),
});

type UsageGateway = Pick<Gateway, "importAppUsage">;

/** Delivers every saved report, oldest first. */
export async function deliverUsage(gateway: UsageGateway, bridge: UsageBridge, account: string, current: () => boolean) {
  requireCurrent(current, noun);
  const result = await drainBatches(usageQueue(bridge), queueFormat, account, async (batch) => {
    const receipt = object(await gateway.importAppUsage(batch, async () => requireCurrent(current, noun)));
    const counts = [receipt.added, receipt.updated, receipt.skipped];
    if (receipt.rejected !== 0 || !counts.every(count) || (counts as number[]).reduce((a, b) => a + b, 0) !== batch.days.length)
      throw new GatewayError(
        "The home server returned an incomplete app usage sync receipt. Reopen Devices and retry the same sync.",
      );
  });
  if (result.failure) throw result.failure;
  return result.sent === 0 ? "No saved app usage uploads were waiting." : "App usage sync finished.";
}

/** Collects, saves the report durably, then delivers the queue. A failed delivery leaves it queued for a retry. */
export async function syncUsage(gateway: UsageGateway, bridge: UsageBridge, account: string, current: () => boolean) {
  requireCurrent(current, noun);
  const batch = usageBatch(await bridge.collectUsage(account));
  requireCurrent(current, noun);
  await addBatch(usageQueue(bridge), queueFormat, account, batch);
  const delivered = await deliverUsage(gateway, bridge, account, current);
  if (batch.usageAccess === "revoked") return "Usage Access is off. The home server was told; nothing was collected.";
  return batch.days.length === 0
    ? "Android had no usage history to send. Use the phone for a while, then sync again."
    : delivered;
}

/** Counts the saved reports waiting for delivery. */
export async function queuedUsage(bridge: UsageBridge, account: string) {
  return (await readBatches(usageQueue(bridge), queueFormat, account)).length;
}
