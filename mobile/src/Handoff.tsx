import React, { useEffect, useRef, useState } from "react";
import { openBrowserAsync } from "expo-web-browser";
import { type Gateway, message } from "./gateway";
import {
  connectionAfterBrowser,
  connectionRows,
  handoff,
  handoffArguments,
  handoffTools,
  type HandoffTarget,
} from "@sailfold/shared/handoffs";
import { Action, DecisionModal, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

export type { HandoffTarget };

type Phase =
  | "idle"
  | "confirm"
  | "preparing"
  | "browser"
  | "returned"
  | "cancelled"
  | "checking"
  | "verified"
  | "unverified"
  | "failed";

export function Handoff({
  gateway,
  title,
  kind,
  item,
  portal,
  initialConfirm = false,
  dismiss,
  onChecked,
}: {
  gateway: Gateway;
  title: string;
  initialConfirm?: boolean;
  dismiss?: () => void;
  onChecked?: () => void;
} & HandoffTarget) {
  const [phase, setPhase] = useState<Phase>(
    initialConfirm ? "confirm" : "idle",
  );
  const [error, setError] = useState("");
  const [checkedAt, setCheckedAt] = useState<number>();
  const [selectedProvider, setSelectedProvider] = useState<string>();
  const pending = useRef(false);
  const alive = useRef(true);
  const baseline = useRef<ReturnType<typeof connectionRows> | undefined>(
    undefined,
  );
  const { ready, revision } = useScreenSession();
  const screen = useRef(ready);
  screen.current = ready;
  const started = useRef(revision);

  useEffect(() => {
    alive.current = true;
    return () => {
      alive.current = false;
    };
  }, []);

  const tool = handoffTools[kind];
  const readTool =
    kind === "bank" ? "list_plaid_connections" : "list_health_providers";
  const canCheck = kind !== "report" && gateway.has(readTool);
  const canStart = gateway.has(tool);

  async function read() {
    return connectionRows(
      await gateway.call(readTool, kind === "bank" ? { person: "me" } : {}),
    );
  }

  async function check() {
    if (!canCheck || !screen.current || pending.current) return;
    pending.current = true;
    setPhase("checking");
    setError("");
    try {
      const entries = await read();
      if (!alive.current) return;
      const verified =
        kind === "bank" &&
        baseline.current &&
        connectionAfterBrowser(baseline.current, entries, item);
      setCheckedAt(Date.now());
      setPhase(verified ? "verified" : "unverified");
      onChecked?.();
    } catch (reason) {
      if (!alive.current) return;
      setError("Connection status couldn’t be checked. " + message(reason));
      setPhase("unverified");
    } finally {
      pending.current = false;
    }
  }

  useEffect(() => {
    if (!ready) return;
    if (phase === "browser" && revision !== started.current)
      setPhase("returned");
    if (phase === "returned" && canCheck) void check();
  }, [ready, phase, revision, canCheck]);

  async function launch() {
    if (!canStart || pending.current || !screen.current) return;
    pending.current = true;
    setPhase("preparing");
    setError("");
    setCheckedAt(undefined);
    setSelectedProvider(undefined);
    baseline.current = undefined;
    try {
      const args = await handoffArguments(gateway, { kind, item, portal } as HandoffTarget);
      if (portal) setSelectedProvider(portal.title);
      if (kind === "bank" && canCheck) {
        try {
          baseline.current = await read();
        } catch {
          // Opening can still be allowed. Without a baseline, report the outcome as unverified.
        }
      }
      if (!alive.current) return;
      if (!screen.current) {
        setPhase("confirm");
        return;
      }
      const result = await gateway.call(tool, args);
      if (!alive.current) return;
      if (!screen.current) {
        setError(
          "The browser didn’t open because you left this screen. Continue here to create a fresh link.",
        );
        setPhase("failed");
        return;
      }
      const url = handoff(result, gateway.origin, kind, portal);
      started.current = revision;
      setPhase("browser");
      const outcome = await openBrowserAsync(url);
      if (!alive.current) return;
      if (outcome?.type === "cancel") setPhase("cancelled");
      else if (outcome?.type !== "opened") setPhase("returned");
    } catch (reason) {
      if (!alive.current) return;
      setError(message(reason));
      setPhase("failed");
    } finally {
      pending.current = false;
    }
  }

  if (phase === "idle" && !canStart) return null;
  if (phase === "idle")
    return <Action title={title} onPress={() => setPhase("confirm")} />;
  if (phase === "failed" && !initialConfirm)
    return (
      <>
        <Label kind="alert">{error}</Label>
        <Action title={title} onPress={() => setPhase("confirm")} />
      </>
    );

  const busy = phase === "preparing" || phase === "checking";
  const confirming =
    phase === "confirm" || phase === "preparing" || phase === "failed";
  const checkTitle = kind === "report" ? "Import status" : "Connection status";
  function close() {
    setError("");
    setPhase("idle");
    dismiss?.();
  }
  return (
    <DecisionModal title={title} busy={busy} dismiss={close}>
      {confirming ? (
        <Label>
          This opens a one-use {kind === "report" ? "upload" : "sign-in"} link
          in your browser for your own account.
        </Label>
      ) : null}
      {phase === "preparing" && (
        <Label kind="status">Preparing secure browser link…</Label>
      )}
      {phase === "browser" && (
        <Label kind="status">
          Finish in your browser, then return here to review the outcome.
        </Label>
      )}
      {phase === "cancelled" && (
        <Label kind="status">
          The browser was cancelled. Any changes made there still need to be
          checked.
        </Label>
      )}
      {phase === "checking" && (
        <Label kind="status">
          Checking connection status on your home server…
        </Label>
      )}
      {phase === "verified" && (
        <Label kind="status">
          Your home server shows{" "}
          {item ? "this bank is connected again" : "a newly connected bank"}.
        </Label>
      )}
      {(phase === "returned" || phase === "unverified") && !error && (
        <Label kind="status">
          {kind === "report"
            ? "Check your browser for the report’s save confirmation. Sailfold can’t verify the import here. An unsaved review expires."
            : selectedProvider && checkedAt
              ? "Health connection status was refreshed. Review the Health connections list for " +
                selectedProvider +
                ". A browser return alone cannot confirm a portal sign-in."
              : "Connection completion is unconfirmed. Finish in the browser or check your home server again."}
        </Label>
      )}
      {!!checkedAt && (
        <Label kind="caption">
          {checkTitle} checked at {new Date(checkedAt).toLocaleTimeString()}
        </Label>
      )}
      {!!error && <Label kind="alert">{error}</Label>}
      {confirming && canStart && (
        <Action
          title="Continue in browser"
          primary
          disabled={busy}
          busy={busy && "Preparing link…"}
          onPress={launch}
        />
      )}
      {!confirming && canCheck && phase !== "verified" && (
        <Action
          title="Check connection status"
          primary
          disabled={busy}
          busy={busy && "Checking…"}
          onPress={check}
        />
      )}
      {!confirming && !canCheck && kind !== "report" && (
        <Label>
          Ask your home server operator to check whether the connection is
          ready.
        </Label>
      )}
      <Action
        title={confirming ? "Cancel" : "Done"}
        disabled={busy}
        onPress={close}
      />
    </DecisionModal>
  );
}
