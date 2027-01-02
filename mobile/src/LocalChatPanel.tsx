import React, { useEffect, useRef, useState } from "react";
import { canApprove, confirmAction, denyAction, type ReviewedAction } from "@sailfold/shared/actions";
import { approvalName, approvalStatus } from "@sailfold/shared/activity";
import { chatQuestionLimit, message, type Gateway } from "./gateway";
import { Action, Card, Field, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

type Answer = Awaited<ReturnType<Gateway["askChat"]>>;
type Status = Awaited<ReturnType<Gateway["chatStatus"]>>;

export function LocalChatPanel({ gateway }: { gateway: Gateway }) {
  // Not tied to `ready`: the hidden page is not displayed, and unmounting would abort the question and lose a proposal.
  const { revision } = useScreenSession();
  return <ChatPanel key={revision} gateway={gateway} />;
}

function ChatPanel({ gateway }: { gateway: Gateway }) {
  const [status, setStatus] = useState<Status>();
  const [retryStatus, setRetryStatus] = useState(0);
  const [question, setQuestion] = useState("");
  const [answer, setAnswer] = useState<Answer>();
  const [error, setError] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [showSources, setShowSources] = useState(false);
  const waiting = useRef<AbortController | null>(null);

  useEffect(() => {
    const check = new AbortController();
    setStatus(undefined);
    setQuestion("");
    setAnswer(undefined);
    setError(undefined);
    setBusy(false);
    setShowSources(false);
    void gateway.chatStatus(check.signal).then(
      (result) => { if (!check.signal.aborted && !gateway.closed) setStatus(result); },
      (reason: unknown) => { if (!check.signal.aborted && !gateway.closed) setError(message(reason)); },
    );
    return () => {
      check.abort();
      waiting.current?.abort();
      waiting.current = null;
    };
  }, [gateway, retryStatus]);

  async function ask() {
    const prompt = question.trim();
    if (!prompt || waiting.current || gateway.closed) return;
    const pending = new AbortController();
    waiting.current = pending;
    setBusy(true);
    setAnswer(undefined);
    setError(undefined);
    setShowSources(false);
    try {
      const result = await gateway.askChat(prompt, pending.signal);
      if (!pending.signal.aborted && !gateway.closed) setAnswer(result);
    } catch (reason) {
      if (!pending.signal.aborted && !gateway.closed) setError(message(reason));
    } finally {
      if (waiting.current === pending) {
        waiting.current = null;
        setBusy(false);
      }
    }
  }

  function cancel() {
    waiting.current?.abort();
    waiting.current = null;
    setBusy(false);
  }

  if (gateway.closed || (status && !status.enabled && !status.problem)) return null;
  if (!status && !error) return null;
  return (
    <Card>
      <Label kind="heading">GuardianAI</Label>
      {!!status?.problem && <Label kind="alert">{status.problem}</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
      {(!status || (!status.enabled && !!status.problem)) && <Action title="Check chat availability again" onPress={() => setRetryStatus((n) => n + 1)} />}
      {status?.enabled && (
        <>
          <Field label="Ask about your household" value={question} onChangeText={setQuestion}
            maxLength={chatQuestionLimit} multiline editable={!busy} />
          {busy ? (
            <>
              <Label kind="status">Waiting for the home server…</Label>
              <Action title="Cancel question" onPress={cancel} />
            </>
          ) : <Action title={error ? "Retry question" : "Ask"} primary disabled={!question.trim()} onPress={ask} />}
          {answer && (
            <>
              <Label kind="heading">AI-generated answer</Label>
              <Label>{answer.answer}</Label>
              {answer.sources.some((source) => source.failed || source.truncated) &&
                <Label kind="alert">Some lookups failed or returned partial results. Check the sources before relying on the answer.</Label>}
              {answer.proposal && <ChatDecision key={answer.proposal.proposalId} gateway={gateway} proposal={answer.proposal} />}
              {answer.sources.length === 0 && !answer.proposal
                ? <Label kind="caption">No sources were returned for this answer.</Label>
                : answer.sources.length > 0 && <Action title={showSources ? "Hide source lookups" : "Show source lookups"}
                    onPress={() => setShowSources((shown) => !shown)} />}
              {showSources && answer.sources.map((source, index) => (
                <Card key={index}>
                  <Label kind="heading">{source.tool.replaceAll("_", " ")}</Label>
                  {source.failed && <Label kind="alert">Lookup failed</Label>}
                  {source.truncated && <Label kind="alert">Partial result</Label>}
                  {source.arguments !== "{}" && <Label>{source.arguments}</Label>}
                  <Label>{source.records}</Label>
                </Card>
              ))}
            </>
          )}
        </>
      )}
    </Card>
  );
}

type Choice = "approve" | "decline";
type Decision =
  | { step: "review" }
  | { step: "sending"; choice: Choice }
  | { step: "retry"; choice: Choice; problem: string }
  | { step: "done"; outcome: string };

function ChatDecision({ gateway, proposal }: { gateway: Gateway; proposal: ReviewedAction }) {
  const [decision, setDecision] = useState<Decision>({ step: "review" });
  const inFlight = useRef<symbol | undefined>(undefined);

  useEffect(() => () => { inFlight.current = undefined; }, [gateway]);

  async function decide(choice: Choice) {
    if (inFlight.current || gateway.closed || !canApprove(gateway)) return;
    const request = Symbol();
    inFlight.current = request;
    setDecision({ step: "sending", choice });
    try {
      const outcome = choice === "approve"
        ? await confirmAction(gateway, proposal.action, proposal, "The home server returned an invalid approval receipt. Retry this decision or check Authority.")
        : await denyAction(gateway, proposal, proposal.action);
      if (typeof outcome !== "string")
        throw new Error("The home server did not return a decision. Retry this decision or check Authority.");
      if (inFlight.current === request && !gateway.closed) setDecision({ step: "done", outcome });
    } catch (cause) {
      if (inFlight.current === request && !gateway.closed)
        setDecision({ step: "retry", choice, problem: message(cause) });
    } finally {
      if (inFlight.current === request) inFlight.current = undefined;
    }
  }

  if (decision.step === "done") {
    const [kind, words] = approvalStatus(decision.outcome);
    return <Label kind={kind === "failed" ? "alert" : "status"}>{words}</Label>;
  }
  if (!canApprove(gateway))
    return <Label kind="alert">This session cannot decide the request. Sign in with write access and ask again.</Label>;

  return (
    <Card>
      <Label kind="heading">{approvalName(proposal.action)}</Label>
      <Label>{proposal.effect}</Label>
      {decision.step === "sending" && <Label kind="status">Sending decision…</Label>}
      {decision.step === "retry" && (
        <>
          <Label kind="alert">{decision.problem}</Label>
          <Action title={decision.choice === "approve" ? "Retry approval" : "Retry decline"}
            onPress={() => decide(decision.choice)} />
        </>
      )}
      {decision.step === "review" && (
        <>
          <Action title="Approve change" primary onPress={() => decide("approve")} />
          <Action title="Decline change" onPress={() => decide("decline")} />
        </>
      )}
    </Card>
  );
}
