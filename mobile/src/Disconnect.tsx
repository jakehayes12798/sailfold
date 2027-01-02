import React, { useEffect, useRef, useState } from "react";
import { denyAction, type Proposal } from "@sailfold/shared/actions";
import { type Gateway, message } from "./gateway";
import { Action, DecisionModal, Label } from "./ui";

type Step =
  | { at: "preparing" }
  /** Nothing was approved, so there is only the reason to read. */
  | { at: "stopped"; problem: string }
  | { at: "review"; proposal: Proposal; busy?: "approve" | "cancel" }
  /** The approval was sent but no answer came back. */
  | { at: "unknown"; proposal: Proposal; busy?: "approve"; problem: string };

/** What differs between the connections that can be disconnected. The rules come from packages/shared. */
export type Disconnection = {
  prepare: (gateway: Pick<Gateway, "call">, id: string) => Promise<Proposal>;
  /** Approves the proposal and returns its outcome. */
  confirm: (gateway: Pick<Gateway, "call">, proposal: Proposal) => Promise<string>;
  /** What an outcome means, or "denied". */
  text: (outcome: string) => string;
  prepareHint: string;
  confirmHint: string;
};

/**
 * One bank or health system disconnection: the Gateway's exact effect, then the member's approval or refusal.
 * `finish` runs once, with what happened when something was decided, so the screen can read the list again.
 */
export function Disconnect({
  gateway,
  kind,
  target,
  name,
  finish,
}: {
  gateway: Gateway;
  kind: Disconnection;
  target: string;
  name: string;
  finish: (result?: string) => void;
}) {
  const [step, setStep] = useState<Step>({ at: "preparing" });
  const pending = useRef(false);
  const alive = useRef(true);

  function show(next: Step) {
    if (alive.current) setStep(next);
  }

  useEffect(() => {
    alive.current = true;
    kind.prepare(gateway, target).then(
      (proposal) => show({ at: "review", proposal }),
      (cause) =>
        show({ at: "stopped", problem: "Nothing was changed. " + message(cause) + " " + kind.prepareHint }),
    );
    return () => {
      alive.current = false;
    };
  }, []);

  // One send at a time, so a double tap cannot approve or refuse twice.
  async function once(send: () => Promise<void>) {
    if (pending.current) return;
    pending.current = true;
    try {
      await send();
    } finally {
      pending.current = false;
    }
  }

  const confirm = (proposal: Proposal) =>
    once(async () => {
      setStep((before) =>
        before.at === "unknown" ? { ...before, busy: "approve" } : { at: "review", proposal, busy: "approve" },
      );
      try {
        const outcome = await kind.confirm(gateway, proposal);
        if (alive.current) finish(kind.text(outcome));
      } catch (cause) {
        show({ at: "unknown", proposal, problem: message(cause) + " " + kind.confirmHint });
      }
    });

  const cancel = (proposal: Proposal) =>
    once(async () => {
      setStep({ at: "review", proposal, busy: "cancel" });
      try {
        await denyAction(gateway, proposal);
        if (alive.current) finish(kind.text("denied"));
      } catch (cause) {
        show({
          at: "stopped",
          problem:
            "The refusal was not recorded, and nothing runs without your approval. " + message(cause),
        });
      }
    });

  const busy = (step.at === "review" || step.at === "unknown") && !!step.busy;
  const dismiss = () => {
    if (step.at === "review") void cancel(step.proposal);
    else finish();
  };

  return (
    <DecisionModal title={"Disconnect " + name + "?"} busy={busy} dismiss={dismiss}>
      {step.at === "preparing" && <Label kind="status">Reading what disconnecting would do…</Label>}
      {step.at === "review" && <Label>{step.proposal.effect}</Label>}
      {busy && <Label kind="status">Sending your answer…</Label>}
      {step.at === "stopped" && <Label kind="alert">{step.problem}</Label>}
      {step.at === "unknown" && (
        <Label kind="alert">
          {"The result is not known. " +
            step.problem +
            " Sending the same approval again reads the result and never runs the action twice."}
        </Label>
      )}
      {step.at === "review" && (
        <Action title="Disconnect" primary disabled={busy} busy={step.busy === "approve" && "Disconnecting…"} onPress={() => void confirm(step.proposal)} />
      )}
      {step.at === "unknown" && (
        <Action title="Send the approval again" primary disabled={busy} busy={busy && "Sending…"} onPress={() => void confirm(step.proposal)} />
      )}
      <Action
        title={step.at === "review" || step.at === "preparing" ? "Cancel" : "Close"}
        disabled={busy}
        busy={step.at === "review" && step.busy === "cancel" && "Cancelling…"}
        onPress={dismiss}
      />
    </DecisionModal>
  );
}
