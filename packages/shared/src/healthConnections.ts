// Disconnecting one health system connection, the same way in the web and phone apps.
import { confirmAction, prepareAction, type Proposal } from "./actions.ts";
import type { GatewayClient } from "./client.ts";
import { field } from "./lensViews.ts";

export const disconnectHealthAction = "disconnect_health_connection";

/** Asks the Gateway what disconnecting this connection would do. Nothing is changed. */
export function prepareHealthDisconnect(
  gateway: Pick<GatewayClient, "call">,
  connectionId: string,
): Promise<Proposal> {
  return prepareAction(
    gateway,
    { action: disconnectHealthAction, target: connectionId },
    "Your home server returned an invalid or expired proposal. Try again.",
  );
}

/** Approves the reviewed proposal and returns its outcome. Sending it again reads the result and never runs it twice. */
export async function confirmHealthDisconnect(
  gateway: Pick<GatewayClient, "call">,
  proposal: Proposal,
): Promise<string> {
  return field(
    await confirmAction(
      gateway,
      disconnectHealthAction,
      proposal,
      "Your home server did not return a receipt for this approval. Check the connection list before trying again.",
    ),
  );
}

/** Added to a failure to prepare. The apps' error text does not repeat the server's reason, so this names the likely ones. */
export const healthPrepareHint =
  "The connection may already be gone, or you may no longer be allowed to disconnect it. Refresh the list, then try again.";

/** Added to a failure to confirm. A running sync holds the saved sign-in and is the usual cause. */
export const healthConfirmHint =
  "A health portal sync that is running blocks a disconnection. Wait a minute before sending the approval again.";

const outcomes: Record<string, string> = {
  applied:
    "Disconnected, and the saved sign-in is destroyed. Imported records are kept. Also revoke Sailfold's access in the patient portal.",
  "cleanup-pending":
    "The disconnection is not complete: the saved sign-in could not be destroyed, though the connection has stopped syncing. Choose Disconnect again to finish. If it fails again, ask your home server operator to check the secret storage.",
  "resource-changed":
    "Nothing was changed: the connection differs from what you reviewed, or is already gone. Check the list, then choose Disconnect again if it is still there.",
  expired: "Nothing was changed: the approval expired. Choose Disconnect and review it again.",
  denied: "Cancelled. Nothing was changed.",
};

/** What a disconnection's outcome means, with the next step. */
export function healthDisconnectText(outcome: string): string {
  return (
    outcomes[outcome] ??
    "Your home server returned an outcome this app does not know. Check the connection list before trying again, and ask your home server operator to update Sailfold."
  );
}
