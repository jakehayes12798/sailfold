import React, { useEffect, useRef, useState } from "react";
import {
  authority,
  confirmPause,
  decide,
  preparePause,
  emergencyVersion,
  label,
  signal,
  success,
  type Decision,
} from "@sailfold/shared/monitor";
import { message, type Gateway } from "./gateway";
import { loadQuery, type Snapshot } from "@sailfold/shared/query";
import { Label, Card, Action, DecisionModal, Waiting } from "./ui";
import { Results } from "./Results";
import { useOpenUntilDismissed, useScreenSession } from "./workspaceState";

type Props = { gateway: Gateway };

export function Authority({ gateway }: Props) {
  const [revision, refresh] = useState(0);
  const [operation, setOperation] = useState<Decision>();
  const running = useRef(false);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");
  const [pause, setPause] = useState<Awaited<ReturnType<typeof preparePause>>>();
  const screen = useScreenSession();
  const currentScreen = useRef(screen);
  currentScreen.current = screen;

  useEffect(() => {
    setPause(undefined);
  }, [gateway, screen.ready, screen.revision]);

  if (!gateway.has("get_mobile_authority")) return null;
  const writable = gateway.has("change_mobile_monitor");
  const supportsPauseReview = gateway.has("prepare_sailfold_action") &&
    gateway.has("confirm_sailfold_action");

  async function reviewPause() {
    if (!supportsPauseReview || !screen.ready || running.current) return;
    running.current = true;
    setOperation("pause");
    setError("");
    setNotice("");
    try {
      const next = await preparePause(gateway);
      if (currentScreen.current.ready && currentScreen.current.revision === screen.revision)
        setPause(next);
    } catch (reason) {
      setError(message(reason));
    } finally {
      setOperation(undefined);
      running.current = false;
    }
  }

  async function finishPause() {
    if (!pause || !screen.ready || running.current) return;
    running.current = true;
    setOperation("pause");
    setError("");
    try {
      const receipt = await confirmPause(gateway, pause);
      setPause(undefined);
      if (receipt.applied) setNotice(receipt.message);
      else setError(receipt.message);
    } catch (reason) {
      setError(message(reason));
    } finally {
      refresh((value) => value + 1);
      setOperation(undefined);
      running.current = false;
    }
  }

  async function change(next: Decision, version: string) {
    if (!writable || running.current) return;
    running.current = true;
    setOperation(next);
    setNotice("");
    setError("");
    try {
      await decide(gateway, next, version);
      setNotice(success(next));
    } catch (reason) {
      setError(
        message(reason) + " Review the latest schedule before trying again.",
      );
    } finally {
      refresh((v) => v + 1);
      setOperation(undefined);
      running.current = false;
    }
  }

  return (
    <>
      <Card>
        <Label kind="heading">Reminder checks</Label>
        <Label>
          Only you can approve a schedule for this login. The monitor counts
          reminders. It cannot contact anyone or change records.
        </Label>
        {writable ? (
          <>
            <Action
              title={label("emergency")}
              destructive
              disabled={!!operation}
              busy={operation === "emergency" && "Pausing…"}
              onPress={() => change("emergency", emergencyVersion)}
            />
            <Label>
              This pauses checks across this login. An already-running check may
              finish.
            </Label>
          </>
        ) : (
          <Label>
            You can review this monitor. Sign in with a write-enabled session to
            change it.
          </Label>
        )}
        {!!operation && (
          <Label kind="status">{label(operation)} is in progress…</Label>
        )}
        {!!notice && <Label kind="status">{notice}</Label>}
        {!!error && <Label kind="alert">{error}</Label>}
      </Card>
      {pause && screen.ready && (
        <DecisionModal title="Confirm pause" busy={!!operation} dismiss={() => setPause(undefined)}>
          <Label>{pause.effect}</Label>
          {!!operation && <Label kind="status">{label(operation)} is in progress…</Label>}
          {!!error && <Label kind="alert">{error}</Label>}
          <Action title="Confirm pause" primary disabled={!!operation} busy={operation === "pause" && "Pausing…"} onPress={finishPause} />
          <Action title="Cancel" disabled={!!operation} onPress={() => setPause(undefined)} />
        </DecisionModal>
      )}
      <Results
        gateway={gateway}
        tool="get_mobile_authority"
        title="My Health monitor and recent decisions"
        limit={4}
        refreshToken={revision}
        retainOnRefresh={false}
        project={(data) => {
          const record = authority(data);
          const buttons = () =>
            record.choices.map((op) => (
              <Action
                key={op}
                title={label(op)}
                disabled={!!operation || !!pause}
                busy={!pause && operation === op && "Working…"}
                destructive={op === "revoke"}
                primary={op === "approve"}
                onPress={() => op === "pause" && supportsPauseReview
                  ? reviewPause()
                  : change(op, record.version)}
              />
            ));
          return [
            {
              title: record.title,
              detail: record.description,
              action:
                writable &&
                (record.state === "pending" ? (
                  <ScheduleProposal
                    key={record.version}
                    version={record.version}
                    title={record.title}
                    detail={record.description}
                    busy={!!operation}
                    error={error}
                  >
                    {buttons()}
                  </ScheduleProposal>
                ) : (
                  buttons()
                )),
            },
            ...record.history,
          ];
        }}
      />
    </>
  );
}

/** A proposed schedule waits for approval, so it opens over the screen until it is dismissed. */
function ScheduleProposal({
  version,
  title,
  detail,
  busy,
  error,
  children,
}: {
  version: string;
  title: string;
  detail: string;
  busy: boolean;
  error: string;
  children: React.ReactNode;
}) {
  const [open, dismiss, review, closed] = useOpenUntilDismissed("schedule:" + version);
  if (!open) return <Waiting title={title} review={review} takeFocus={closed} />;
  return (
    <DecisionModal title={title} busy={busy} dismiss={dismiss}>
      <Label>{detail}</Label>
      {busy && <Label kind="status">Saving your decision…</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
      {children}
      <Action title="Not now" disabled={busy} onPress={dismiss} />
    </DecisionModal>
  );
}

export function MonitorSignal({
  gateway,
  review,
}: Props & { review: () => void }) {
  const { revision, ready } = useScreenSession();
  const [snapshot, publish] = useState<Snapshot<string> & { revision: number }>(
    { error: "", revision: -1 },
  );
  const loaded = useRef(-1);
  useEffect(() => {
    if (
      ready &&
      loaded.current !== revision &&
      gateway.has("run_mobile_monitor")
    )
      return loadQuery(
        () => gateway.call("run_mobile_monitor"),
        signal,
        (next) => {
          if (next.items || next.error) loaded.current = revision;
          publish({ ...next, revision });
        },
      );
  }, [gateway, ready, revision]);
  if (
    snapshot.revision !== revision ||
    (!snapshot.error && !snapshot.items?.length)
  )
    return null;
  return (
    <Card>
      <Label kind="heading">My Health monitor</Label>
      <Label kind={snapshot.error ? "alert" : "body"}>
        {snapshot.error || snapshot.items?.[0]}
      </Label>
      <Action title="Review automation" onPress={review} />
    </Card>
  );
}
