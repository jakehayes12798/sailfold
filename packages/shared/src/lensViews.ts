import { object, rows, type GatewayClient, type Arguments } from "./client.ts";
export function field(input: unknown, fallback = "") {
  return typeof input === "string" && input.trim() ? input : fallback;
}
export function parts(...values: unknown[]) {
  return values
    .map((value) => field(value))
    .filter(Boolean)
    .join(" · ");
}
export function timestamp(value: unknown) {
  const date = new Date(field(value));
  return Number.isFinite(date.getTime()) ? date.toLocaleString() : "Unknown";
}
export type View = {
  lens: string;
  title: string;
  tool: string;
  args?: Arguments;
  emptyMessage?: string;
  project: (
    data: unknown,
  ) => {
    title: string;
    detail: string;
    value?: string;
    /** True when `value` warns that the row is not a fact; show it as a warning. */
    flagged?: boolean;
    petId?: string;
    /** The record this row shows, when photos can be attached to it. */
    photos?: { kind: string; recordId: string };
  }[];
};
export const views: View[] = [
  {
    lens: "Health",
    title: "My reminders · next 30 days",
    tool: "get_health_reminders",
    args: { person: "me", days: 30 },
    project: due,
  },
  {
    lens: "Health",
    title: "My recent records",
    tool: "search_health_records",
    args: { person: "me", limit: 20, includeProvenance: false },
    emptyMessage: "No recent clinical records to show.",
    project: (data) =>
      rows(object(data).records).map((row) => {
        const warning = notFact(row);
        return {
          title: field(row.display, field(row.type, "Record")),
          value: warning ?? field(row.status),
          flagged: warning !== undefined,
          detail: parts(
            row.date,
            row.type,
            row.provider,
            row.sourceKind,
            row.sourceType,
          ),
          ...(field(row.id) ? { photos: { kind: "health_record", recordId: field(row.id) } } : {}),
        };
      }),
  },
  {
    lens: "Finance",
    title: "My accounts · cached balances",
    tool: "list_finance_accounts",
    args: { person: "me" },
    project: (data) =>
      rows(object(data).accounts).map((row) => ({
        title: field(row.name, "Account"),
        value:
          typeof row.currentBalance === "number"
            ? parts(row.currentBalance.toLocaleString(), row.currency)
            : "Balance unavailable",
        detail: parts(
          row.institution,
          row.type,
          "Retrieved " + timestamp(row.retrievedAt),
        ),
      })),
  },
  {
    lens: "Pets",
    title: "Household pet care · next 30 days",
    tool: "get_upcoming_due",
    args: { days: 30 },
    project: due,
  },
  {
    lens: "Pets",
    title: "Household pets",
    tool: "list_pets",
    project: (data) =>
      rows(data).map((row) => ({
        title: field(row.name, "Pet"),
        detail: parts(row.Species, row.Breed, row.Status),
        petId: field(row.id) || undefined,
        picture: "No profile photo",
      })),
  },
];
// Why a record the Gateway marked `didNotHappen` is not a fact, by its FHIR status.
const notDone: Record<string, string> = {
  "not-done": "Not done",
  "not-taken": "Not taken",
  cancelled: "Cancelled",
  noshow: "Missed",
  draft: "Draft: never issued",
};
/** The warning for a `search_health_records` row that must not be read as a fact, or undefined for any other. */
function notFact(row: Record<string, unknown>) {
  if (row.retracted === true)
    return row.verificationStatus === "refuted"
      ? "Refuted: not true"
      : "Entered in error";
  if (row.didNotHappen !== true) return undefined;
  const status = field(row.fhirStatus);
  if (Object.hasOwn(notDone, status)) return notDone[status];
  // Flagged for something other than the status: a document's docStatus, or a prescription's doNotPerform.
  if (row.type === "DocumentReference") return "Entered in error";
  if (row.type === "MedicationRequest") return "Told not to take";
  return "Did not happen";
}
function due(data: unknown) {
  return rows(data)
    .sort((a, b) => field(a.dueOn).localeCompare(field(b.dueOn)))
    .map((row) => ({
      title: field(row.item, "Care reminder"),
      value: parts(row.status, row.dueOn),
      detail: parts(row.pet, row.person, row.kind),
    }));
}
export function available(gateway: Pick<GatewayClient, "has">) {
  return views.filter((view) => gateway.has(view.tool));
}
