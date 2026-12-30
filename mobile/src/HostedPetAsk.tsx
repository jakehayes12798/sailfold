import React, { useEffect, useRef, useState } from "react";
import { GatewayError, message, object, type Gateway } from "./gateway";
import { Action, Card, DecisionModal, Field, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

export const hostedPetTool = "ask_hosted_about_pet";
const localPetTool = "ask_local_about_pet";
const maxQuestion = 600;
/** Earlier turns re-sent with each follow-up; matches the Gateway limits. */
export const maxThreadTurns = 6;
const maxHistoryAnswer = 1000;

export type PetTurn = { question: string; answer: string };

/** Keeps the newest turns that the Gateway accepts as thread history. */
export function threadHistory(turns: PetTurn[]): PetTurn[] {
  return turns
    .filter((turn) => turn.answer.length <= maxHistoryAnswer)
    .slice(-maxThreadTurns);
}

export function HostedPetAsk({
  gateway,
  petId,
  openRecord,
}: {
  gateway: Gateway;
  petId: string;
  openRecord: () => void;
}) {
  const { ready, revision } = useScreenSession();
  const [question, setQuestion] = useState("");
  const [review, setReview] = useState(false);
  const [turns, setTurns] = useState<PetTurn[]>([]);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState<{ revision: number; answer?: string; error?: string }>();
  const version = useRef(0);
  const pending = useRef(false);
  const local = gateway.has(localPetTool);
  const tool = local ? localPetTool : hostedPetTool;

  useEffect(() => {
    setQuestion("");
    setReview(false);
    setStatus(undefined);
    setTurns([]);
    setBusy(false);
    return () => {
      ++version.current;
      pending.current = false;
    };
  }, [gateway, ready, revision, petId]);

  async function send() {
    const prompt = question.trim();
    if (!ready || (!local && !review) || pending.current || !prompt || !gateway.has(tool)) return;
    const generation = version.current;
    pending.current = true;
    setBusy(true);
    setStatus(undefined);
    try {
      const result = object(await gateway.call(tool, {
        petId,
        question: prompt,
        ...(local ? {} : { shareWithHostedModel: true }),
        history: threadHistory(turns),
      }, local ? { timeoutMs: 610000 } : undefined));
      if (generation !== version.current) return;
      if (result.petId !== petId || typeof result.answer !== "string" || !result.answer.trim() ||
          result.answer.length > 4000 || result.source !== "Selected pet record") {
        throw new GatewayError("The answer did not match the selected pet. Reopen the pet record and ask again.");
      }
      setStatus({ revision, answer: result.answer });
      setTurns((earlier) => [...earlier, { question: prompt, answer: result.answer as string }].slice(-maxThreadTurns));
      setQuestion("");
      setReview(false);
    } catch (reason) {
      if (generation === version.current) {
        setStatus({ revision, error: message(reason) });
        setReview(false);
      }
    } finally {
      if (generation === version.current) {
        pending.current = false;
        setBusy(false);
      }
    }
  }

  if (!ready || !gateway.has(tool)) return null;
  const current = status?.revision === revision ? status : undefined;
  return (
    <Card>
      <Label kind="heading">Ask about this pet</Label>
      <Label>{local ? "The model on your home server answers using selected pet care facts."
        : "Your home server can send one question and selected care facts to its configured AI provider."}</Label>
      <Field
        label="Question about this pet"
        maxLength={maxQuestion}
        multiline
        editable={!review && !busy}
        onChangeText={setQuestion}
        value={question}
      />
      {local ? (
        <Action title="Ask local model" primary disabled={busy || !question.trim()} busy={busy && "Asking…"} onPress={send} />
      ) : review ? (
        <DecisionModal title="Send to the hosted AI provider?" busy={busy} dismiss={() => setReview(false)}>
          <Label>Send the question and selected pet facts to the hosted AI provider?</Label>
          <Label>{question.trim()}</Label>
          {busy && <Label kind="status">Waiting for the hosted answer…</Label>}
          <Action title="Send question and pet facts" primary disabled={busy} busy={busy && "Sending…"} onPress={send} />
          <Action title="Cancel" disabled={busy} onPress={() => setReview(false)} />
        </DecisionModal>
      ) : (
        <Action title="Review hosted sharing" disabled={!question.trim()} onPress={() => setReview(true)} />
      )}
      {busy && <Label kind="status">{local ? "Waiting for your home server…" : "Waiting for the hosted answer…"}</Label>}
      {!!current?.error && <Label kind="alert">{current.error}</Label>}
      {turns.length > 1 && (
        <>
          <Label kind="heading">Earlier in this conversation</Label>
          {turns.slice(0, -1).map((turn, index) => (
            <Label key={index}>{`You: ${turn.question}\nAnswer: ${turn.answer}`}</Label>
          ))}
        </>
      )}
      {turns.length > 0 && <Action title="New conversation" disabled={busy} onPress={() => { setTurns([]); setStatus(undefined); }} />}
      {!!current?.answer && (
        <>
          <Label kind="heading">AI-generated answer</Label>
          <Label>{current.answer}</Label>
          <Label kind="caption">Source context: selected pet record</Label>
          <Action title="Review source pet record" onPress={openRecord} />
        </>
      )}
    </Card>
  );
}
