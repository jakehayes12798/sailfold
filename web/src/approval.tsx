import { confirmAction, prepareAction, type Proposal } from '@sailfold/shared/actions';
import { approvalStatus } from '@sailfold/shared/activity';
import { message, type GatewayClient } from '@sailfold/shared/client';
import { useEffect, useRef, useState } from 'react';
import { Button, Chip, Note } from './components.tsx';

/** Whether this member can approve actions here. The browser never falls back to calling an action directly. */
export function canApprove(gateway: Pick<GatewayClient, 'has'>): boolean {
  return ['prepare_guardianeye_action', 'confirm_guardianeye_action', 'deny_guardianeye_action'].every((tool) =>
    gateway.has(tool),
  );
}

type State =
  | { step: 'idle'; problem?: string }
  | { step: 'preparing' }
  | { step: 'review'; proposal: Proposal; busy?: boolean; problem?: string }
  /** The confirmation was sent but no answer came back. */
  | { step: 'unknown'; proposal: Proposal; busy?: boolean; problem: string }
  | { step: 'done'; outcome: string };

/**
 * One consequential action under the Gateway's policy: prepare it, show its exact effect, then confirm or deny. The Gateway
 * enforces this; a browser session is refused the direct tool.
 */
export function Approval({
  gateway,
  action,
  target,
  label,
  name,
  onSettled,
}: {
  gateway: GatewayClient;
  action: string;
  target?: string;
  label: string;
  /** Says which record the button is for, to a screen reader. */
  name: string;
  /** Runs when something may have changed, so lists can be read again. It gets the outcome once there is one. */
  onSettled?: (outcome?: string) => void;
}) {
  const [state, setState] = useState<State>({ step: 'idle' });
  // A ref, not state: two clicks in one frame must still send once.
  const sending = useRef(false);
  const panel = useRef<HTMLDivElement>(null);

  useEffect(() => {
    if (state.step === 'review' || state.step === 'unknown') panel.current?.focus();
  }, [state.step]);

  async function once(work: () => Promise<void>) {
    if (sending.current) return;
    sending.current = true;
    try {
      await work();
    } finally {
      sending.current = false;
    }
  }

  const prepare = () =>
    once(async () => {
      setState({ step: 'preparing' });
      try {
        const proposal = await prepareAction(
          gateway,
          { action, ...(target ? { target } : {}) },
          'The Gateway returned an invalid or expired proposal. Try again.',
        );
        setState({ step: 'review', proposal });
      } catch (cause) {
        setState({ step: 'idle', problem: `Nothing was changed. ${message(cause)}` });
      }
      onSettled?.();
    });

  const confirm = (proposal: Proposal) =>
    once(async () => {
      setState((before) => (before.step === 'unknown' ? { ...before, busy: true } : { step: 'review', proposal, busy: true }));
      try {
        const outcome = await confirmAction(gateway, action, proposal, 'The Gateway did not return a receipt for this approval.');
        const result = typeof outcome === 'string' ? outcome : '';
        setState({ step: 'done', outcome: result });
        onSettled?.(result);
      } catch (cause) {
        setState({ step: 'unknown', proposal, problem: message(cause) });
        onSettled?.();
      }
    });

  const deny = (proposal: Proposal) =>
    once(async () => {
      setState({ step: 'review', proposal, busy: true });
      try {
        await gateway.call('deny_guardianeye_action', { proposalId: proposal.proposalId });
        setState({ step: 'done', outcome: 'denied' });
        onSettled?.('denied');
        return;
      } catch (cause) {
        setState({
          step: 'review',
          proposal,
          problem: `The refusal was not recorded, and nothing runs without your approval. ${message(cause)}`,
        });
      }
      onSettled?.();
    });

  if (state.step === 'idle' || state.step === 'preparing')
    return (
      <>
        <Button kind="destructive" aria-label={`${label}: ${name}`} disabled={state.step === 'preparing'} onClick={() => void prepare()}>
          {state.step === 'preparing' ? 'Preparing…' : label}
        </Button>
        {state.step === 'idle' && state.problem && <Note tone="danger">{state.problem}</Note>}
      </>
    );

  if (state.step === 'done') {
    const [kind, words] = approvalStatus(state.outcome);
    return (
      <div role="status">
        <Chip tone={kind === 'completed' ? 'success' : kind === 'denied' ? 'neutral' : 'attention'}>{words}</Chip>
      </div>
    );
  }

  if (state.step === 'unknown')
    return (
      <div className="review" role="group" aria-label={`Unconfirmed: ${name}`} tabIndex={-1} ref={panel}>
        <Note tone="danger">
          The result is not known. {state.problem} Sending the same approval again reads the result and never runs the action twice.
        </Note>
        <div className="actions">
          <Button kind="primary" disabled={state.busy} onClick={() => void confirm(state.proposal)}>
            {state.busy ? 'Checking…' : 'Send the approval again'}
          </Button>
        </div>
      </div>
    );

  return (
    <div
      className="review"
      role="group"
      aria-label={`Review: ${name}`}
      tabIndex={-1}
      ref={panel}
      onKeyDown={(event) => {
        if (event.key === 'Escape') void deny(state.proposal);
      }}
    >
      <p>
        <strong>Review before approving.</strong> {state.proposal.effect}
      </p>
      {state.problem && <Note tone="danger">{state.problem}</Note>}
      <div className="actions">
        <Button kind="destructive" disabled={state.busy} onClick={() => void confirm(state.proposal)}>
          {state.busy ? 'Sending…' : 'Approve'}
        </Button>
        <Button disabled={state.busy} onClick={() => void deny(state.proposal)}>
          Deny
        </Button>
      </div>
    </div>
  );
}
