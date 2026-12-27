import { AccessError, message } from "./client.ts";

export type Snapshot<T> = {
  items?: T[];
  error: string;
  loading?: boolean;
  checkedAt?: number;
  /** The Gateway refused this member. It is not a fault that a retry can fix. */
  denied?: boolean;
};

export function loadQuery<T>(
  request: () => Promise<unknown>,
  project: (data: unknown) => T[],
  publish: (snapshot: Snapshot<T>) => void,
  previous?: Snapshot<T>,
) {
  let live = true;
  if (previous)
    publish({
      items: previous.items,
      checkedAt: previous.checkedAt,
      loading: true,
      error: "",
    });
  else publish({ error: "" });
  async function load() {
    try {
      const data = await request();
      if (live)
        publish({
          items: project(data),
          error: "",
          ...(previous ? { checkedAt: Date.now() } : {}),
        });
    } catch (reason) {
      if (live)
        publish({ error: message(reason), ...(reason instanceof AccessError ? { denied: true } : {}) });
    }
  }
  void load();
  return () => {
    live = false;
  };
}

export function matchesResult(
  item: { title: string; detail: string; value?: string },
  query: string,
) {
  return [item.title, item.detail, item.value]
    .join(" ")
    .toLowerCase()
    .includes(query.trim().toLowerCase());
}
