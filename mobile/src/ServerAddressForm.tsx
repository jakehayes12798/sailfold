import React, { useState } from "react";
import { message } from "./gateway";
import { Action, Field, Label } from "./ui";

/** Lets a signed-out member point the app at their home server's new address. */
export function ServerAddressForm({
  address,
  change,
}: {
  address: string;
  change: (input: string) => Promise<void>;
}) {
  const [open, setOpen] = useState(false);
  const [input, setInput] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function save() {
    setBusy(true);
    setError("");
    try {
      await change(input);
      setInput("");
      setOpen(false);
    } catch (reason) {
      setError(message(reason));
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <Action
        title="Server address"
        expanded={open}
        onPress={() => setOpen(!open)}
      />
      {open && (
        <>
          <Label>
            This app uses {address}. Change it only if the person who manages
            your home server gave you a new address. Changing it signs you out.
          </Label>
          <Field
            label="New server address"
            value={input}
            onChangeText={setInput}
            editable={!busy}
            invalid={!!error}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="url"
          />
          {!!error && <Label kind="alert">{error}</Label>}
          <Action
            title="Use this address"
            busy={busy && "Checking…"}
            disabled={busy}
            secondary
            onPress={save}
          />
        </>
      )}
    </>
  );
}
