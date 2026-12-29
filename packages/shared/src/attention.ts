// The "Needs you first" item both apps put above Home (docs/brand/sailfold/STYLE-GUIDE.md).
import { rows } from "./client.ts";
import { field, parts, type View } from "./lensViews.ts";

/** The reminder tool whose answer decides what needs the member first, in each perspective. */
export const urgentTool = { personal: "get_health_reminders", household: "get_upcoming_due" } as const;

export type Urgent = { item: string; who: string; dueOn: string; daysOverdue: number };

/** The reminder rows that are still open and have a due date, earliest first. */
export function openReminders(data: unknown) {
  return rows(data)
    .filter((row) => !["completed", "dismissed"].includes(field(row.status).toLowerCase()))
    .filter((row) => /^\d{4}-\d{2}-\d{2}/.test(field(row.dueOn)))
    .sort((a, b) => field(a.dueOn).localeCompare(field(b.dueOn)));
}

/** The open reminder row with the earliest due date. Completed and dismissed reminders never need attention. */
export function urgentRow(data: unknown) {
  return openReminders(data)[0];
}

/**
 * The reminder view listed under the card: the same rows without the one the card shows, so that item is never
 * repeated. An answer with no open reminder is left as it is.
 */
export function withoutUrgent(view: View): View {
  return {
    ...view,
    emptyMessage: "No other reminders in the next 30 days.",
    project: (data) => {
      const first = urgentRow(data);
      return view.project(first ? rows(data).filter((row) => row !== first) : data);
    },
  };
}

/** The most urgent open reminder, or undefined when nothing is open. `now` is the member's local time. */
export function mostUrgent(data: unknown, now: Date): Urgent | undefined {
  const first = urgentRow(data);
  return first && urgent(first, now);
}

/** Whole days from the member's local day to a yyyy-MM-dd date: 0 today, negative once it has passed. */
export function daysUntil(date: string, now: Date): number {
  const today = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
  return Math.round((Date.parse(date) - today) / 86_400_000);
}

function urgent(row: Record<string, unknown>, now: Date): Urgent {
  const dueOn = field(row.dueOn).slice(0, 10);
  return {
    item: field(row.item, "Care reminder"),
    who: field(row.pet, field(row.person)),
    dueOn,
    daysOverdue: Math.max(0, -daysUntil(dueOn, now)),
  };
}

/** Whether an open reminder row is due today or already past. */
function isDue(row: Record<string, unknown>, now: Date) {
  return daysUntil(field(row.dueOn).slice(0, 10), now) <= 0;
}

/** Every open reminder due today or already past, most overdue first, then by name. */
export function needsYou(data: unknown, now: Date): Urgent[] {
  return openReminders(data)
    .filter((row) => isDue(row, now))
    .map((row) => urgent(row, now))
    .sort((a, b) => a.dueOn.localeCompare(b.dueOn) || a.item.localeCompare(b.item));
}

/** The reminder view listed under what needs you: only what is still ahead, with the date in words. */
export function comingUp(view: View, now: Date): View {
  return {
    ...view,
    emptyMessage: "Nothing else is due in the next 30 days.",
    project: (data) =>
      openReminders(data)
        .filter((row) => !isDue(row, now))
        .map((row) => ({
          title: field(row.item, "Care reminder"),
          value: `Due ${dayName(field(row.dueOn).slice(0, 10))}`,
          detail: parts(row.pet, row.person, row.kind),
        })),
  };
}

/** "Monday, December 28" for a yyyy-MM-dd date, without shifting it across time zones. */
export function dayName(date: string): string {
  return new Date(`${date}T00:00:00Z`).toLocaleDateString("en-US", {
    weekday: "long",
    month: "long",
    day: "numeric",
    timeZone: "UTC",
  });
}

export type FeatureState =
  | { state: "due" }
  | { state: "overdue"; daysOverdue: number }
  | { state: "clear" };

/** The words on the card's state chip. */
export function featureLabel(item: FeatureState): string {
  if (item.state === "clear") return "Nothing needs you today";
  if (item.state === "due") return "Needs you first";
  return `Overdue by ${item.daysOverdue} ${item.daysOverdue === 1 ? "day" : "days"}`;
}

export type Feature = FeatureState & { title: string; detail: string };

/** The card for one reminder answer of the Health (personal) or Pets (household) Lens. */
export function feature(lens: string, data: unknown, now: Date): Feature {
  const household = lens === "Pets";
  const urgent = mostUrgent(data, now);
  if (!urgent)
    return {
      state: "clear",
      title: household ? "No pet care is due" : "You have nothing due",
      detail: household
        ? "No open pet care reminder falls in the next 30 days."
        : "No open Health reminder of yours falls in the next 30 days. Pet care is under Household.",
    };
  const text = {
    title: `${urgent.item} ${urgent.daysOverdue ? "was" : "is"} due ${dayName(urgent.dueOn)}`,
    detail: household
      ? `Household pet care${urgent.who && ` for ${urgent.who}`}.`
      : "From your own Health reminders.",
  };
  return urgent.daysOverdue
    ? { state: "overdue", daysOverdue: urgent.daysOverdue, ...text }
    : { state: "due", ...text };
}
