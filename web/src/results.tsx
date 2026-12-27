import { message, type Arguments, type GatewayClient } from '@sailfold/shared/client';
import { matchesResult } from '@sailfold/shared/query';
import { useState, type ReactNode } from 'react';
import { Button, Failed, followLink, Loading, NoAccess } from './components.tsx';
import { useToolQuery } from './useToolQuery.ts';

export type Navigate = (path: string) => void;

/** A link inside the app. */
export function AppLink({ to, navigate, className, children }: { to: string; navigate: Navigate; className?: string; children: ReactNode }) {
  return (
    <a className={className} href={to} onClick={(event) => followLink(event, to, navigate)}>
      {children}
    </a>
  );
}

export type Item = { id?: string; title: string; detail: string; value?: string; action?: ReactNode };

/** One tool's whole answer, for a screen that projects it as it renders, so its own filters apply at once. */
export function useAnswer(gateway: GatewayClient, tool: string, args?: Arguments, refresh = 0) {
  return useToolQuery<unknown>(gateway, tool, args, (data) => [data], refresh);
}

/** The rows of one tool's answer, with its loading, empty, filter and failure states. */
export function Results({
  gateway,
  tool,
  args,
  what,
  project,
  empty,
  filterable,
  refresh,
}: {
  gateway: GatewayClient;
  tool: string;
  args?: Arguments;
  /** What is being read, for the loading, filter and failure wording. */
  what: string;
  project: (data: unknown) => Item[];
  empty: string;
  filterable?: boolean;
  refresh?: number;
}) {
  const query = useAnswer(gateway, tool, args, refresh);
  const [filter, setFilter] = useState('');
  let items: Item[] | undefined;
  let error = query.error;
  try {
    if (query.items) items = project(query.items[0]);
  } catch (cause) {
    error = message(cause);
  }
  if (query.denied) return <NoAccess action={<Button onClick={query.retry}>Try again</Button>} />;
  if (error) return <Failed message={`${what} could not load. ${error}`} onRetry={query.retry} />;
  if (!items) return <Loading what={what} />;
  const shown = items.filter((item) => matchesResult(item, filter));
  return (
    <>
      {filterable && items.length > 0 && (
        <label className="field">
          <span>Filter {what}</span>
          <input type="search" value={filter} onChange={(event) => setFilter(event.target.value)} autoComplete="off" />
        </label>
      )}
      {shown.length === 0 ? (
        <p className="muted" role="status">
          {items.length === 0 ? empty : 'Nothing matches that filter. Clear it to see everything loaded.'}
        </p>
      ) : (
        <ul className="list">
          {shown.map((item, index) => (
            <li key={item.id ?? index}>
              <div className="row-text">
                <h3>{item.title}</h3>
                {item.value && <p className="small">{item.value}</p>}
                {item.detail && <p className="muted small">{item.detail}</p>}
              </div>
              {item.action && <div className="actions">{item.action}</div>}
            </li>
          ))}
        </ul>
      )}
      <div className="actions">
        <Button kind="tertiary" onClick={query.retry} disabled={query.loading} aria-label={`Refresh ${what}`}>
          {query.loading ? 'Refreshing…' : 'Refresh'}
        </Button>
      </div>
    </>
  );
}
