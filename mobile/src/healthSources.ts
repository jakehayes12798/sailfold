import { GatewayError, object, rows } from "./gateway.ts";

export type HealthKind = "steps" | "sleep" | "heart_rate" | "workout";
export type Quantity<Unit extends string> = { value: number; unit: Unit };
const exerciseTypes = "urn:android:health-connect:exercise-type";

type Summary<Kind extends HealthKind> = {
  kind: Kind;
  sourceKey: string;
  dataOrigin: string;
  start: string;
  end: string;
};
export type StepItem = Summary<"steps"> & { total: Quantity<"steps"> };
export type SleepItem = Summary<"sleep"> & { total: Quantity<"s"> };
const rates = ["minimum", "mean", "maximum", "resting"] as const;
export type HeartRateItem = Summary<"heart_rate"> & Partial<Record<(typeof rates)[number], Quantity<"bpm">>>;
export type WorkoutItem = Summary<"workout"> & {
  total: Quantity<"s">;
  activity: { system: typeof exerciseTypes; code: string; display?: string };
  distance?: Quantity<"m">;
  energy?: Quantity<"kcal">;
};
export type HealthItem = StepItem | SleepItem | HeartRateItem | WorkoutItem;

/** What differs between the kinds of summary the phone collects. */
export type HealthSource = {
  kind: HealthKind;
  collectorVersion: string;
  /** The word used in messages, as in "step access". */
  noun: string;
  syncTitle: string;
  description: string;
  nothingFound: string;
  /** Validates items from the native collector or the saved queue and returns a clean copy. */
  items(value: unknown): HealthItem[];
};

const stepDate = /^steps:\d{4}-\d\d-\d\d$/;
const heartRateDate = /^heart_rate:\d{4}-\d\d-\d\d$/;
const timestamp = /^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d[+-]\d\d:\d\d$/;
const packageName = /^\w+(\.\w+)+$/;

export const reportInvalid = (noun: string) => new GatewayError(
  "The Android collector produced an invalid " + noun +
    " summary. Discard the pending sync and try again. If it repeats, update Sailfold.",
);

const text = (value: unknown, maximum: number): value is string =>
  typeof value === "string" && value.length > 0 && value.length <= maximum &&
  value === value.trim() && !/[\u0000-\u001f\u007f-\u009f]/.test(value);

/** Reads at most `maximum` items, each validated by `parse`, with no source record repeated. */
function summaries<Item extends HealthItem>(
  noun: string,
  maximum: number,
  value: unknown,
  parse: (item: Record<string, unknown>, invalid: () => GatewayError) => Item,
): Item[] {
  const invalid = () => reportInvalid(noun);
  const returned = rows(value);
  if (returned.length > maximum) throw invalid();
  const keys = new Set<string>();
  return returned.map((raw) => {
    const item = parse(raw, invalid);
    const key = JSON.stringify([item.dataOrigin, item.sourceKey]);
    if (keys.has(key)) throw invalid();
    keys.add(key);
    return item;
  });
}

/** The fields every summary carries: its source identity and an ordered interval with offsets. */
function envelope(item: Record<string, unknown>, invalid: () => GatewayError) {
  const { sourceKey, dataOrigin, start, end } = item;
  if (
    !text(sourceKey, 200) || !text(dataOrigin, 200) || !packageName.test(dataOrigin) ||
    typeof start !== "string" || !timestamp.test(start) ||
    typeof end !== "string" || !timestamp.test(end) ||
    !(Date.parse(end) > Date.parse(start))
  ) throw invalid();
  return { sourceKey, dataOrigin, start, end };
}

/** A nonnegative whole quantity in exactly the expected unit. */
function whole<Unit extends string>(value: unknown, unit: Unit, invalid: () => GatewayError): Quantity<Unit> {
  const quantity = object(value);
  if (
    typeof quantity.value !== "number" || !Number.isSafeInteger(quantity.value) ||
    quantity.value < 0 || quantity.unit !== unit
  ) throw invalid();
  return { value: quantity.value, unit };
}

/** A finite nonnegative quantity, fractions allowed, in exactly the expected unit. */
function measured<Unit extends string>(value: unknown, unit: Unit, invalid: () => GatewayError): Quantity<Unit> {
  const quantity = object(value);
  if (
    typeof quantity.value !== "number" || !Number.isFinite(quantity.value) ||
    quantity.value < 0 || quantity.unit !== unit
  ) throw invalid();
  return { value: quantity.value, unit };
}

