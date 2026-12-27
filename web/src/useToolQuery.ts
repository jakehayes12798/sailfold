import type { Arguments, GatewayClient } from '@sailfold/shared/client';
import { loadQuery, type Snapshot } from '@sailfold/shared/query';
import { useEffect, useState } from 'react';

export type Caller = Pick<GatewayClient, 'call'>;

/** One question for the Gateway. `project` turns the answer into rows; without it the answer is the only row. */
export type Request = { tool: string; args?: Arguments; project?: (data: unknown) => unknown[] };

type Entry = { gateway: Caller; stamp: string; snapshot: Snapshot<unknown>; cancel: () => void };

// An answer belongs to its tool and arguments. A repeat of the same question in one list gets its own place.
function keys(requests: Request[]): string[] {
  const seen = new Map<string, number>();
  return requests.map((request) => {
    const question = JSON.stringify([request.tool, request.args ?? {}]);
    const count = seen.get(question) ?? 0;
    seen.set(question, count + 1);
    return `${question}#${count}`;
  });
}

/**
 * The answers to a changing list of questions, held in memory only. This is the part of the hook that needs no React:
 * `sync` starts what has not been asked, `answers` reads, and `changed` runs whenever an answer moves.
 */
export function createQueries(changed: () => void) {
  const entries = new Map<string, Entry>();
  const retries = new Map<string, number>();
  let latest: Request[] = [];
  let latestKeys: string[] = [];

  const drop = (key: string) => {
    entries.get(key)?.cancel();
    entries.delete(key);
  };

  return {
    /** Asks every question that is new, has a new Gateway or stamp, or was retried. Cancels the ones no longer listed. */
    sync(gateway: Caller, requests: Request[], stamp: string) {
      latest = requests;
      latestKeys = keys(requests);
      for (const key of [...entries.keys()]) if (!latestKeys.includes(key)) drop(key);
      requests.forEach(({ tool, args }, index) => {
        const key = latestKeys[index];
        const asked = `${stamp}/${retries.get(key) ?? 0}`;
        const old = entries.get(key);
        if (old?.gateway === gateway && old.stamp === asked) return;
        old?.cancel();
        // Rows stay on screen during a refresh, but never across Gateway sessions.
        const previous = old?.gateway === gateway && old.snapshot.items ? old.snapshot : undefined;
        const entry: Entry = { gateway, stamp: asked, snapshot: { error: '' }, cancel: () => {} };
        entries.set(key, entry);
        entry.cancel = loadQuery<unknown>(
          () => gateway.call(tool, args),
          // The newest projection, so an inline function neither goes stale nor asks again.
          (data) => latest[latestKeys.indexOf(key)].project?.(data) ?? [data],
          (next) => {
            entry.snapshot = next.items && !next.loading ? { ...next, checkedAt: next.checkedAt ?? Date.now() } : next;
            changed();
          },
          previous,
        );
      });
    },
    /** The answers in the order of the questions. A question not yet asked of this Gateway is pending. */
    answers(gateway: Caller, requests: Request[]): Snapshot<unknown>[] {
      return keys(requests).map((key) => {
        const entry = entries.get(key);
        return entry?.gateway === gateway ? entry.snapshot : { error: '' };
      });
    },
    /** Marks one question, or all of them, to be asked again at the next `sync`. */
    retry(index?: number) {
      for (const key of index === undefined ? latestKeys : [latestKeys[index]]) retries.set(key, (retries.get(key) ?? 0) + 1);
    },
    /** Stops every load and forgets every answer. */
    cancel() {
      for (const key of [...entries.keys()]) drop(key);
    },
  };
}

/** Runs `run` each time the page comes back into view. Returns a function that stops. */
export function onVisible(page: Pick<Document, 'visibilityState' | 'addEventListener' | 'removeEventListener'>, run: () => void) {
  const changed = () => {
    if (page.visibilityState === 'visible') run();
  };
  page.addEventListener('visibilitychange', changed);
  return () => page.removeEventListener('visibilitychange', changed);
}

/**
 * Asks the Gateway several questions. Each answer is pending (no items and no error), rows, an error, or `denied`.
 * Change `refresh` to ask again; they are also asked again when the page becomes visible, so a revoked share leaves.
 */
export function useToolQueries(gateway: Caller, requests: Request[], refresh = 0) {
  const [, setVersion] = useState(0);
  const [queries] = useState(() => createQueries(() => setVersion((count) => count + 1)));
  const [seen, setSeen] = useState(0);
  const [retried, setRetried] = useState(0);
  const listed = keys(requests).join('\n');

  useEffect(() => onVisible(document, () => setSeen((count) => count + 1)), []);
  // No dependency on `requests` itself: callers may build the list inline.
  useEffect(() => queries.sync(gateway, requests, `${refresh}/${seen}`), [queries, gateway, listed, refresh, seen, retried]);
  useEffect(() => () => queries.cancel(), [queries]);

  return {
    answers: queries.answers(gateway, requests),
    retry(index?: number) {
      queries.retry(index);
      setRetried((count) => count + 1);
    },
  };
}

/** One question. See {@link useToolQueries}. */
export function useToolQuery<T>(
  gateway: Caller,
  tool: string,
  args: Arguments | undefined,
  project: (data: unknown) => T[],
  refresh = 0,
) {
  const { answers, retry } = useToolQueries(gateway, [{ tool, args, project }], refresh);
  return { ...(answers[0] as Snapshot<T>), retry: () => retry(0) };
}
