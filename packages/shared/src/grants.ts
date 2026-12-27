import { GatewayError, object, rows, type GatewayClient } from "./client.ts";
import { field, parts, timestamp } from "./lensViews.ts";
import { confirmAction, prepareAction } from "./actions.ts";

const action = "revoke_health_share";
const confirmed = (gateway: Pick<GatewayClient, "has">) =>
  gateway.has("prepare_guardianeye_action") && gateway.has("confirm_guardianeye_action");
export function canRevokeShares(gateway: Pick<GatewayClient, "has">) {
  return gateway.has("list_health_shares") && (gateway.has(action) || confirmed(gateway));
}
export function grants(data: unknown) {
  const result = object(data);
  const outgoing = rows(result.sharedByYouOrYourChildren);
  const incoming = rows(result.sharedWithYou);
  return [...outgoing, ...incoming].map((row) => ({
    id: field(row.shareId),
    title: parts(
      field(row.records, "Record owner"),
      "shared with " + field(row.with, "you"),
    ),
    detail: parts(
      row.includesSensitive === true
        ? "Includes sensitive records"
        : "Standard records",
      row.since ? "Since " + timestamp(row.since) : "",
      row.expires ? "Expires " + timestamp(row.expires) : "No expiry",
    ),
  }));
}
export async function shareActive(gateway: Pick<GatewayClient, "call">, id: string) {
  const shares = grants(await gateway.call("list_health_shares"));
  if (shares.some((grant) => !grant.id))
    throw new GatewayError(
      "The home server returned a share without an identifier. Ask the home server operator to check sharing before retrying.",
    );
  return shares.some((grant) => grant.id === id);
}

export async function revoke(gateway: Pick<GatewayClient, "call" | "has">, id: string) {
  if (!/^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(id))
    throw new GatewayError(
      "The share identifier is missing or invalid. Refresh sharing before trying again.",
    );
  // A registered native session is refused the direct tool and must prepare, then confirm.
  if (confirmed(gateway)) {
    const proposal = await prepareAction(
      gateway,
      { action, target: id },
      "The gateway returned an invalid or expired revocation proposal. Refresh sharing before trying again.",
    );
    const outcome = await confirmAction(
      gateway,
      action,
      proposal,
      "The gateway did not confirm this share was revoked. Refresh sharing to check its status.",
    );
    if (outcome === "applied") return;
    throw new GatewayError(
      outcome === "expired"
        ? "The approval expired before it was confirmed. Refresh sharing, then revoke the share again."
        : outcome === "resource-changed"
          ? "This share changed before it could be revoked. Refresh sharing to check its status."
          : "The gateway did not confirm this share was revoked. Refresh sharing to check its status.",
    );
  }
  const result = object(await gateway.call(action, { shareId: id }));
  if (result.revoked !== id)
    throw new GatewayError(
      "The gateway did not confirm this share was revoked. Refresh sharing to check its status.",
    );
}