export const stepSource: HealthSource = {
  kind: "steps",
  collectorVersion: "mobile-steps-1",
  noun: "step",
  syncTitle: "Sync last 7 days",
  description: "Sync daily step totals for the last seven complete days to your Health Lens.",
  nothingFound: "No step totals were available for those days. Check your Health Connect sources and try again.",
  items: (value) => summaries("step", 7, value, (item, invalid) => {
    const base = envelope(item, invalid);
    if (
      item.kind !== "steps" || base.dataOrigin !== "app.guardianeye.mobile" ||
      !stepDate.test(base.sourceKey) || !base.sourceKey.endsWith(base.start.slice(0, 10))
    ) throw invalid();
    return { kind: "steps", ...base, total: whole(item.total, "steps", invalid) };
  }),
};

export const sleepSource: HealthSource = {
  kind: "sleep",
  collectorVersion: "mobile-sleep-1",
  noun: "sleep",
  syncTitle: "Sync last 7 days of sleep",
  description: "Sync the length of each sleep session, naps included, that ended in the last seven complete days to your Health Lens. Sleep stages are not sent.",
  nothingFound: "No sleep sessions were available for those days. Check your Health Connect sources and try again.",
  items: (value) => summaries("sleep", 500, value, (item, invalid) => {
    if (item.kind !== "sleep") throw invalid();
    return { kind: "sleep", ...envelope(item, invalid), total: whole(item.total, "s", invalid) };
  }),
};

export const heartRateSource: HealthSource = {
  kind: "heart_rate",
  collectorVersion: "mobile-heart-rate-1",
  noun: "heart rate",
  syncTitle: "Sync last 7 days of heart rate",
  description: "Sync one heart rate summary for each of the last seven complete days to your Health Lens: the lowest, average and highest rate, and the resting rate if you also allow it. Individual readings are not sent.",
  nothingFound: "No heart rate readings were available for those days. Check your Health Connect sources and try again.",
  items: (value) => summaries("heart rate", 7, value, (item, invalid) => {
    const base = envelope(item, invalid);
    if (
      item.kind !== "heart_rate" || base.dataOrigin !== "app.guardianeye.mobile" ||
      !heartRateDate.test(base.sourceKey) || !base.sourceKey.endsWith(base.start.slice(0, 10))
    ) throw invalid();
    const result: HeartRateItem = { kind: "heart_rate", ...base };
    for (const name of rates)
      if (item[name] !== undefined) result[name] = whole(item[name], "bpm", invalid);
    if (!rates.some((name) => result[name])) throw invalid();
    return result;
  }),
};

export const workoutSource: HealthSource = {
  kind: "workout",
  collectorVersion: "mobile-workout-1",
  noun: "workout",
  syncTitle: "Sync last 7 days of workouts",
  description: "Sync each workout that ended in the last seven complete days to your Health Lens: activity type, start, end and length, plus distance and active energy if you also allow them. Routes are not sent.",
  nothingFound: "No workouts were available for those days. Check your Health Connect sources and try again.",
  items: (value) => summaries("workout", 500, value, (item, invalid) => {
    const activity = object(item.activity ?? {});
    if (
      item.kind !== "workout" || activity.system !== exerciseTypes ||
      typeof activity.code !== "string" || !/^\d{1,10}$/.test(activity.code) ||
      (activity.display !== undefined && !text(activity.display, 200))
    ) throw invalid();
    const result: WorkoutItem = {
      kind: "workout",
      ...envelope(item, invalid),
      total: whole(item.total, "s", invalid),
      activity: {
        system: exerciseTypes,
        code: activity.code,
        ...(activity.display === undefined ? {} : { display: activity.display as string }),
      },
    };
    if (item.distance !== undefined) result.distance = measured(item.distance, "m", invalid);
    if (item.energy !== undefined) result.energy = measured(item.energy, "kcal", invalid);
    return result;
  }),
};

/** Every kind the app collects, in the order Devices shows them. */
export const healthSources = [stepSource, sleepSource, heartRateSource, workoutSource];
