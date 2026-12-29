import { useCallback, useEffect, useMemo, useState, type FormEvent, type ReactNode, useRef } from 'react';
import {
  adminClient,
  columnGroup,
  followKey,
  matchingTables,
  recordRequest,
  type AdminClient,
  type Filter,
  type Group,
  type Row,
  type Rows,
  type RowsRequest,
  type Table,
} from './api.ts';
import { Button, Failed, Loading } from '../components.tsx';
import { formatJson } from '../json.ts';
import './admin.css';

type View = { kind: 'home' } | { kind: 'rows'; request: RowsRequest } | { kind: 'record'; request: RowsRequest } | { kind: 'schema'; table: string };

/** Loads something, showing its loading and error states, and loads again when the key changes. */
function Loaded<T>({
  what,
  load,
  loadKey,
  children,
}: {
  /** What is being read, for the loading words. */
  what: string;
  load: () => Promise<T>;
  loadKey: string;
  children: (value: T) => ReactNode;
}) {
  const [state, setState] = useState<{ key: string; value?: T; error?: string }>({ key: loadKey });
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    let current = true;
    setState({ key: loadKey });
    load().then(
      (value) => current && setState({ key: loadKey, value }),
      (cause) => current && setState({ key: loadKey, error: cause instanceof Error ? cause.message : String(cause) }),
    );
    return () => {
      current = false;
    };
    // The key names everything the load depends on.
  }, [loadKey, attempt]);
  if (state.error) return <Failed message={state.error} onRetry={() => setAttempt(attempt + 1)} />;
  if (state.value === undefined || state.key !== loadKey) return <Loading what={what} />;
  return <>{children(state.value)}</>;
}

export function AdminApp({ csrfToken }: { csrfToken: string }) {
  const client = useMemo(() => adminClient(csrfToken), [csrfToken]);
  const load = useCallback(() => client.tables(), [client]);
  return (
    <Loaded what="the table list" load={load} loadKey="tables">
      {(tables) => <Explorer client={client} tables={tables} />}
    </Loaded>
  );
}

function Explorer({ client, tables }: { client: AdminClient; tables: Table[] }) {
  const [history, setHistory] = useState<View[]>([{ kind: 'home' }]);
  const [filterText, setFilterText] = useState('');
  const view = history[history.length - 1];
  const go = (next: View) => setHistory([...history, next]);
  const table = (name: string) => tables.find((t) => t.name === name);
  const shown = matchingTables(tables, filterText);
  // A narrow window hides the table list once something is open, so the keyboard moves to what was opened. Back removes
  // itself on the way to the first view, so the keyboard stays there too.
  const pane = useRef<HTMLElement>(null);
  const moved = useRef(false);
  useEffect(() => {
    moved.current ||= history.length > 1;
    if (moved.current) pane.current?.focus();
  }, [history.length]);

  return (
    <div className={view.kind === 'home' ? 'explorer' : 'explorer explorer-open'}>
      <nav aria-label="Tables">
        <label>
          Find a table or column
          <input type="search" value={filterText} onChange={(e) => setFilterText(e.target.value)} />
        </label>
        <Button onClick={() => go({ kind: 'home' })}>
          Status and record search
        </Button>
        {shown.length === 0 && <p>No table or column matches.</p>}
        <ul>
          {shown.map((t) => (
            <li key={t.name}>
              <Button kind="tertiary" onClick={() => go({ kind: 'rows', request: { table: t.name } })}>
                {t.name}
                {t.view ? ' (view)' : ''}
              </Button>
            </li>
          ))}
        </ul>
      </nav>
      <section aria-live="polite" tabIndex={-1} ref={pane}>
        {history.length > 1 && (
          <Button onClick={() => setHistory(history.slice(0, -1))}>
            Back
          </Button>
        )}
        {view.kind === 'home' && <Home client={client} tables={tables} go={go} />}
        {view.kind === 'schema' && table(view.table) && <Schema table={table(view.table)!} go={go} />}
        {view.kind === 'rows' && table(view.request.table) && (
          <RowsView
            key={JSON.stringify(view.request)}
            client={client}
            table={table(view.request.table)!}
            initial={view.request}
            go={go}
          />
        )}
        {view.kind === 'record' && table(view.request.table) && (
          <Record key={JSON.stringify(view.request)} client={client} table={table(view.request.table)!} request={view.request} go={go} />
        )}
      </section>
    </div>
  );
}

