import type { GatewayClient } from '@sailfold/shared/client';
import type { View } from '@sailfold/shared/lensViews';
import { matchesResult } from '@sailfold/shared/query';
import { useId, useState, type MouseEvent, type ReactNode } from 'react';
import { Button, Failed, Loading, NoAccess, followLink } from '../components.tsx';
import { useToolQuery } from '../useToolQuery.ts';

/** Column headings for a view shown as a table: what its title, detail and value hold. */
export type Columns = { title: string; detail: string; value?: string };

export type RecordsProps = {
  title: string;
  items?: Item[];
  columns?: Columns;
  emptyMessage?: string;
  filterable?: boolean;
  /** The name the filter is remembered under, so two sections on a page do not share one. */
  filterKey: string;
  /** Where a row leads, for rows that have a page of their own. */
  link?: (item: Item) => string | undefined;
  /** A control shown with a row, such as its photos. */
  action?: (item: Item) => ReactNode;
  /** The row whose page is open. */
  current?: string;
  open: (path: string) => void;
};

export type Item = ReturnType<View['project']>[number];

const limit = 10;

// The filter is kept in the history entry, so reload, Back and Forward restore it and it never reaches a server log.
function savedFilter(key: string): string {
  const value = (globalThis.history?.state as { filters?: Record<string, unknown> } | null)?.filters?.[key];
  return typeof value === 'string' ? value : '';
}

function saveFilter(key: string, value: string) {
  const state = (history.state ?? {}) as { filters?: Record<string, string> };
  history.replaceState({ ...state, filters: { ...state.filters, [key]: value } }, '');
}

/** The list pattern every Lens uses: a table when it has columns, otherwise a stacked list. */
export function RecordList({
  title,
  items,
  columns,
  emptyMessage = 'No records are available in this view.',
  filterable,
  filterKey,
  link,
  action,
  current,
  open,
}: RecordsProps) {
  const [, setTyped] = useState(0);
  const [expanded, setExpanded] = useState(false);
  const field = useId();
  const filter = filterable ? savedFilter(filterKey) : '';
  const change = (value: string) => {
    saveFilter(filterKey, value);
    setTyped((count) => count + 1);
  };
  if (!items) return null;
  if (!items.length) return <p className="muted records-empty">{emptyMessage}</p>;
  const matching = items.filter((item) => matchesResult(item, filter));
  const shown = expanded ? matching : matching.slice(0, limit);
  const values = columns?.value !== undefined;

  const name = (item: Item) => {
    const to = link?.(item);
    if (!to) return item.title;
    return (
      <a
        href={to}
        aria-current={to === current ? 'page' : undefined}
        onClick={(event: MouseEvent<HTMLAnchorElement>) => followLink(event, to, open)}
      >
        {item.title}
      </a>
    );
  };

  return (
    <>
      {filterable && (
        <div className="filter">
          <label htmlFor={field}>Filter {title}</label>
          <input id={field} type="search" value={filter} autoComplete="off" onChange={(event) => change(event.target.value)} />
          <p className="muted small" role="status">
            {filter ? `${matching.length} of ${items.length} loaded match.` : `Searches the ${items.length} loaded here.`}
          </p>
        </div>
      )}
      {!matching.length ? (
        <p className="muted records-empty">No matching records. Clear the filter to see all loaded records.</p>
      ) : columns ? (
        <table className="records">
          <thead>
            <tr>
              <th scope="col">{columns.title}</th>
              <th scope="col">{columns.detail}</th>
              {values && <th scope="col">{columns.value}</th>}
            </tr>
          </thead>
          <tbody>
            {shown.map((item, index) => (
              <tr key={index}>
                <th scope="row">
                  {name(item)}
                  {action?.(item)}
                </th>
                <td>{item.detail}</td>
                {values && <td className={item.flagged ? 'flagged' : undefined}>{item.value}</td>}
              </tr>
            ))}
          </tbody>
        </table>
      ) : (
        <ul className="entries">
          {shown.map((item, index) => (
            <li key={index}>
              <h3>{name(item)}</h3>
              {item.value && <p className={item.flagged ? 'flagged' : undefined}>{item.value}</p>}
              <p className="muted small">{item.detail}</p>
              {action?.(item)}
            </li>
          ))}
        </ul>
      )}
      {matching.length > limit && (
        <Button kind="tertiary" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
          {expanded ? 'Show less' : `Show all (${matching.length})`}
        </Button>
      )}
    </>
  );
}

/**
 * One view of a Lens: asks the Gateway, then shows loading, denied, failed, empty or the records.
 * The Gateway authorizes the call; nothing is shown that it did not return.
 */
export function Records({
  gateway,
  view,
  onRefresh,
  ...list
}: { gateway: GatewayClient; view: View; onRefresh?: () => void } & Omit<RecordsProps, 'title' | 'items' | 'filterKey' | 'emptyMessage'>) {
  const { items, error, loading, checkedAt, denied, retry } = useToolQuery<Item>(gateway, view.tool, view.args, view.project);
  const pending = !items && !error;
  const again = () => {
    retry();
    onRefresh?.();
  };
  return (
    <section className="records-section" aria-label={view.title}>
      <header>
        <h2>{view.title}</h2>
        {checkedAt && <p className="muted small">Checked {new Date(checkedAt).toLocaleTimeString()}</p>}
        <Button kind="tertiary" disabled={loading || pending} onClick={again} aria-label={`Refresh ${view.title}`}>
          {loading ? 'Refreshing…' : 'Refresh'}
        </Button>
      </header>
      {denied ? (
        <NoAccess action={<Button onClick={again}>Try again</Button>} />
      ) : error ? (
        <Failed message={error} onRetry={again} />
      ) : !items ? (
        <Loading what={view.title} />
      ) : (
        <RecordList {...list} title={view.title} items={items} filterKey={view.tool} emptyMessage={view.emptyMessage} />
      )}
    </section>
  );
}
