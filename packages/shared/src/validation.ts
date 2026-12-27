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