function Home({ client, tables, go }: { client: AdminClient; tables: Table[]; go: (view: View) => void }) {
  const [id, setId] = useState('');
  const [sought, setSought] = useState('');
  const find = (event: FormEvent) => {
    event.preventDefault();
    setSought(id.trim());
  };
  const open = (name: string, key: Record<string, string>) => {
    const target = tables.find((t) => t.name === name);
    const request = target && recordRequest(target, key);
    if (request) go({ kind: 'record', request });
  };
  return (
    <>
      <h2>Status and record search</h2>
      <p>Read-only. Every view is written to the access log, and members can see when their records were read.</p>
      <form onSubmit={find}>
        <label>
          Find a record by id
          <input value={id} onChange={(e) => setId(e.target.value)} />
        </label>
        <Button type="submit">Find</Button>
      </form>
      {sought && (
        <Loaded what="matching records" load={() => client.find(sought)} loadKey={sought}>
          {(matches) =>
            matches.length === 0 ? (
              <p>No record has this id.</p>
            ) : (
              <ul>
                {matches.map((m) => (
                  <li key={m.table}>
                    <Button kind="tertiary" onClick={() => open(m.table, { [m.column]: sought })}>
                      {m.table}
                    </Button>
                  </li>
                ))}
              </ul>
            )
          }
        </Loaded>
      )}
      <Loaded what="the status" load={client.status} loadKey="status">
        {(status) => (
          <>
            <h3>Recorded failures</h3>
            {status.failures.length === 0 ? (
              <p>No record holds an error.</p>
            ) : (
              <ul>
                {status.failures.map((f) => (
                  <li key={f.table + JSON.stringify(f.key)}>
                    <Button kind="tertiary" onClick={() => open(f.table, f.key)}>
                      {f.table}
                    </Button>
                    : {f.error}
                  </li>
                ))}
              </ul>
            )}
            <h3>Data freshness</h3>
            <Grid caption="Rows and latest timestamp per table" head={['Table', 'Rows', 'Latest timestamp']}>
              {status.freshness.map((f) => (
                <tr key={f.table}>
                  <td>
                    <Button kind="tertiary" onClick={() => go({ kind: 'rows', request: { table: f.table } })}>
                      {f.table}
                    </Button>
                  </td>
                  <td>{f.rows}</td>
                  <td>{f.latest ?? 'none'}</td>
                </tr>
              ))}
            </Grid>
            <h3>Schema versions</h3>
            <Grid caption="Applied migrations" head={['Schema', 'Applied', 'Latest']}>
              {status.migrations.map((m) => (
                <tr key={m.schema}>
                  <td>{m.schema}</td>
                  <td>{m.applied}</td>
                  <td>{m.latest}</td>
                </tr>
              ))}
            </Grid>
          </>
        )}
      </Loaded>
    </>
  );
}

