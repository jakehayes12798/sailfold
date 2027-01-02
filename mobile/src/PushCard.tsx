import React, { useEffect, useRef, useState } from "react";
import { message, type Gateway } from "./gateway";
import { pushDevice } from "./push";
import { syncPush, type PushState } from "./pushState";
import { Action, Card, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

const text: Record<PushState, string> = {
  unsupported:
    "Push notifications aren’t available in this build or for this account.",
  on: "This phone is set up for push notifications. Care reminder notifications must also be allowed below.",
  ask: "Notifications are off for this phone. Turn them on to hear about care reminders.",
  blocked:
    "Android is blocking Sailfold notifications. Open Android settings, choose Notifications, allow them, then return here and sign in if asked.",
};

export function setupFailure(error: unknown) {
  return (
    "Sailfold couldn’t set up notifications on this phone. " +
    message(error) +
    " Check the network and Google Play services, then try again."
  );
}

/** Shows whether this phone can receive push notifications and how to recover when it can’t. */
export function PushCard({ gateway }: { gateway: Gateway }) {
  const [state, setState] = useState<PushState>();
  const [failure, setFailure] = useState("");
  const [retry, setRetry] = useState(0);
  const [busy, setBusy] = useState(false);
  // Only a press says "Turning on…"; the check on opening the screen or returning to it does not.
  const [asking, setAsking] = useState(false);
  // The retry button stays through its own attempt, which clears the failure that showed it.
  const [retrying, setRetrying] = useState(false);
  const pending = useRef(false);
  const { ready, revision } = useScreenSession();

  async function sync(ask: boolean) {
    if (!ready || pending.current) return;
    pending.current = true;
    setBusy(true);
    setAsking(ask);
    setFailure("");
    try {
      setState(await syncPush(gateway, pushDevice, ask));
    } catch (error) {
      setFailure(setupFailure(error));
    } finally {
      setBusy(false);
      setRetrying(false);
      pending.current = false;
    }
  }

  // Returning from Android settings reconnects and changes the revision, which rechecks permission.
  useEffect(() => {
    void sync(false);
  }, [gateway, ready, revision, retry]);

  return (
    <Card>
      <Label kind="heading">Phone notifications</Label>
      {!!failure && <Label kind="alert">{failure}</Label>}
      {state ? (
        <Label kind="status">{text[state]}</Label>
      ) : (
        !failure && (
          <Label kind="status">Checking notification permission…</Label>
        )
      )}
      {state === "ask" && (
        <Action
          title="Turn on notifications"
          primary
          disabled={busy}
          busy={busy && asking && "Turning on…"}
          onPress={() => sync(true)}
        />
      )}
      {state === "blocked" && (
        <Action
          title="Open Android settings"
          primary
          onPress={() =>
            pushDevice
              ?.openSettings()
              .catch((error) => setFailure(setupFailure(error)))
          }
        />
      )}
      {(!!failure || retrying) && (
        <Action
          title="Retry notification setup"
          disabled={busy}
          busy={retrying && "Retrying…"}
          onPress={() => {
            setRetrying(true);
            setRetry(retry + 1);
          }}
        />
      )}
    </Card>
  );
}
