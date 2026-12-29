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
/** The all-zero id. It is well formed and names nothing. */
export const emptyId = "00000000-0000-0000-0000-000000000000";
/** Whether a value has the shape of a Gateway id (a UUID), the all-zero one included. */
export function isId(value: unknown): value is string {
  return typeof value === "string" && /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i.test(value);
}
/** The error for a response whose shape a client cannot trust. */
export function malformed() {
  return new GatewayError(
    "The gateway sent an unexpected response. Check the gateway version and reconnect.",
  );
}
