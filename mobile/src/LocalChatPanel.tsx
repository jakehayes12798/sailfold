import React, { useEffect, useRef, useState } from "react";
import { chatQuestionLimit, message, type Gateway } from "./gateway";
import { Action, Card, Field, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

type Answer = Awaited<ReturnType<Gateway["askChat"]>>;
type Status = Awaited<ReturnType<Gateway["chatStatus"]>>;

export function LocalChatPanel({ gateway }: { gateway: Gateway }) {
  const { ready, revision } = useScreenSession();
  return ready ? <ChatPanel key={revision} gateway={gateway} /> : null;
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
      {!status && <Action title="Check chat availability again" onPress={() => setRetryStatus((n) => n + 1)} />}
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
              {answer.sources.length === 0
                ? <Label kind="caption">No sources were returned for this answer.</Label>
                : <Action title={showSources ? "Hide source lookups" : "Show source lookups"}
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
