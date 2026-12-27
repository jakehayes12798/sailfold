import { useEffect, useRef, useState } from "react";
import { loadCaptureAllowed, storeCaptureAllowed } from "./preferences";
import { safeErrorCode } from "./session";

type SavedOptIn = { member: string; allowed: boolean; retryBlock?: boolean };

export function useCaptureSettings(
  member: string | undefined,
  blockCapture: () => Promise<void>,
) {
  const [saved, setSaved] = useState<SavedOptIn>();
  const [error, setError] = useState("");
  const [saving, setSaving] = useState(false);
  const pending = useRef(false);
  const currentMember = useRef(member);
  currentMember.current = member;
  const choice = saved?.member === member ? saved : undefined;

  useEffect(() => {
    let active = true;
    setError("");
    setSaved(undefined);
    if (!member) return;
    void loadCaptureAllowed(member).then(
      (allowed) => {
        if (active) setSaved({ member, allowed });
      },
      (reason) => {
        if (!active) return;
        report("load", reason);
        setSaved({ member, allowed: false });
        setError("Sailfold couldn’t read the screenshot setting. Choose an option to save it again.");
      },
    );
    return () => { active = false; };
  }, [member]);

  async function change(allowed: boolean) {
    if (!member || !choice || pending.current) return;
    pending.current = true;
    setSaving(true);
    setError("");
    if (!allowed) setSaved({ member, allowed: false });
    try {
      if (!allowed) await blockCapture();
      await storeCaptureAllowed(member, allowed);
      if (currentMember.current === member) setSaved({ member, allowed });
    } catch (reason) {
      report("save", reason);
      if (currentMember.current === member) {
        if (!allowed) setSaved({ member, allowed: false, retryBlock: true });
        setError("Sailfold couldn’t save the screenshot setting. Check device storage and try again before reopening the app.");
      }
    } finally {
      pending.current = false;
      setSaving(false);
    }
  }

  return {
    allowed: choice?.allowed === true,
    remembered: !!(choice?.allowed || choice?.retryBlock),
    busy: saving || !choice,
    error,
    change,
  };
}

function report(operation: "load" | "save", reason: unknown) {
  console.warn("Sailfold screenshot preference diagnostic", {
    operation,
    code: safeErrorCode(reason),
  });
}
