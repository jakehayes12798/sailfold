import { GatewayError } from "./errors.ts";

/** Narrows gateway data to an object, or reports an unexpected response. */
export function object(value: unknown): Record<string, unknown> {
  if (!value || typeof value !== "object" || Array.isArray(value))
    throw malformed();
  return value as Record<string, unknown>;
}
/** Narrows gateway data to a list of objects. */
export function rows(value: unknown) {
  if (!Array.isArray(value)) throw malformed();
  return value.map(object);
}
/** The error for a response whose shape a client cannot trust. */
export function malformed() {
  return new GatewayError(
    "The gateway sent an unexpected response. Check the gateway version and reconnect.",
  );
}

/** The 8-4-4-4-12 hexadecimal form of a UUID, as a pattern source to embed in a longer expression. */
export const uuidPattern = "[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}";
const uuid = new RegExp("^" + uuidPattern + "$", "i");
/** True when the value is a UUID in that form, in either letter case. */
export function isUuid(value: unknown): value is string {
  return typeof value === "string" && uuid.test(value);
}
