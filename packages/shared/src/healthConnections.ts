// Disconnecting one health system connection, the same way in the web and phone apps.
import { disconnectConfirmHint, disconnection } from "./disconnection.ts";

export const disconnectHealthAction = "disconnect_health_connection";

export const { prepare: prepareHealthDisconnect, confirm: confirmHealthDisconnect } =
  disconnection(disconnectHealthAction);

/** Added to a failure to prepare. The apps' error text does not repeat the server's reason, so this names the likely ones. */
export const healthPrepareHint =
  "The connection may already be gone, or you may no longer be allowed to disconnect it. Refresh the list, then try again.";

/** Added to a failure to confirm, whose cause the apps do not know. A running sync is an outcome of its own. */
export const healthConfirmHint = disconnectConfirmHint;

const outcomes: Record<string, string> = {
  applied:
    "Disconnected, and the saved sign-in is destroyed. Imported records are kept. Also revoke Sailfold's access in the patient portal.",
  "cleanup-pending":
    "The disconnection is not complete: the saved sign-in could not be destroyed, though the connection has stopped syncing. Choose Disconnect again to finish. If it fails again, ask your home server operator to check the secret storage.",
  "sync-running":
    "Nothing was changed: a health portal sync is running and uses the saved sign-in. Wait a minute, then choose Disconnect again.",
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
