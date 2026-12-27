import { useEffect, useRef, useState } from "react";
import { message } from "./gateway.ts";
import { safeErrorCode } from "./session.ts";

type Account = {
  unlockSupported?: boolean;
  unlockEnabled(member: string): Promise<boolean>;
  enableUnlock(member: string): Promise<void>;
  disableUnlock(): Promise<void>;
} | null;

export function useUnlockSettings(account: Account, member: string | undefined) {
  const available = account?.unlockSupported === true;
  const [saved, setSaved] = useState<{ member: string; enabled: boolean }>();
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const pending = useRef(false);
  const choice = saved?.member === member ? saved : undefined;

  useEffect(() => {
    let active = true;
    setError("");
    setSaved(undefined);
    if (!available || !member) return;
    void account!.unlockEnabled(member).then(
      (enabled) => {
        if (active) setSaved({ member, enabled });
      },
      (reason) => {
        if (!active) return;
        report("load", reason);
        setSaved({ member, enabled: false });
        setError("Sailfold couldn’t read the unlock setting. Choose the option to save it again.");
      },
    );
    return () => { active = false; };
  }, [member, available]);

  async function change(enabled: boolean) {
    if (!available || !member || !choice || pending.current) return;
    pending.current = true;
    setSaving(true);
    setError("");
    try {
      await (enabled ? account!.enableUnlock(member) : account!.disableUnlock());
      setSaved({ member, enabled });
    } catch (reason) {
      report("save", reason);
      setError(message(reason));
    } finally {
      pending.current = false;
      setSaving(false);
    }
  }

  return {
    available,
    enabled: choice?.enabled === true,
    busy: saving || !choice,
    error,
    change,
  };
}

function report(operation: "load" | "save", reason: unknown) {
  console.warn("Sailfold unlock preference diagnostic", {
    operation,
    code: safeErrorCode(reason),
  });
}
