// How both apps read the care activity feed, notification choices and approval history.
import { GatewayError, object, rows } from "./client.ts";
import { field } from "./lensViews.ts";

export type CareEvent = {
  id: string;
  /** The exact `updatedAt` to send back when marking the event read. */
  revision: string;
  lens: "Health" | "Pets";
  title: string;
  subject: string;
  scheduledOn: string;
  status: string;
  read: boolean;
  snoozedUntil: string;
};

/** The events of `list_activity_events`. A row the app cannot act on safely is left out. */
export function careEvents(data: unknown): CareEvent[] {
  const envelope = object(data);
  if (envelope.schemaVersion !== 1)
    throw new GatewayError(
      "The care activity version is unsupported. Ask your home server operator to update Sailfold.",
    );
  return rows(envelope.events).flatMap((row) => {
    const lens = row.lens === "health" ? "Health" : row.lens === "pets" ? "Pets" : null;
    const id = field(row.id);
    const revision = field(row.updatedAt);
    if (
      row.type !== "care-reminder" ||
      !lens ||
      !id ||
      !revision ||
      (row.read !== undefined && typeof row.read !== "boolean")
    )
      return [];
    return [
      {
        id,
        revision,
        lens,
        title: field(row.title, "Care reminder"),
        subject: field(row.subject),
        scheduledOn: field(row.scheduledOn),
        status: field(row.status),
        read: row.read === true,
        snoozedUntil: field(row.snoozedUntil),
      },
    ];
  });
}

/** Notification choices as the form edits them. */
export type Preferences = {
  careReminders: boolean;
  quietStart: string;
  quietEnd: string;
  timeZone: string;
  dailyLimit: string;
};

function displayMinute(value: unknown) {
  if (typeof value !== "number" || !Number.isInteger(value) || value < 0 || value > 1439)
    return "";
  return String(Math.floor(value / 60)).padStart(2, "0") + ":" + String(value % 60).padStart(2, "0");
}

function parseMinute(value: string) {
  if (value === "") return null;
  if (!/^([01][0-9]|2[0-3]):[0-5][0-9]$/.test(value))
    throw new GatewayError("Quiet hours must use HH:MM in 24-hour time. Try a time such as 22:00.");
  return Number(value.slice(0, 2)) * 60 + Number(value.slice(3));
}

/** Reads the answer of the notification preference tools. */
export function readPreferences(data: unknown): Preferences {
  const value = object(data);
  if (typeof value.careReminders !== "boolean" || typeof value.timeZone !== "string")
    throw new GatewayError(
      "Your home server returned unsupported activity settings. Reload, or ask your home server operator to check the server version.",
    );
  return {
    careReminders: value.careReminders,
    quietStart: displayMinute(value.quietStart),
    quietEnd: displayMinute(value.quietEnd),
    timeZone: value.timeZone,
    dailyLimit:
      typeof value.dailyLimit === "number" && value.dailyLimit > 0 ? String(value.dailyLimit) : "",
  };
}

/** Checks the form and builds the arguments of `set_activity_notification_preferences`. */
export function preferenceArguments(preferences: Preferences, timeZone: string) {
  const quietStart = parseMinute(preferences.quietStart);
  const quietEnd = parseMinute(preferences.quietEnd);
  if (
    (quietStart === null) !== (quietEnd === null) ||
    (quietStart !== null && quietStart === quietEnd)
  )
    throw new GatewayError(
      "Quiet hours need two different times. Enter both a start and an end, or clear both.",
    );
  const dailyLimit = preferences.dailyLimit.trim();
  if (dailyLimit && !/^([1-9][0-9]?|100)$/.test(dailyLimit))
    throw new GatewayError(
      "The daily limit must be a whole number from 1 to 100. Leave it empty for no limit.",
    );
  return {
    careReminders: preferences.careReminders,
    ...(quietStart === null || quietEnd === null ? {} : { quietStart, quietEnd }),
    timeZone,
    dailyLimit: Number(dailyLimit),
  };
}

/** Where an approval stands, in the words a member reads. */
export type ApprovalState = "proposed" | "completed" | "failed" | "denied" | "pending";

export type Approval = {
  id: string;
  title: string;
  state: ApprovalState;
  label: string;
  at: string;
};

const actionNames: Record<string, string> = {
  revoke_health_share: "Stop a Health share",
  disconnect_bank_connection: "Disconnect a bank",
  delete_credit_report: "Delete a credit report",
  delete_health_data: "Delete health data",
  disconnect_health_connection: "Disconnect a health system",
  pause_personal_reminder_monitor: "Pause reminder checks",
  set_goal_state: "Change goal state",
  set_commitment_status: "Update commitment status",
  add_to_watch_list: "Add to household watch list",
};

// "proposed" still waits for the member; "pending" was approved but is not finished.
const statuses: Record<string, [ApprovalState, string]> = {
  pending: ["proposed", "Proposed, waiting for approval"],
  applied: ["completed", "Completed"],
  unchanged: ["completed", "Already matched your request. Nothing changed."],
  denied: ["denied", "Denied, nothing changed"],
  expired: ["denied", "Expired, nothing changed"],
  "resource-changed": ["failed", "The record changed after review. Prepare a new proposal."],
  "provider-failed": ["failed", "Failed, the provider refused"],
  "sync-running": ["failed", "Not run, a health sync was running"],
  "disconnect-pending": ["pending", "Pending, the provider has not confirmed"],
  "cleanup-pending": ["pending", "Pending, cleanup is not finished"],
};

/** What a proposal's status or confirmation outcome means. */
export function approvalStatus(status: unknown): [ApprovalState, string] {
  return statuses[field(status)] ?? ["failed", "Unknown outcome. Check the record before trying again"];
}

/** The verified action name shown in a review or receipt. */
export function approvalName(action: unknown): string {
  return actionNames[field(action)] ?? field(action, "Action").replaceAll("_", " ");
}

/** The rows of `list_sailfold_action_history`, newest first as the Gateway sends them. */
export function approvals(data: unknown): Approval[] {
  return rows(data).map((row) => {
    const [state, label] = approvalStatus(row.status);
    return {
      id: field(row.proposalId),
      title: approvalName(row.action),
      state,
      label,
      at: field(row.completedAt) || field(row.preparedAt),
    };
  });
}
