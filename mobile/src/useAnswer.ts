import { useEffect, useState } from "react";
import { loadQuery, type Snapshot } from "@sailfold/shared/query";
import type { Arguments, Gateway } from "./gateway";
import { useScreenSession } from "./workspaceState";

/**
 * One tool's answer for a header or a list the screen draws itself. It loads while the screen is shown, again on
 * a new session revision or when `retry` is called, and never carries an answer across members.
 */
export function useAnswer(gateway: Gateway, tool: string, args?: Arguments, token = 0) {
  const { ready, revision } = useScreenSession();
  const [again, setAgain] = useState(0);
  const key = JSON.stringify([tool, args, revision, token]);
  const [snapshot, setSnapshot] = useState<Snapshot<unknown> & { key?: string; gateway?: Gateway }>({ error: "" });
  const offered = gateway.has(tool);

  useEffect(() => {
    if (!ready || !offered) return;
    return loadQuery(
      () => gateway.call(tool, args),
      (data) => [data],
      (next) => setSnapshot({ ...next, key, gateway }),
    );
  }, [ready, gateway, offered, key, again]);

  const current = snapshot.key === key && snapshot.gateway === gateway ? snapshot : undefined;
  return {
    offered,
    data: current?.error ? undefined : current?.items?.[0],
    error: current?.error ?? "",
    retry: () => setAgain((count) => count + 1),
  };
}
