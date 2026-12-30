import React, { useState, useRef } from "react";
import { message, object, rows, type Gateway, GatewayError } from "./gateway";
import { field, parts, timestamp } from "@sailfold/shared/lensViews";
import { Action, DecisionModal, Field, Label } from "./ui";
import { Results } from "./Results";
import { useScreenSession } from "./workspaceState";

type Selection = {
  id: string;
  name: string;
  rename: boolean;
  current?: boolean;
  revision: number;
};

export function Devices({
  gateway,
  scrollToTop,
  signOut,
}: {
  gateway: Gateway;
  scrollToTop?: () => void;
  signOut?: (revoke: () => Promise<void>) => void;
}) {
  const { ready, revision } = useScreenSession();
  const [refresh, setRefresh] = useState(0);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState<{ revision: number; text: string }>();
  const [selection, setSelection] = useState<Selection>();
  const [label, setLabel] = useState("");
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const selected = selection?.revision === revision ? selection : undefined;

  async function save() {
    if (!ready || !selected || pending.current) return;
    const { id, rename, name, current } = selected;
    const newName = label.trim();
    const tool = rename ? "rename_mobile_device" : "revoke_mobile_device";
    if (!gateway.has(tool) || (rename && !newName)) return;
    async function change() {
      const result = object(
        await gateway.call(tool, { id, ...(rename ? { label: newName } : {}) }),
      );
      if (result.id !== id)
        throw new GatewayError(
          "The home server didn’t confirm this session. Refresh to check its status before retrying.",
        );
    }
    // Signing out this device takes the whole screen, so the app runs it from here on.
    if (!rename && current) {
      setSelection(undefined);
      signOut?.(change);
      return;
    }
    pending.current = true;
    setBusy(true);
    setError("");
    try {
      await change();
      setNotice({
        revision,
        text: rename
          ? "Device name saved as " + newName + "."
          : "Signed out session " + name + ".",
      });
      setSelection(undefined);
      setRefresh((value) => value + 1);
    } catch (reason) {
      setError(message(reason));
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  function select(next: Selection, name = "") {
    setLabel(name);
    setSelection(next);
    setNotice(undefined);
    setError("");
    scrollToTop?.();
  }

  return (
    <>
      {selected && (
        <DecisionModal
          title={(selected.rename ? "Rename " : "Sign out ") + selected.name + "?"}
          busy={busy}
          dismiss={() => setSelection(undefined)}
        >
          {selected.rename ? (
            <Field
              label="Device name"
              value={label}
              maxLength={48}
              onChangeText={setLabel}
              editable={!busy}
              invalid={!!error}
            />
          ) : (
            <Label>
              {selected.current
                ? "This device loses access and returns to sign-in after your home server confirms."
                : "This device session loses access on its next request. Someone can register it again by signing in."}
            </Label>
          )}
          {busy && (
            <Label kind="status">
              {selected.rename
                ? "Saving device name…"
                : "Signing out this session…"}
            </Label>
          )}
          {!!error && <Label kind="alert">{error}</Label>}
          <Action
            title={
              selected.rename ? "Save device name" : selected.current ? "Confirm sign-out" : "Sign this session out"
            }
            primary={selected.rename}
            destructive={!selected.rename}
            disabled={busy || (selected.rename && !label.trim())}
            busy={busy && (selected.rename ? "Saving…" : "Signing out…")}
            onPress={save}
          />
          <Action
            title="Cancel"
            disabled={busy}
            onPress={() => setSelection(undefined)}
          />
        </DecisionModal>
      )}
      {notice?.revision === revision && (
        <Label kind="status">{notice.text}</Label>
      )}
      <Results
        gateway={gateway}
        title="My device sessions"
        tool="list_mobile_devices"
        refreshToken={refresh}
        retainOnRefresh={false}
        emptyMessage="No signed-in device sessions were returned."
        project={(data) =>
          rows(data).map((row) => {
            const id = field(row.id);
            const current = row.current === true;
            const name = parts(
              row.label,
              field(row.platform),
              id.slice(0, 6),
              current ? "This session" : "",
            );
            return {
              title: name,
              detail: "Last seen " + timestamp(row.lastSeen),
              action: id && !selected && !busy && (
                <>
                  {gateway.has("rename_mobile_device") && (
                    <Action
                      title="Rename device"
                      accessibilityLabel={"Rename " + name}
                      onPress={() =>
                        select(
                          { id, name, rename: true, revision },
                          field(row.label),
                        )
                      }
                    />
                  )}
                  {gateway.has("revoke_mobile_device") && (!current || !!signOut) && (
                    <Action
                      title={current ? "Sign out this device" : "Sign this session out"}
                      accessibilityLabel={current ? "Sign out this device" : "Sign out " + name}
                      destructive
                      onPress={() =>
                        select({ id, name, rename: false, revision, current })
                      }
                    />
                  )}
                </>
              ),
            };
          })
        }
      />
    </>
  );
}
