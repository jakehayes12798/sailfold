import { uuidPattern } from "@sailfold/shared/validation";
// The Gateway sends `/activity/{lens}/{eventId}`. Anything else is ignored.
const link = new RegExp(
  "^/activity/(health|pets)/(" + uuidPattern + ")$",
  "i",
);

export type ActivityEvent = { lens: "health" | "pets"; id: string };

/** Turns a notification's path into the Activity detail route, or nothing when it isn't one of ours. */
export function notificationRoute(path: unknown) {
  const match = typeof path === "string" ? link.exec(path) : null;
  return match
    ? "event/" + path!.toString().slice("/activity/".length).toLowerCase()
    : undefined;
}

export function eventFromRoute(detail?: string): ActivityEvent | undefined {
  if (!detail?.startsWith("event/")) return undefined;
  const path = "/activity/" + detail.slice("event/".length);
  if (notificationRoute(path) !== detail) return undefined;
  const [, lens, id] = detail.split("/");
  return { lens: lens as ActivityEvent["lens"], id: id! };
}
