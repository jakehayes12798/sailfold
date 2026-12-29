import { emptyId, isUuid, object, GatewayError, type GatewayClient } from "./client.ts";
import { field } from "./lensViews.ts";

const identifier = (value: unknown): value is string => isUuid(value) && value !== emptyId;

export type Proposal = {
  proposalId: string;
  hash: string;
  idempotencyKey: string;
  effect: string;
};

const approvalTools = ["prepare_sailfold_action", "confirm_sailfold_action", "deny_sailfold_action"];

/** Whether this member can approve actions in an app. An app never falls back to calling an action directly. */
export function canApprove(gateway: Pick<GatewayClient, "has">): boolean {
  return approvalTools.every((tool) => gateway.has(tool));
}

/** Records that the member refused a proposal. Nothing runs without an approval, whether or not this succeeds. */
export async function denyAction(gateway: Pick<GatewayClient, "call">, proposal: Proposal): Promise<void> {
  await gateway.call("deny_sailfold_action", { proposalId: proposal.proposalId });
}

// The gateway's two-step flow for actions a registered native session may not call directly.
export async function prepareAction(
  gateway: Pick<GatewayClient, "call">,
  args: { action: string; target?: string },
  invalid: string,
): Promise<Proposal> {
  const { proposalId, hash, idempotencyKey, action, effect, expiresAt } = object(
    await gateway.call("prepare_sailfold_action", args),
  );
  const deadline = Date.parse(field(expiresAt));
  if (
    action !== args.action ||
    !identifier(proposalId) ||
    !identifier(idempotencyKey) ||
    typeof hash !== "string" || !/^[a-f0-9]{64}$/i.test(hash) ||
    typeof effect !== "string" || !effect.trim() ||
    !Number.isFinite(deadline) || deadline <= Date.now()
  )
    throw new GatewayError(invalid);
  return { proposalId, hash, idempotencyKey, effect };
}

export async function confirmAction(
  gateway: Pick<GatewayClient, "call">,
  expected: string,
  proposal: Proposal,
  mismatch: string,
): Promise<unknown> {
  const { proposalId, hash, idempotencyKey } = proposal;
  const { action, id, outcome, receiptId } = object(
    await gateway.call("confirm_sailfold_action", { proposalId, hash, idempotencyKey }),
  );
  if (action !== expected || id !== proposalId || !identifier(receiptId))
    throw new GatewayError(mismatch);
  return outcome;
}
