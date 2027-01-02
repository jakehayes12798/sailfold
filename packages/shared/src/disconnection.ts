// The review and approve steps every connection disconnection shares. Only the action name differs.
import { confirmAction, prepareAction, type Proposal } from "./actions.ts";
import type { GatewayClient } from "./client.ts";
import { field } from "./lensViews.ts";

/** Added to a failure to confirm, whose cause the apps do not know. */
export const disconnectConfirmHint =
  "Send the approval again. If it keeps failing, ask your home server operator to check the Gateway log.";

/** The two steps for one kind of connection, named by the Gateway's action. */
export function disconnection(action: string) {
  return {
    /** Asks the Gateway what disconnecting this connection would do. Nothing is changed. */
    prepare(gateway: Pick<GatewayClient, "call">, target: string): Promise<Proposal> {
      return prepareAction(
        gateway,
        { action, target },
        "Your home server returned an invalid or expired proposal. Try again.",
      );
    },
    /** Approves the reviewed proposal and returns its outcome. Sending it again reads the result and never runs it twice. */
    async confirm(gateway: Pick<GatewayClient, "call">, proposal: Proposal): Promise<string> {
      return field(
        await confirmAction(
          gateway,
          action,
          proposal,
          "Your home server did not return a receipt for this approval. Check the connection list before trying again.",
        ),
      );
    },
  };
}
