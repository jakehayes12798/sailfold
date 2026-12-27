import { petIdFromRoute } from '@sailfold/shared/routes';
import { questions } from '@sailfold/shared/questions';
import { useEffect, useRef, useState, type FormEvent } from 'react';
import type { WebGateway } from './gateway.ts';
import { askContext } from './askRoute.ts';
import { Chat } from './chat.tsx';
import { Button, Empty, PageHeader } from './components.tsx';
import { lensPath, lenses } from './lenses/routes.ts';
import { AppLink, Results, type Navigate } from './results.tsx';

type Asked = { context?: string; tool: string };

const sameAs = (a: Asked) => (b: Asked) => a.tool === b.tool && a.context === b.context;

// Kept in the page's memory only, for this connection: Sailfold does not save what a member asks.
const conversations = new WeakMap<WebGateway, Asked[]>();

/** The curated questions, the same as the phone's, and free questions when a local model is set up. */
export function Ask({ gateway, path, navigate }: { gateway: WebGateway; path: string; navigate: Navigate }) {
  const context = askContext(path);
  const [asked, setAsked] = useState<Asked[]>(() => conversations.get(gateway) ?? []);
  const [filter, setFilter] = useState('');
  const [focus, setFocus] = useState(0);
  const newest = useRef<HTMLHeadingElement>(null);
  const choices = questions(gateway, context, filter);

  useEffect(() => {
    conversations.set(gateway, asked);
  }, [gateway, asked]);

  // The keyboard and a screen reader follow the answer that was just asked for.
  useEffect(() => {
    if (focus) newest.current?.focus();
  }, [focus]);

  function ask(tool: string) {
    const next = { context, tool };
    setAsked((before) => [next, ...before.filter((item) => !sameAs(next)(item))]);
    setFocus((count) => count + 1);
  }

  function submit(event: FormEvent) {
    event.preventDefault();
    if (choices[0]) ask(choices[0].tool);
  }

  // A question that the member may no longer ask disappears with its answer.
  const answers = asked.flatMap((item) => {
    const question = questions(gateway, item.context).find((entry) => entry.tool === item.tool);
    return question ? [{ ...item, question }] : [];
  });

  return (
    <>
      <PageHeader title="Ask" context="Questions answered from the facts you have access to" />
      {context && (
        <p className="context">
          Showing questions about {petIdFromRoute(context) ? 'one pet' : context}.{' '}
          <AppLink to="/dashboard/ask" navigate={navigate}>
            See all questions
          </AppLink>
        </p>
      )}
      <div className="split">
        <section aria-label="Answers">
          {!context && <Chat gateway={gateway} />}
          {answers.length === 0 ? (
            <Empty title="No questions yet">
              Choose a question to read the facts you have access to. No message is sent to an AI provider.
            </Empty>
          ) : (
            <>
              <div className="actions">
                <Button kind="tertiary" onClick={() => setAsked([])}>
                  Clear conversation
                </Button>
              </div>
              {answers.map(({ context: about, tool, question }, index) => (
                <article className="answer" key={`${about ?? ''}|${tool}`}>
                  <h2 tabIndex={-1} ref={index === 0 ? newest : undefined}>
                    {question.prompt}
                  </h2>
                  <p className="muted small">Facts retrieved from {question.lens}</p>
                  <Results
                    gateway={gateway}
                    tool={question.tool}
                    args={question.args}
                    what={question.title}
                    project={question.project}
                    empty={question.emptyMessage ?? 'No records are available for this question.'}
                  />
                  <p className="small">
                    <AppLink
                      to={lensPath(lenses.find((lens) => lens.name === question.lens)?.id, petIdFromRoute(about))}
                      navigate={navigate}
                    >
                      Open {question.lens}
                    </AppLink>
                  </p>
                </article>
              ))}
            </>
          )}
        </section>
        <aside aria-label="Questions">
          <h2>Guided questions</h2>
          <form className="field" onSubmit={submit} role="search">
            <label htmlFor="ask-filter">Find a question (Enter asks the first match)</label>
            <input id="ask-filter" type="search" value={filter} onChange={(event) => setFilter(event.target.value)} autoComplete="off" />
          </form>
          {choices.length === 0 ? (
            <p className="muted" role="status">
              {filter ? 'No questions match. Clear the search to see the rest.' : 'No guided questions are available with your access.'}
            </p>
          ) : (
            <ul className="choices">
              {choices.map((choice) => (
                <li key={choice.tool}>
                  <Button onClick={() => ask(choice.tool)}>{choice.prompt}</Button>
                </li>
              ))}
            </ul>
          )}
        </aside>
      </div>
    </>
  );
}
