// What each app offers, and why they differ. This is presentation metadata: it grants nothing.
// The Gateway decides what a member may read or do, on every call, whatever this file says.
import { GatewayError } from "./errors.ts";

export const platforms = ["web", "android", "ios"] as const;
export type Platform = (typeof platforms)[number];

/** `planned` is wanted but not built yet; `unavailable` is a deliberate difference. Both say why. */
export type Support =
  | { status: "available" }
  | { status: "planned"; issue: number; reason: string }
  | { status: "unavailable"; reason: string };

export type Capability = {
  id: string;
  title: string;
  /** Gateway tools the screen needs. All must be listed for this member before it is offered. */
  tools: readonly string[];
  support: Record<Platform, Support>;
  /** Set on a platform difference the owner has not reviewed yet. The matrix says so; no app screen does. */
  needsReview?: true;
};

/** A capability was asked for on a platform that does not offer it. */
export class UnsupportedCapabilityError extends GatewayError {}

const names: Record<Platform, string> = { web: "the web app", android: "Android", ios: "iOS" };
const yes: Support = { status: "available" };
const planned = (issue: number, reason = "The web screen is not built yet."): Support => ({
  status: "planned",
  issue,
  reason,
});
const no = (reason: string): Support => ({ status: "unavailable", reason });
const both = (web: Support) => ({ web, android: yes, ios: yes });
const androidOnly = (web: string, ios: string) => ({ web: no(web), android: yes, ios: no(ios) });

const noIosPicker = (web: Support) => ({
  web,
  android: yes,
  ios: no("No iOS photo picker is built, so iOS shows what is there but cannot add to it."),
});

const phoneSession = "The home server offers these tools only to a registered phone session.";

export const capabilities: readonly Capability[] = [
  { id: "health-reminders", title: "Health reminders", tools: ["get_health_reminders"], support: both(yes) },
  { id: "health-records", title: "Recent health records", tools: ["search_health_records"], support: both(yes) },
  { id: "finance-accounts", title: "Account balances", tools: ["list_finance_accounts"], support: both(yes) },
  { id: "pet-care-due", title: "Household pet care due", tools: ["get_upcoming_due"], support: both(yes) },
  { id: "pets", title: "Household pets", tools: ["list_pets"], support: both(yes) },
  { id: "pet-record", title: "Pet profile and care", tools: ["get_pet_record"], support: both(yes) },
  { id: "profile-photos", title: "See profile photos of pets and people", tools: ["list_attachments"], support: both(yes) },
  {
    id: "profile-photo-editing",
    title: "Set or replace a profile photo",
    tools: ["list_attachments", "set_attachment_caption"],
    support: noIosPicker(yes),
    needsReview: true,
  },
  { id: "record-media", title: "View record photos and videos", tools: ["list_attachments"], support: both(yes) },
  {
    id: "record-media-upload",
    title: "Add record photos and videos",
    tools: ["list_attachments", "set_attachment_caption"],
    support: noIosPicker(yes),
    needsReview: true,
  },
  { id: "health-visibility", title: "Whose health records you can see", tools: ["list_health_people"], support: both(yes) },
  { id: "finance-visibility", title: "Whose finances you can see", tools: ["list_finance_shares"], support: both(yes) },
  { id: "health-sharing", title: "Review and revoke Health shares", tools: ["list_health_shares"], support: both(yes) },
  { id: "health-access-log", title: "Access history", tools: ["get_health_access_log"], support: both(yes) },
  { id: "guided-questions", title: "Ask curated questions", tools: [], support: both(yes) },
  {
    id: "pet-hosted-ask",
    title: "Ask a hosted model about one pet",
    tools: ["ask_hosted_about_pet"],
    support: both(no("The web app does not use this hosted model: its Ask page has the curated questions and, where the household turns it on, chat with its own model. The home server offers the hosted tool to phones only.")),
    needsReview: true,
  },
  {
    id: "local-chat",
    title: "Free-form chat with the household's own model, when turned on",
    tools: [],
    support: {
      web: yes,
      android: planned(18, "Mobile chat is left to stage 2 of local chat."),
      ios: planned(18, "Mobile chat is left to stage 2 of local chat."),
    },
    needsReview: true,
  },
  {
    id: "activity-feed",
    title: "Care activity feed and notification choices",
    tools: ["list_activity_events", "get_activity_notification_preferences"],
    support: both(yes),
  },
  {
    id: "app-events",
    title: "Events from your apps",
    tools: ["list_webhook_events", "get_webhook_setup"],
    support: both(yes),
  },
  { id: "services-launcher", title: "Services launcher", tools: ["list_connected_services"], support: both(yes) },
  {
    id: "approvals",
    title: "Approve or deny consequential actions",
    tools: ["list_sailfold_action_history", "prepare_sailfold_action", "confirm_sailfold_action"],
    support: both(yes),
  },
  {
    id: "reminder-monitor",
    title: "Approve and pause reminder checks",
    tools: ["get_mobile_authority", "change_mobile_monitor"],
    support: both(yes),
  },
  {
    id: "device-sessions",
    title: "Manage signed-in phones",
    tools: ["list_mobile_devices"],
    support: both(no(phoneSession + " A browser session is not a registered phone.")),
  },
  { id: "bank-connections", title: "Bank connections", tools: ["list_plaid_connections"], support: both(yes) },
  { id: "portal-connections", title: "Patient portal connections", tools: ["list_health_providers"], support: both(yes) },
  { id: "credit-report-import", title: "Import a credit report", tools: ["start_credit_report_import"], support: both(yes) },
  {
    id: "push-notifications",
    title: "Phone push notifications",
    tools: ["register_push_device"],
    support: androidOnly(
      "Browsers enroll through their own control; see Browser notifications.",
      "Apple push needs signing and entitlements this build does not have.",
    ),
  },
  {
    id: "browser-notifications",
    title: "Browser notifications",
    tools: ["get_activity_notification_preferences"],
    support: {
      web: yes,
      android: no("The Android app has its own push notifications."),
      ios: no("On iPhone and iPad, add the web app to the Home Screen; the iOS app has no push."),
    },
  },
  {
    id: "health-connect-sync",
    title: "Sync Health Connect summaries",
    tools: [],
    support: androidOnly("Health Connect is an Android service.", "No HealthKit collector is built."),
  },
  {
    id: "app-usage-sync",
    title: "Sync Android app usage",
    tools: [],
    support: androidOnly("Usage Access is an Android permission on the phone.", "No iOS app usage collector is built."),
    needsReview: true,
  },
  {
    id: "call-recording-review",
    title: "Save a call recording shared from the phone",
    tools: [],
    support: androidOnly(
      "Recordings arrive through the Android share sheet.",
      "No iOS share extension is built.",
    ),
  },
  {
    id: "call-recording-playback",
    title: "Play saved call recordings",
    tools: ["list_call_recordings"],
    support: { web: yes, android: yes, ios: no("No iOS player is built.") },
  },
  {
    id: "home-preferences",
    title: "Appearance and pinned Home card",
    tools: [],
    support: both(planned(121, "The web app pins Home cards but has no appearance setting yet.")),
  },
  {
    id: "data-explorer",
    title: "Database explorer for named administrators",
    tools: [],
    support: {
      web: yes,
      android: no("A dense, read-only desktop view, served only from the home server or a tailnet device."),
      ios: no("A dense, read-only desktop view, served only from the home server or a tailnet device."),
    },
    needsReview: true,
  },
  {
    id: "device-unlock-restore",
    title: "Restore the session with the device unlock",
    tools: [],
    support: androidOnly(
      "The web app signs in with a home server session cookie, not a stored phone credential.",
      "The unlock restore is built for Android only.",
    ),
  },
  {
    id: "screen-capture-protection",
    title: "Block screenshots of private screens",
    tools: [],
    support: both(no("A browser cannot block screenshots or screen recording.")),
  },
];

