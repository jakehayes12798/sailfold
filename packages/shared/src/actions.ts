import { object, GatewayError, type GatewayClient } from "./client.ts";
import { field } from "./lensViews.ts";

const empty = "00000000-0000-0000-0000-000000000000";
export function validVersion(value: unknown): value is string {
  return (
    typeof value === "string" &&
    /^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i.test(value)
  );
}
const identifier = (value: unknown): value is string => validVersion(value) && value !== empty;

export type Proposal = {
  proposalId: string;
  hash: string;
  idempotencyKey: string;
  effect: string;
};

// The gateway's two-step flow for actions a registered native session may not call directly.
export async function prepareAction(
  gateway: Pick<GatewayClient, "call">,
  args: { action: string; target?: string },
  invalid: string,
): Promise<Proposal> {
  const { proposalId, hash, idempotencyKey, action, effect, expiresAt } = object(
    await gateway.call("prepare_guardianeye_action", args),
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
    await gateway.call("confirm_guardianeye_action", { proposalId, hash, idempotencyKey }),
  );
  if (action !== expected || id !== proposalId || !identifier(receiptId))
    throw new GatewayError(mismatch);
  return outcome;
}
