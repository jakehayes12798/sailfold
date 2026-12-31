import { GatewayError, object, rows, type Arguments, type GatewayClient } from "./client.ts";
import { field, parts, timestamp } from "./lensViews.ts";

export function connections(
  data: unknown,
  bank: boolean,
  canReconnectBank = false,
  // Whether this sign-in can approve changes. Without it the apps show no Disconnect button to name.
  approves = true,
) {
  return rows(object(data).connections).map((row) => {
    // The bank list keeps disconnected banks. Its server clears the error once nothing is left to clean up.
    const removed = bank && row.status === "disconnected";
    const needsAuth =
      !removed && (row.status === "needs-reconnect" || row.needsSignIn === true);
    const partial =
      !bank &&
      (row.partialSync === true ||
        (row.partialSync === undefined &&
          field(row.lastError).startsWith(
            "The last sync imported available data",
          )));
    const reconnect =
      bank && needsAuth && canReconnectBank ? field(row.itemId) : "";
    // A bank row is only ever read for the signed-in person. For Health, only the server knows who may disconnect:
    // the person or their active guardian, never someone with a share.
    const disconnect = bank
      ? removed && !row.lastError ? "" : field(row.itemId)
      : row.canDisconnect === true
        ? field(row.connectionId)
        : "";
    const finish = approves
      ? "Choose Disconnect to finish."
      : "To finish, sign in with an account that can approve changes, then choose Disconnect.";
    const lastSync = timestamp(row.lastSyncedAt);
    const lastAttempt = timestamp(row.lastAttemptedAt);
    const syncAge = Date.now() - Date.parse(field(row.lastSyncedAt));
    return {
      title: bank
        ? field(row.institution, "Bank")
        : parts(row.person, row.provider),
      value: parts(
        removed
          ? row.lastError
            ? "Disconnected, but the saved bank credential is not cleaned up yet. " + finish
            : "Disconnected. Saved accounts stay as history."
          : row.status === "disconnecting" || row.status === "disconnect-pending"
          ? "Disconnecting did not finish, so this connection no longer syncs. " +
              (disconnect ? finish : "Ask the person or their guardian to disconnect it again.")
          : needsAuth
          ? reconnect
            ? "Sign-in needed. Use Reconnect to sign in again."
            : "Sign-in needed. Ask your home server operator to check this connection."
          : partial
            ? "Partial sync. Available records were imported. Review Health sync details on the home server for missing records."
            : row.lastError
              ? bank
                ? "Sync failed. Review the Plaid connection error on the home server before retrying."
                : "Sync failed. Wait for the next sync. If it fails again, review Health connection details on the home server."
              : row.status === "connected" || row.status === "active"
                ? "Connected"
                : row.status === "paused"
                  ? "Sync paused"
                  : "Connection status unavailable",
      ),
      detail: parts(
        lastSync === "Unknown"
          ? "No successful sync reported"
          : "Last successful sync " + lastSync,
        Number.isFinite(syncAge) && syncAge > 7 * 86400000
          ? "Last successful sync was over 7 days ago"
          : "",
        lastAttempt === "Unknown" ? "" : "Last sync attempt " + lastAttempt,
      ),
      reconnect,
      disconnect,
    };
  });
}

export function connectionRows(data: unknown) {
  return rows(object(data).connections);
}

export function connectionAfterBrowser(
  before: ReturnType<typeof connectionRows>,
  after: ReturnType<typeof connectionRows>,
  item?: string,
) {
  return after.some((row) => {
    if (row.status !== "active" || !field(row.itemId)) return false;
    if (item && item !== row.itemId) return false;
    const previous = before.find((entry) => entry.itemId === row.itemId);
    return item ? previous?.status === "needs-reconnect" : !previous;
  });
}

export type HealthPortal = { title: string; fhirBase: string; slug: string };

/** What a browser link is for. Linking always uses the signed-in person's own account. */
export type HandoffTarget =
  | { kind: "bank"; item?: string; portal?: never }
  | { kind: "report"; item?: never; portal?: never }
  | { kind: "portal"; portal: HealthPortal; item?: never };

/** The Gateway tool that creates each kind of link. */
export const handoffTools = {
  bank: "start_plaid_link",
  report: "start_credit_report_import",
  portal: "start_health_connection",
} as const;

/** The arguments for that tool. A portal needs its provider record looked up first. */
export async function handoffArguments(
  gateway: Pick<GatewayClient, "call">,
  target: HandoffTarget,
): Promise<Arguments> {
  const args: Arguments = { person: "me" };
  if (target.portal) {
    const directory = await gateway.call("list_health_providers", { nameContains: target.portal.title });
    args.provider = portalProvider(directory, target.portal.title);
    args.systemSlug = target.portal.slug;
  } else if (target.item) args.reconnectItemId = target.item;
  return args;
}

export function healthPortals(data: unknown): HealthPortal[] {
  return rows(data).flatMap((row) => {
    const title = field(row.name).trim();
    const slug = field(row.slug);
    const fhirBase = field(row.fhirBase).trim().replace(/\/+$/, "");
    try {
      const address = new URL(fhirBase);
      if (
        title &&
        /^[a-z0-9]+(?:-[a-z0-9]+)*$/.test(slug) &&
        address.protocol === "https:" &&
        !address.username &&
        !address.password &&
        !address.hash &&
        !address.search
      )
        return [{ title, fhirBase, slug }];
    } catch {}
    return [];
  });
}

export function portalProvider(data: unknown, title: string): string {
  const directory = object(data);
  const wanted = title.toLowerCase();
  const matches = rows(directory.providers).filter(
    (entry) => field(entry.name).trim().toLowerCase() === wanted,
  );
  const next =
    " Ask the home server operator to check the portal and provider setup.";
  if (matches.length > 1)
    throw new GatewayError(
      "Sailfold found more than one provider named " + title + "." + next,
    );
  if (directory.hasMore === true)
    throw new GatewayError(
      "Sailfold could not verify a unique provider for " +
        title +
        " because the results are incomplete." +
        next,
    );
  const [match] = matches;
  if (!match)
    throw new GatewayError(
      "Sailfold could not find a provider named " + title + "." + next,
    );
  const id = field(match.id).trim();
  if (!id)
    throw new GatewayError(
      "The matching provider for " +
        title +
        " is missing its record ID." +
        next,
    );
  return id;
}

export function handoff(
  data: unknown,
  origin: string,
  kind: "bank" | "report" | "portal",
  portal?: HealthPortal,
) {
  const result = object(data);
  const bank = kind === "bank";
  const raw = field(
    bank
      ? result.linkUrl
      : kind === "portal"
        ? result.signInLink
        : result.uploadUrl,
  );
  const expires = Date.parse(
    field(kind === "portal" ? result.expires : result.expiresAt),
  );
  try {
    const url = new URL(raw);
    if (
      url.protocol === "https:" &&
      !url.username &&
      !url.password &&
      expires > Date.now() &&
      url.origin === origin &&
      (kind === "portal"
        ? portal !== undefined &&
          url.pathname === "/health-systems/connect" &&
          /^\?state=[A-Za-z0-9_-]{16,128}$/.test(url.search) &&
          !url.hash
        : (bank
            ? url.pathname === "/plaid/link" &&
              /^\?state=[a-zA-Z0-9_-]+$/.test(url.search) &&
              !url.hash
            : url.pathname === "/finance/credit-report/import" &&
              /^#state=[a-zA-Z0-9_-]+$/.test(url.hash) &&
              !url.search))
    )
      return url.href;
  } catch {}
  throw new GatewayError(
    "The home server link is invalid or expired. Check the public server address and request a new link.",
  );
}
