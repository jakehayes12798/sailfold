// Disconnecting one bank connection, the same way in the web and phone apps.
import { confirmAction, prepareAction, type Proposal } from "./actions.ts";
import { approvalStatus } from "./activity.ts";
import type { GatewayClient } from "./client.ts";
import { field } from "./lensViews.ts";

export const disconnectBankAction = "disconnect_bank_connection";

/** Asks the Gateway what disconnecting this bank would do. Nothing is changed. */
export function prepareBankDisconnect(
  gateway: Pick<GatewayClient, "call">,
  itemId: string,
): Promise<Proposal> {
  return prepareAction(
    gateway,
    { action: disconnectBankAction, target: itemId },
    "Your home server returned an invalid or expired proposal. Try again.",
  );
}

/** Approves the reviewed proposal and returns its outcome. Sending it again reads the result and never runs it twice. */
export async function confirmBankDisconnect(
  gateway: Pick<GatewayClient, "call">,
  proposal: Proposal,
): Promise<string> {
  return field(
    await confirmAction(
      gateway,
      disconnectBankAction,
      proposal,
      "Your home server did not return a receipt for this approval. Check the connection list before trying again.",
    ),
  );
}

/** Added to a failure to prepare. The apps' error text does not repeat the server's reason, so this names the likely ones. */
export const bankPrepareHint =
  "The bank may already be disconnected, or your account may not be allowed to change bank connections. Refresh the list, then try again.";

/** Added to a failure to confirm, whose cause the apps do not know. */
export const bankConfirmHint =
  "Send the approval again. If it keeps failing, ask your home server operator to check the Gateway log.";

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