/** Looks up one capability. */
export function capability(id: string): Capability {
  const found = capabilities.find((entry) => entry.id === id);
  if (!found)
    throw new UnsupportedCapabilityError(
      "Sailfold has no capability named " + id + ". Check the id against the capability matrix.",
    );
  return found;
}

/** Throws, naming the platform and the reason, unless the platform offers the capability today. */
export function requireSupported(id: string, platform: Platform): Capability {
  const found = capability(id);
  const support = found.support[platform];
  if (support.status !== "available")
    throw new UnsupportedCapabilityError(
      found.title + " is not available on " + names[platform] + ". " + support.reason +
        (support.status === "planned"
          ? " It is tracked in issue " + support.issue + "."
          : " Use a surface the capability matrix lists as available."),
    );
  return found;
}

/**
 * The capabilities worth showing: built for this platform, with every tool listed for this member.
 * This only tidies the screen. Calling a tool still goes to the Gateway, which authorizes it.
 */
export function offered(platform: Platform, gateway: { has(tool: string): boolean }) {
  return capabilities.filter(
    (entry) =>
      entry.support[platform].status === "available" && entry.tools.every((tool) => gateway.has(tool)),
  );
}

/** The capability matrix as the Markdown kept in docs/capability-matrix.md. */
export function capabilityMatrix() {
  const cell = (support: Support) =>
    support.status === "available" ? "Yes" : support.status === "planned" ? "Planned (#" + support.issue + ")" : "No";
  const why = (entry: Capability) => {
    const reasons = new Map<string, string[]>();
    for (const platform of platforms) {
      const support = entry.support[platform];
      if (support.status !== "available")
        reasons.set(support.reason, [...(reasons.get(support.reason) ?? []), platform]);
    }
    const text = [...reasons].map(([reason, on]) => on.join(", ") + ": " + reason).join(" ");
    return entry.needsReview ? text + " Needs owner review." : text;
  };
  return [
    "| Capability | Web | Android | iOS | Why it differs |",
    "| --- | --- | --- | --- | --- |",
    ...capabilities.map(
      (entry) =>
        "| " + [entry.title, ...platforms.map((platform) => cell(entry.support[platform])), why(entry)].join(" | ") + " |",
    ),
  ].join("\n");
}
