// The failures every Sailfold client reports, with the text a member sees.
export class GatewayError extends Error {}
export class AccessError extends GatewayError {}
export class RequestOutcomeUnknown extends GatewayError {}
/** The device unlock prompt was not passed. The stored session is kept. */
export class UnlockError extends GatewayError {
  constructor() {
    super(
      "Sailfold stayed locked because the device unlock did not finish. Try again with your fingerprint, face or screen lock, or sign in again. If your phone has no screen lock, set one up first.",
    );
  }
}
export class SessionError extends GatewayError {
  constructor(reference?: string | null) {
    super(
      reference && /^[a-f0-9]{32}$/.test(reference)
        ? "Native session rejected. Sign in again. If this repeats, ask the operator to check the signed session claim and linked login using reference " +
            reference +
            "."
        : "Your session expired or was rejected. Sign in again with your household account.",
    );
  }
}
/**
 * The sentence a member sees for a failure. A GatewayError already names its cause and next step. Anything else is
 * replaced, and its class name (never its text, which may hold records) is logged first.
 */
export function message(error: unknown) {
  if (error instanceof GatewayError) return error.message;
  const name = error instanceof Error && /^[A-Za-z0-9_.-]{1,64}$/.test(error.name) ? error.name : "unclassified";
  console.warn("Sailfold request diagnostic", { name });
  return "Sailfold could not finish the request. Check your network and reconnect.";
}

/**
 * The cause and next step in a Gateway error body: the `detail` of its Problem Details, or the `error` of an older
 * Gateway. Empty when there is none, or when the text is too long to be one of the Gateway's messages.
 */
export function problemText(body: unknown): string {
  const problem = body as { detail?: unknown; error?: unknown } | null | undefined;
  const text = problem?.detail ?? problem?.error;
  return typeof text === "string" && text.length <= 600 ? text : "";
}
