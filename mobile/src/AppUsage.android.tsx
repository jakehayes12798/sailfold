import React, { useEffect, useRef, useState } from "react";
import { requireOptionalNativeModule } from "expo";
import { Action, Card, Label } from "./ui";
import { GatewayError, type Gateway } from "./gateway";
import { safeErrorCode } from "./session";
import { useScreenSession } from "./workspaceState";
import { discardQueue } from "./durableQueue";
import { deliverUsage, queuedUsage, syncUsage, usageQueue, type UsageBridge } from "./usageSync";

const bridge = requireOptionalNativeModule<UsageBridge>("SailfoldCapabilities");
const native = bridge?.inspectUsage ? bridge : undefined;

type Operation = "open Usage Access settings" | "sync app usage" | "send saved uploads" | "discard the saved uploads" | "register this phone again";

/** App usage for Digital Wellness: Android's Usage Access, a manual sync and its saved uploads. */
export function AppUsage({ gateway, member }: { gateway: Gateway; member: string }) {
  const { ready, revision } = useScreenSession();
  const account = JSON.stringify([gateway.origin, member]);
  const active = useRef({ ready, revision, account, gateway });
  active.current = { ready, revision, account, gateway };
  const working = useRef(false);
  const [status, setStatus] = useState<{ granted: boolean; registered: boolean }>();
  const [waiting, setWaiting] = useState(0);
  const [refresh, setRefresh] = useState(0);
  const [busy, setBusy] = useState(false);
  // The operation in progress, so only the button that started it shows that it is working.
  const [doing, setDoing] = useState<Operation>();
  const [notice, setNotice] = useState("");
  const [error, setError] = useState("");

  function failure(operation: string, cause: unknown) {
    const code = safeErrorCode(cause);
    console.warn("Sailfold app usage diagnostic", { operation, code });
    if (cause instanceof GatewayError) return cause.message;
    if (code === "ERR_PHONE_OTHER_ACCOUNT")
      return "This phone’s health and app usage data belongs to another Sailfold member, so nothing was collected. Sync only from your own phone, or ask that member to release it.";
    if (code === "ERR_PHONE_OWNER_UNKNOWN")
      return "This phone synced before Sailfold recorded who it belongs to, so nothing was collected. If its history is yours, choose Release this phone under Phone owner, then sync again. If it may be someone else’s, ask them first.";
    return "Sailfold couldn’t " + operation + " (" + code + "). Check Usage Access and device storage, then retry.";
  }

  useEffect(() => {
    if (!native || !ready || busy) return;
    let mounted = true;
    void Promise.all([native.inspectUsage(account), queuedUsage(native, account).catch(() => 1)]).then(([result, count]) => {
      if (!mounted) return;
      setStatus(result);
      setWaiting(count);
    }).catch((cause) => {
      if (mounted) setError(failure("check Usage Access", cause));
    });
    return () => { mounted = false; };
  }, [ready, revision, account, busy, refresh]);

  async function run(operation: Operation) {
    if (!native || !ready || working.current) return;
    working.current = true;
    setBusy(true);
    setDoing(operation);
    setError("");
    setNotice("");
    const current = () => active.current.ready && active.current.revision === revision &&
      active.current.account === account && active.current.gateway === gateway;
    try {
      if (operation === "open Usage Access settings") {
        await native.openUsageAccess();
        setNotice("Turn on Sailfold in Usage Access, return here and choose Check again.");
      } else if (operation === "discard the saved uploads") {
        await discardQueue(usageQueue(native), account);
        setNotice("Saved app usage uploads discarded.");
      } else if (operation === "register this phone again") {
        await discardQueue(usageQueue(native), account);
        await native.resetUsageDevice(account);
        setNotice("This phone will report as a new device on the next sync.");
      } else if (operation === "send saved uploads") {
        setNotice(await deliverUsage(gateway, native, account, current));
      } else {
        setNotice(await syncUsage(gateway, native, account, current));
      }
    } catch (cause) {
      setError(failure(operation, cause));
    } finally {
      await queuedUsage(native, account).then(setWaiting, () => setWaiting(1));
      working.current = false;
      setBusy(false);
    }
  }

  return (
    <Card>
      <Label kind="heading">App usage</Label>
      <Label>Send the time each app was on screen, by day, with app names and categories, to your home server’s Digital Wellness records. Nothing inside apps is read. It is sent only when you sync. Android keeps this history for only a few days, so sync at least weekly. Use this only on your own phone.</Label>
      {!native && <Label>Install the current Sailfold Android build to report app usage.</Label>}
      {status && !status.granted && (
        <>
          <Label>Permission required: Usage Access is off for Sailfold, so nothing is collected.</Label>
          <Action title="Open Usage Access settings" disabled={busy} busy={busy && doing === "open Usage Access settings" && "Opening…"} onPress={() => run("open Usage Access settings")} />
          <Action title="Check again" disabled={busy} onPress={() => setRefresh((value) => value + 1)} />
        </>
      )}
      {status?.granted && <Label kind="status">Usage Access is on.</Label>}
      {status && (status.granted || status.registered) && (
        <Action
          title={status.granted ? "Sync app usage" : "Tell the home server access is off"}
          disabled={busy}
          busy={busy && doing === "sync app usage" && "Syncing…"}
          onPress={() => run("sync app usage")}
        />
      )}
      {status?.registered && (
        <Action title="Register as a new phone" disabled={busy} busy={busy && doing === "register this phone again" && "Registering…"} onPress={() => run("register this phone again")} />
      )}
      {waiting > 0 && (
        <>
          <Label kind="status">{waiting} saved app usage upload{waiting === 1 ? "" : "s"} waiting for the home server.</Label>
          <Action title="Send saved uploads" disabled={busy} busy={busy && doing === "send saved uploads" && "Sending…"} onPress={() => run("send saved uploads")} />
          <Action title="Discard saved uploads" disabled={busy} busy={busy && doing === "discard the saved uploads" && "Discarding…"} onPress={() => run("discard the saved uploads")} />
        </>
      )}
      {busy && <Label kind="status">Working on app usage…</Label>}
      {!!notice && <Label kind="status">{notice}</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
    </Card>
  );
}