function Grid({ caption, head, children }: { caption: string; head: ReactNode[]; children: ReactNode }) {
  return (
    <div className="scroll" tabIndex={0} role="region" aria-label={caption}>
      <table>
        <caption>{caption}</caption>
        <thead>
          <tr>
            {head.map((h, i) => (
              <th key={i} scope="col">
                {h}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>{children}</tbody>
      </table>
    </div>
  );
}

function RowsView({ client, table, initial, go }: { client: AdminClient; table: Table; initial: RowsRequest; go: (view: View) => void }) {
  const [request, setRequest] = useState<RowsRequest>({ limit: 25, ...initial });
  // The cursors of the pages before this one, so Previous can go back to them.
  const [earlier, setEarlier] = useState<(string | undefined)[]>([]);
  const [search, setSearch] = useState(initial.search ?? '');
  const queryable = table.columns.filter((c) => c.queryable);
  const [draft, setDraft] = useState<Filter>({ column: queryable[0]?.name ?? '', op: 'contains', value: '' });
  const columns = table.columns.filter((c) => c.visible);
  // A cursor belongs to its search, filters and sort, so changing any of them starts again at the first page.
  const change = (next: Partial<RowsRequest>) => {
    setEarlier([]);
    setRequest({ ...request, cursor: undefined, ...next });
  };
  const filters = request.filters ?? [];

  const submit = (event: FormEvent) => {
    event.preventDefault();
    change({ search: search.trim() || undefined });
  };
  const addFilter = (event: FormEvent) => {
    event.preventDefault();
    change({ filters: [...filters, draft] });
  };

  return (
    <>
      <h2>{table.name}</h2>
      <Button onClick={() => go({ kind: 'schema', table: table.name })}>
        Schema
      </Button>
      <form onSubmit={submit}>
        <label>
          Search rows
          <input type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
        </label>
        <Button type="submit">Search</Button>
      </form>
      {queryable.length > 0 && (
        <form onSubmit={addFilter}>
          <label>
            Column
            <select value={draft.column} onChange={(e) => setDraft({ ...draft, column: e.target.value })}>
              {queryable.map((c) => (
                <option key={c.name}>{c.name}</option>
              ))}
            </select>
          </label>
          <label>
            Condition
            <select value={draft.op} onChange={(e) => setDraft({ ...draft, op: e.target.value as Filter['op'] })}>
              <option value="contains">contains</option>
              <option value="eq">equals</option>
              <option value="gt">is greater than</option>
              <option value="lt">is less than</option>
              <option value="null">is empty</option>
              <option value="notnull">is not empty</option>
            </select>
          </label>
          <label>
            Value
            <input value={draft.value} onChange={(e) => setDraft({ ...draft, value: e.target.value })} />
          </label>
          <Button type="submit">Add filter</Button>
        </form>
      )}
      {filters.length > 0 && (
        <ul aria-label="Active filters">
          {filters.map((f, i) => (
            <li key={i}>
              {f.column} {f.op} {f.value}{' '}
              <Button onClick={() => change({ filters: filters.filter((_, n) => n !== i) })}>
                Remove
              </Button>
            </li>
          ))}
        </ul>
      )}
      <Loaded what="rows" load={() => client.rows(request)} loadKey={JSON.stringify(request)}>
        {(rows: Rows) => {
          const size = request.limit!;
          const page = earlier.length;
          const previous = () => {
            setEarlier(earlier.slice(0, -1));
            setRequest({ ...request, cursor: earlier[page - 1] });
          };
          const next = () => {
            setEarlier([...earlier, request.cursor]);
            setRequest({ ...request, cursor: rows.nextCursor! });
          };
          return (
            <>
              {rows.items.length === 0 ? (
                <p>No rows match.</p>
              ) : (
                <Grid
                  caption={`${rows.total} rows`}
                  head={[
                    'Record',
                    ...columns.map((c) =>
                      c.queryable ? (
                        <Button
                          kind="tertiary"
                          onClick={() => change({ sort: request.sort === c.name ? `-${c.name}` : c.name })}
                        >
                          {c.name}
                          {request.sort === c.name ? ' ↑' : request.sort === `-${c.name}` ? ' ↓' : ''}
                        </Button>
                      ) : (
                        c.name
                      ),
                    ),
                  ]}
                >
                  {rows.items.map((row, i) => {
                    const record = recordRequest(table, row);
                    return (
                      <tr key={i}>
                        <td>
                          {record && (
                            <Button onClick={() => go({ kind: 'record', request: record })}>
                              Open
                            </Button>
                          )}
                        </td>
                        {columns.map((c) => (
                          <td key={c.name}>{row[c.name] ?? <em>empty</em>}</td>
                        ))}
                      </tr>
                    );
                  })}
                </Grid>
              )}
              <p>
                <Button disabled={page === 0} onClick={previous}>
                  Previous
                </Button>{' '}
                Page {page + 1} of {Math.max(1, Math.ceil(rows.total / size))}{' '}
                <Button disabled={!rows.hasMore} onClick={next}>
                  Next
                </Button>
              </p>
              {rows.hidden.length > 0 && <p>Hidden as secret or not yet classified: {rows.hidden.join(', ')}</p>}
            </>
          );
        }}
      </Loaded>
    </>
  );
}

const groups: Group[] = ['Identifiers and links', 'Values', 'Provenance and timestamps', 'Raw payloads'];

function Record({ client, table, request, go }: { client: AdminClient; table: Table; request: RowsRequest; go: (view: View) => void }) {
  const [raw, setRaw] = useState(false);
  return (
    <>
      <h2>Record in {table.name}</h2>
      <Loaded what="the record" load={() => client.rows(request)} loadKey={JSON.stringify(request)}>
        {(rows: Rows) => {
          const row: Row | undefined = rows.items[0];
          if (!row) return <p>This record no longer exists.</p>;
          return (
            <>
              {groups.map((group) => {
                const columns = table.columns.filter((c) => c.visible && columnGroup(table, c) === group);
                if (columns.length === 0) return null;
                return (
                  <section key={group}>
                    <h3>{group}</h3>
                    {group === 'Raw payloads' && (
                      <Button aria-pressed={raw} onClick={() => setRaw(!raw)}>
                        Show as stored
                      </Button>
                    )}
                    <dl>
                      {columns.map((c) => (
                        <div key={c.name}>
                          <dt>{c.name}</dt>
                          <dd>
                            {row[c.name] == null ? (
                              <em>empty</em>
                            ) : group === 'Raw payloads' ? (
                              <pre>{raw ? row[c.name] : formatJson(row[c.name]!)}</pre>
                            ) : (
                              row[c.name]
                            )}
                          </dd>
                        </div>
                      ))}
                    </dl>
                  </section>
                );
              })}
              {rows.hidden.length > 0 && <p>Hidden as secret or not yet classified: {rows.hidden.join(', ')}</p>}
              <h3>Related records</h3>
              <ul>
                {[...table.foreignKeys.map((k) => ['to', k] as const), ...table.referencedBy.map((k) => ['from', k] as const)].map(
                  ([direction, key]) => {
                    const next = followKey(key, row, direction);
                    return (
                      next && (
                        <li key={direction + key.table + key.name}>
                          <Button kind="tertiary" onClick={() => go({ kind: 'rows', request: next })}>
                            {direction === 'to' ? `${key.columns.join(', ')} → ${key.target}` : `${key.table} rows that point here`}
                          </Button>
                        </li>
                      )
                    );
                  },
                )}
              </ul>
            </>
          );
        }}
      </Loaded>
    </>
  );
}

function Schema({ table, go }: { table: Table; go: (view: View) => void }) {
  return (
    <>
      <h2>Schema of {table.name}</h2>
      <Grid caption="Columns" head={['Column', 'Type', 'Nullable', 'Key', 'Shown']}>
        {table.columns.map((c) => (
          <tr key={c.name}>
            <td>{c.name}</td>
            <td>{c.type}</td>
            <td>{c.nullable ? 'yes' : 'no'}</td>
            <td>{c.primaryKey ? 'primary' : ''}</td>
            <td>{c.visible ? 'yes' : 'hidden'}</td>
          </tr>
        ))}
      </Grid>
      <h3>Relationships</h3>
      <ul>
        {table.foreignKeys.map((k) => (
          <li key={k.name}>
            {k.columns.join(', ')} →{' '}
            <Button kind="tertiary" onClick={() => go({ kind: 'schema', table: k.target })}>
              {k.target}
            </Button>
          </li>
        ))}
        {table.referencedBy.map((k) => (
          <li key={k.table + k.name}>
            Referenced by{' '}
            <Button kind="tertiary" onClick={() => go({ kind: 'schema', table: k.table })}>
              {k.table}
            </Button>{' '}
            ({k.columns.join(', ')})
          </li>
        ))}
      </ul>
      <h3>Constraints</h3>
      <ul>
        {table.constraints.map((c) => (
          <li key={c}>
            <code>{c}</code>
          </li>
        ))}
      </ul>
      <h3>Indexes</h3>
      <ul>
        {table.indexes.map((i) => (
          <li key={i}>
            <code>{i}</code>
          </li>
        ))}
      </ul>
    </>
  );
}
