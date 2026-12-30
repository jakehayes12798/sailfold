// Disconnecting one bank connection, the same way in the web and phone apps.
import { approvalStatus } from "./activity.ts";
import { disconnectConfirmHint, disconnection } from "./disconnection.ts";

export const disconnectBankAction = "disconnect_bank_connection";

export const { prepare: prepareBankDisconnect, confirm: confirmBankDisconnect } =
  disconnection(disconnectBankAction);

/** Added to a failure to prepare. The apps' error text does not repeat the server's reason, so this names the likely ones. */
export const bankPrepareHint =
  "The bank may already be disconnected, or your account may not be allowed to change bank connections. Refresh the list, then try again.";

/** Added to a failure to confirm. */
export const bankConfirmHint = disconnectConfirmHint;

const nextSteps: Record<string, string> = {
  "disconnect-pending": "Syncing is paused. Choose Disconnect again to finish.",
  "cleanup-pending":
    "Access is revoked, but the saved credential is not deleted yet. Choose Disconnect again to finish.",
  "provider-failed": "Refresh the list, then choose Disconnect again. If it keeps failing, ask your home server operator to check the Gateway log.",
  "resource-changed": "Check the list, then choose Disconnect again if the bank is still connected.",
  expired: "Choose Disconnect and review it again.",
};

/** What a disconnection's outcome means, with the next step when it did not finish. */
export function bankDisconnectText(outcome: string): string {
  return [`Last approval: ${approvalStatus(outcome)[1]}.`, nextSteps[outcome]].filter(Boolean).join(" ");
}
