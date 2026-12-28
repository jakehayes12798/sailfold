import { problemText } from '@sailfold/shared/client';
import { csrfHeader } from '../session.ts';

export type Column = { name: string; type: string; nullable: boolean; primaryKey: boolean; visible: boolean; queryable: boolean };
export type ForeignKey = { name: string; table: string; columns: string[]; target: string; targetColumns: string[] };
export type Table = {
  name: string;
  schema: string;
  view: boolean;
  columns: Column[];
  foreignKeys: ForeignKey[];
  referencedBy: ForeignKey[];
  indexes: string[];
  constraints: string[];
};
export type Filter = { column: string; op: 'eq' | 'contains' | 'gt' | 'lt' | 'null' | 'notnull'; value?: string };
export type RowsRequest = {
  table: string;
  limit?: number;
  /** The `nextCursor` of the page before. It is opaque: send it back as it was given. */
  cursor?: string;
  /** A column name, with a leading `-` for descending. */
  sort?: string;
  search?: string;
  filters?: Filter[];
  full?: boolean;
};
export type Row = Record<string, string | null>;
export type Rows = { table: string; total: number; items: Row[]; nextCursor: string | null; hasMore: boolean; hidden: string[] };
export type Status = {
  migrations: { schema: string; applied: number; latest: string | null }[];
  freshness: { table: string; rows: number; latest: string | null }[];
  failures: { table: string; key: Record<string, string>; error: string | null }[];
};
export type Match = { table: string; column: string };

type Fetch = typeof fetch;

/** Calls the explorer. A refusal carries the Gateway's own explanation, which is shown as it is. */
export function adminClient(csrfToken: string, send: Fetch = fetch) {
  async function call<T>(path: string, body?: unknown): Promise<T> {
    const response = await send(`/api/v1/web/admin/${path}`, {
      method: body === undefined ? 'GET' : 'POST',
      cache: 'no-store',
      credentials: 'same-origin',
      redirect: 'error',
      headers: { [csrfHeader]: csrfToken, ...(body === undefined ? {} : { 'Content-Type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (response.ok) return (await response.json()) as T;
    if (response.status === 401) throw new Error('Your sign-in has ended. Sign in again on the website, then reload this page.');
    if (response.status === 429) throw new Error("The explorer reached the Gateway's rate limit. Wait one minute and try again.");
    const told = problemText(await response.json().catch(() => null));
    throw new Error(told || `The explorer request failed with status ${response.status}. Check the Gateway log.`);
  }
  return {
    tables: async () => (await call<{ tables: Table[] }>('tables')).tables,
    rows: (request: RowsRequest) => call<Rows>('rows', request),
    status: () => call<Status>('status'),
    find: async (id: string) => (await call<{ matches: Match[] }>('find', { id: id.trim() })).matches,
  };
}

export type AdminClient = ReturnType<typeof adminClient>;

/** Tables whose name or a column's name contains the text. */
export function matchingTables(tables: Table[], text: string): Table[] {
  const wanted = text.trim().toLowerCase();
  if (!wanted) return tables;
  return tables.filter(
    (t) => t.name.toLowerCase().includes(wanted) || t.columns.some((c) => c.name.toLowerCase().includes(wanted)),
  );
}

/** The rows request that follows a key from a row to the other side. Null when the row has no value to follow. */
export function followKey(key: ForeignKey, row: Row, direction: 'to' | 'from'): RowsRequest | null {
  const [here, there, table] =
    direction === 'to' ? [key.columns, key.targetColumns, key.target] : [key.targetColumns, key.columns, key.table];
  if (here.some((column) => row[column] == null)) return null;
  return { table, filters: there.map((column, i) => ({ column, op: 'eq', value: row[here[i]]! })) };
}

/** The request for exactly one record, or null when the table has no primary key to name it by. */
export function recordRequest(table: Table, row: Row): RowsRequest | null {
  const keys = table.columns.filter((c) => c.primaryKey && c.queryable);
  if (keys.length === 0 || keys.length !== table.columns.filter((c) => c.primaryKey).length) return null;
  if (keys.some((k) => row[k.name] == null)) return null;
  return { table: table.name, limit: 1, full: true, filters: keys.map((k) => ({ column: k.name, op: 'eq', value: row[k.name]! })) };
}

export type Group = 'Identifiers and links' | 'Values' | 'Provenance and timestamps' | 'Raw payloads';

/** Sorts a record's columns into the groups the record view shows apart. */
export function columnGroup(table: Table, column: Column): Group {
  if (column.type === 'jsonb' || column.type === 'json' || column.type === 'bytea') return 'Raw payloads';
  if (/^(source|origin|request_id|actor|ingest_run|mapping_ver|content_hash)|_(at|by)$|^last_sync/.test(column.name))
    return 'Provenance and timestamps';
  if (column.primaryKey || table.foreignKeys.some((k) => k.columns.includes(column.name)) || column.type === 'uuid')
    return 'Identifiers and links';
  return 'Values';
}

/** Indents a JSON value for reading. A value that is not whole JSON, such as a shortened one, is returned unchanged. */
export function formatJson(value: string): string {
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
}
