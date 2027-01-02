import { message } from '@sailfold/shared/client';
import { approvalName } from '@sailfold/shared/activity';
import { useEffect, useState, useSyncExternalStore, type FormEvent } from 'react';
import { formatJson } from './json.ts';
import { Button, Failed, Loading } from './components.tsx';
import { Approval } from './approval.tsx';
import { chatQuestionLimit, type ChatAnswer, type ChatState, type WebGateway } from './gateway.ts';

/** `decided` is the outcome of the answer's proposal, once the member has approved or denied it. */
type Exchange = { id: number; question: string; answer?: ChatAnswer; error?: string; decided?: string };

// Kept in the page's memory only, for this connection, so an answer still arrives after the member looks at another page.
function conversation() {
  let list: Exchange[] = [];
  let next = 1;
  const listeners = new Set<() => void>();
  const set = (change: (before: Exchange[]) => Exchange[]) => {
    list = change(list);
    listeners.forEach((listener) => listener());
  };
  return {
    read: () => list,
    subscribe: (listener: () => void) => {
      listeners.add(listener);
      return () => void listeners.delete(listener);
    },
    decide: (id: number, decided: string) =>
      set((before) => before.map((item) => (item.id === id ? { ...item, decided } : item))),
    clear: () => set((before) => before.filter((item) => !item.answer && !item.error)),
    async ask(gateway: WebGateway, question: string) {
      const id = next++;
      const settle = (result: Partial<Exchange>) =>
        set((before) => before.map((item) => (item.id === id ? { ...item, ...result } : item)));
      set((before) => [{ id, question }, ...before]);
      try {
        settle({ answer: await gateway.ask(question) });
      } catch (cause) {
        settle({ error: message(cause) });
      }
    },
  };
}

const conversations = new WeakMap<WebGateway, ReturnType<typeof conversation>>();

function conversationOf(gateway: WebGateway) {
  let found = conversations.get(gateway);
  if (!found) conversations.set(gateway, (found = conversation()));
  return found;
}

function Answer({ answer, gateway, decided, onDecided }: {
  answer: ChatAnswer;
  gateway: WebGateway;
  decided?: string;
  onDecided: (outcome: string) => void;
}) {
  return (
    <>
      <p className="chat-text">{answer.answer}</p>
      {answer.proposal && (
        <Approval key={answer.proposal.proposalId} gateway={gateway} action={answer.proposal.action}
          prepared={answer.proposal} name={approvalName(answer.proposal.action)} label="Review proposed change" settled={decided}
          onSettled={(outcome) => outcome !== undefined && onDecided(outcome)} />
      )}
      {answer.sources.length === 0 && !answer.proposal ? (
        <p className="muted small">No records were read for this answer, so do not rely on it for facts about your household.</p>
      ) : answer.sources.length > 0 && (
        <details>
          <summary>Records this came from ({answer.sources.length})</summary>
          {answer.sources.map((source, index) => (
            <section key={index}>
              <h3>
                {source.tool.replaceAll('_', ' ')}
                {source.failed ? ' (not read)' : ''}
              </h3>
              <p className="muted small">Asked with {source.arguments}</p>
              <pre className="chat-records">{formatJson(source.records)}</pre>
              {source.truncated && <p className="muted small">Only the start of this result was given to the model.</p>}
            </section>
          ))}
        </details>
      )}
    </>
  );
}

/** Free-text questions answered by the household's own model. Shown only when the Gateway has one set up. */
export function Chat({ gateway }: { gateway: WebGateway }) {
  const store = conversationOf(gateway);
  const exchanges = useSyncExternalStore(store.subscribe, store.read, store.read);
  const [state, setState] = useState<ChatState | { failed: string }>();
  const [attempt, setAttempt] = useState(0);
  const [question, setQuestion] = useState('');
  const waiting = exchanges.some((item) => !item.answer && !item.error);

  useEffect(() => {
    let current = true;
    setState(undefined);
    gateway.chatState().then(
      (value) => current && setState(value),
      (cause) => current && setState({ failed: message(cause) }),
    );
    return () => void (current = false);
  }, [gateway, attempt]);

  if (!state) return null;
  if ('failed' in state)
    return (
      <Failed
        message={`Free questions could not be checked. ${state.failed} The guided questions still work.`}
        onRetry={() => setAttempt((count) => count + 1)}
      />
    );
  if (!state.enabled)
    return state.problem ? (
      <p className="context" role="status">
        Free questions are off because of a settings problem. {state.problem}
      </p>
    ) : null;

  function submit(event: FormEvent) {
    event.preventDefault();
    const text = question.trim();
    if (!text || waiting) return;
    setQuestion('');
    void store.ask(gateway, text);
  }

  return (
    <section aria-label="Your own questions">
      <h2>Ask in your own words</h2>
      <p className="muted small">
        A model on your home server reads records you have access to. For supported changes, review the exact effect
        before approving it. Check the records behind answers.
        Each question is answered on its own. Email questions search your mail provider, film and show questions search your media
        server, and weather comes from the National Weather Service.
      </p>
      <form onSubmit={submit}>
        <label className="field">
          <span>Your question</span>
          <input
            type="text"
            value={question}
            maxLength={chatQuestionLimit}
            onChange={(event) => setQuestion(event.target.value)}
            autoComplete="off"
          />
        </label>
        <div className="actions">
          <Button type="submit" kind="primary" disabled={waiting || !question.trim()}>
            Ask
          </Button>
          {exchanges.some((item) => item.answer || item.error) && (
            <Button kind="tertiary" onClick={store.clear}>
              Clear answers
            </Button>
          )}
        </div>
      </form>
      {exchanges.map((item) => (
        <article className="answer" key={item.id} aria-live="polite">
          <h2>{item.question}</h2>
          {item.answer ? (
            <Answer answer={item.answer} gateway={gateway} decided={item.decided}
              onDecided={(outcome) => store.decide(item.id, outcome)} />
          ) : item.error ? (
            <Failed
              message={`This question could not be answered. ${item.error}`}
              onRetry={() => void (waiting || store.ask(gateway, item.question))}
            />
          ) : (
            <Loading what="the answer, which can take a minute or two" />
          )}
        </article>
      ))}
    </section>
  );
}
