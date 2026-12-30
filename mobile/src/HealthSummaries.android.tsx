import React, { useEffect, useRef, useState } from "react";
import { requireOptionalNativeModule } from "expo";
import { Action, Card, Label } from "./ui";
import { GatewayError, type Gateway } from "./gateway";
import { safeErrorCode } from "./session";
import { useScreenSession } from "./workspaceState";
import { healthSources, type HealthSource } from "./healthSources";
import { deliverQueue, healthCollector, syncSummaries, type HealthBridge, type HealthSyncStatus } from "./healthSync";
import { discardQueue } from "./durableQueue";
import { queuedCount } from "./uploadQueue";

const bridge = requireOptionalNativeModule<HealthBridge>("SailfoldCapabilities");
const native = bridge?.inspectHealthSync ? bridge : undefined;
const release = (bridge as { releasePhone?: (account: string) => Promise<void> } | null)?.releasePhone;

/** One card for each kind of summary, each with its own permission, checkpoint and saved uploads. */
export function HealthSummaries(props: { gateway: Gateway; member: string; onReleased?: () => void }) {
  return (
    <>
      {healthSources.map((source) => <HealthCard key={source.kind} source={source} {...props} />)}
      {release && <PhoneOwner {...props} />}
    </>
  );
}

/** Lets the phone's owner give it up, so another member can sync its health and app usage data. */
function PhoneOwner({ gateway, member, onReleased }: { gateway: Gateway; member: string; onReleased?: () => void }) {
  const { ready } = useScreenSession();
  const [confirming, setConfirming] = useState(false);
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");

  async function confirm() {
    setConfirming(false);
    setNotice("");
    setError("");
    try {
      await release!(JSON.stringify([gateway.origin, member]));
      setNotice("This phone is released. The next member to sync health or app usage from it becomes its owner.");
      onReleased?.();
    } catch (cause) {
      const code = safeErrorCode(cause);
      console.warn("Sailfold health sync diagnostic", { operation: "release phone", code });
      setError(code === "ERR_PHONE_OTHER_ACCOUNT"
        ? "Only the member this phone’s data belongs to can release it. Ask them to sign in here and release it. If that is you and the server address changed before Sailfold was updated, clear Sailfold’s storage in Android settings, then sign in again."
        : "Sailfold couldn’t release this phone (" + code + "). Check device storage and try again.");
    }
  }

  return (
    <Card>
      <Label kind="heading">Phone owner</Label>
      <Label>Health Connect and app usage belong to the first member who syncs either one from this phone. Release it before you hand the phone to someone else.</Label>
      {confirming ? (
        <>
          <Label kind="warning">The next member to sync receives the health and app usage history this phone still holds. Turn off Sailfold’s access in Android first, or clear that history, if it is yours alone.</Label>
          <Action title="Confirm release" destructive disabled={!ready} onPress={() => void confirm()} />
          <Action title="Keep this phone" onPress={() => setConfirming(false)} />
        </>
      ) : (
        <Action title="Release this phone" disabled={!ready} onPress={() => setConfirming(true)} />
      )}
      {!!notice && <Label kind="status">{notice}</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
    </Card>
  );
}

function HealthCard({ source, gateway, member }: { source: HealthSource; gateway: Gateway; member: string }) {
  const { ready, revision } = useScreenSession();
  const account = JSON.stringify([gateway.origin, member]);
  const active = useRef({ ready, revision, account, gateway });
  active.current = { ready, revision, account, gateway };
  const working = useRef(false);
  const collector = native && healthCollector(native, source);
  const { noun } = source;
  const [status, setStatus] = useState<HealthSyncStatus>();
  const [waiting, setWaiting] = useState(0);
  const [busy, setBusy] = useState(false);
  // The operation in progress, so only the button that started it shows that it is working.
  const [doing, setDoing] = useState("");
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");

  function failure(operation: string, cause: unknown) {
    const code = safeErrorCode(cause);
    console.warn("Sailfold health sync diagnostic", { kind: source.kind, operation, code });
    if (cause instanceof GatewayError) return cause.message;
    if (code === "ERR_PHONE_OTHER_ACCOUNT")
      return "This phone’s health data belongs to another Sailfold member, so nothing was collected. Sync only from your own phone, or ask that member to release it.";
    if (code === "ERR_PHONE_OWNER_UNKNOWN")
      return "This phone synced before Sailfold recorded who it belongs to, so nothing was collected. If its history is yours, choose Release this phone below, then sync again. If it may be someone else’s, ask them first.";
    if (code === "ERR_MISSING_HEALTH_PERMISSION")
      return "Android " + noun + " access was revoked. Grant it in Health Connect, then retry.";
    if (code === "ERR_TOO_MANY_RECORDS")
      return "Health Connect holds too many " + noun + " sessions to send at once. Remove duplicate sources in Health Connect, then retry.";
    if (code === "ERR_INVALID_CHECKPOINT")
      return "The saved sync window expired or could not be read. Discard the pending sync, then start again.";
    return "Sailfold couldn’t " + operation + ". Check Health Connect permissions and device storage. If it continues, check the device log for the health sync diagnostic.";
  }

  useEffect(() => {
    if (!collector || !ready || busy) return;
    let mounted = true;
    setStatus(undefined);
    void Promise.all([collector.inspect(account), queuedCount(collector.queue, source, account).catch(() => 1)]).then(([result, count]) => {
      if (!mounted) return;
      setStatus(result);
      setWaiting(count);
    }).catch((cause) => {
      if (mounted) setError(failure("check Health Connect access", cause));
    });
    return () => { mounted = false; };
  }, [ready, revision, account, busy]);

  async function run(operation: "grant access" | "sync" | "send saved uploads" | "discard the pending sync") {
    if (!collector || !ready || working.current) return;
    working.current = true;
    setBusy(true);
    setDoing(operation);
    setError("");
    setNotice("");
    const current = () => active.current.ready && active.current.revision === revision &&
      active.current.account === account && active.current.gateway === gateway;
    try {
      if (operation === "grant access") {
        if (!await collector.request())
          setNotice(source.noun[0]!.toUpperCase() + source.noun.slice(1) +
            " access is still off. If Android stopped asking, grant access in Health Connect settings.");
      } else if (operation === "discard the pending sync") {
        await collector.finish(account, null);
        await discardQueue(collector.queue, account);
        setNotice("Pending " + noun + " sync and saved uploads discarded.");
      } else if (operation === "send saved uploads") {
        setNotice(await deliverQueue(gateway, collector, account, current));
      } else {
        setNotice(await syncSummaries(gateway, collector, account, current));
      }
    } catch (cause) {
      setError(failure(operation === "sync" ? "sync " + noun + " summaries" : operation, cause));
    } finally {
      if (collector) await queuedCount(collector.queue, source, account).then(setWaiting, () => setWaiting(1));
      working.current = false;
      setBusy(false);
    }
  }

  return (
    <Card>
      <Label kind="heading">{"Health Connect " + noun + (noun === "step" || noun === "workout" ? "s" : "")}</Label>
      <Label>{source.description} Collected summaries are saved on this phone and sent when the home server is reachable; they stay until they are delivered or you discard them.</Label>
      {!collector && <Label>{"Install the current Sailfold Android build to access Health Connect " + noun + " data."}</Label>}
      {status?.available === false && <Label>Health Connect is unavailable. Install or update it in Android, then reopen Devices.</Label>}
      {status?.available && !status.granted && (
        <>
          <Label>{"Access to " + noun + " data is off, so nothing is read or sent. Allow it to sync; if you turned it off, allow it again and then retry."}</Label>
          <Action title={"Allow " + noun + " access"} disabled={busy} busy={busy && doing === "grant access" && "Waiting for Android…"} onPress={() => run("grant access")} />
        </>
      )}
      {status?.granted && (
        <Action
          title={status.pending ? "Retry " + noun + " sync" : source.syncTitle}
          disabled={busy}
          busy={busy && doing === "sync" && "Syncing…"}
          onPress={() => run("sync")}
        />
      )}
      {waiting > 0 && (
        <Action title="Send saved uploads" disabled={busy} busy={busy && doing === "send saved uploads" && "Sending…"} onPress={() => run("send saved uploads")} />
      )}
      {(status?.pending || waiting > 0) && (
        <Action title="Discard pending sync" disabled={busy} busy={busy && doing === "discard the pending sync" && "Discarding…"} onPress={() => run("discard the pending sync")} />
      )}
      {waiting > 0 && <Label kind="status">{waiting} saved {noun} upload{waiting === 1 ? "" : "s"} waiting for the home server.</Label>}
      {busy && <Label kind="status">{"Checking " + noun + " sync…"}</Label>}
      {!!notice && <Label kind="status">{notice}</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
    </Card>
  );
}
