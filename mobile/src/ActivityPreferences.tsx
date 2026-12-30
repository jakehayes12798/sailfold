import React, { useEffect, useRef, useState } from "react";
import { message, type Gateway } from "./gateway";
import {
  preferenceArguments,
  readPreferences,
  type Preferences,
} from "@sailfold/shared/activity";
import { Action, Card, Field, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

export function ActivityPreferences({ gateway }: { gateway: Gateway }) {
  const [expanded, setExpanded] = useState(false);
  const [preferences, setPreferences] = useState<Preferences>();
  const [failure, setFailure] = useState("");
  const [saved, setSaved] = useState(false);
  const [busy, setBusy] = useState(false);
  const [retry, setRetry] = useState(0);
  const pending = useRef(false);
  const { ready, revision } = useScreenSession();
  const canSave = gateway.has("set_activity_notification_preferences");

  useEffect(() => {
    if (!expanded || !ready) return;
    let current = true;
    setPreferences(undefined);
    setFailure("");
    setSaved(false);
    void gateway
      .call("get_activity_notification_preferences")
      .then(readPreferences)
      .then((result) => {
        if (current) setPreferences(result);
      })
      .catch((error) => {
        if (current) setFailure(message(error));
      });
    return () => {
      current = false;
    };
  }, [expanded, gateway, ready, retry, revision]);

  async function save() {
    if (!preferences || !canSave || !ready || pending.current) return;
    pending.current = true;
    setBusy(true);
    setFailure("");
    setSaved(false);
    try {
      const timeZone =
        Intl.DateTimeFormat().resolvedOptions().timeZone || "UTC";
      const result = await gateway.call(
        "set_activity_notification_preferences",
        preferenceArguments(preferences, timeZone),
      );
      setPreferences(readPreferences(result));
      setSaved(true);
    } catch (error) {
      setFailure(message(error));
    } finally {
      setBusy(false);
      pending.current = false;
    }
  }

  return (
    <Card>
      <Action
        title="Notification preferences"
        expanded={expanded}
        onPress={() => setExpanded(!expanded)}
      />
      {expanded && (
        <>
          <Label>
            These choices apply when your household enables mobile push
            delivery.
          </Label>
          {!!failure && <Label kind="alert">{failure}</Label>}
          {saved && (
            <Label kind="status">Notification preferences saved.</Label>
          )}
          {!preferences && !failure && (
            <Label kind="status">Loading notification preferences…</Label>
          )}
          {!preferences && !!failure && (
            <Action
              title="Retry loading preferences"
              onPress={() => setRetry(retry + 1)}
            />
          )}
          {preferences && (
            <>
              <Label>Saved time zone: {preferences.timeZone}</Label>
              <Action
                title="Allow care reminder notifications"
                selected={preferences.careReminders}
                disabled={busy || !canSave}
                onPress={() => {
                  setSaved(false);
                  setPreferences({
                    ...preferences,
                    careReminders: !preferences.careReminders,
                  });
                }}
              />
              <Field
                label="Quiet hours start (HH:MM)"
                value={preferences.quietStart}
                editable={!busy && canSave}
                onChangeText={(quietStart) => {
                  setSaved(false);
                  setPreferences({ ...preferences, quietStart });
                }}
              />
              <Field
                label="Quiet hours end (HH:MM)"
                value={preferences.quietEnd}
                editable={!busy && canSave}
                onChangeText={(quietEnd) => {
                  setSaved(false);
                  setPreferences({ ...preferences, quietEnd });
                }}
              />
              <Label>
                Leave both times empty to turn off quiet hours. Saving uses your
                device’s time zone.
              </Label>
              <Field
                label="Most notifications a day (empty for no limit)"
                value={preferences.dailyLimit}
                editable={!busy && canSave}
                onChangeText={(dailyLimit) => {
                  setSaved(false);
                  setPreferences({ ...preferences, dailyLimit });
                }}
              />
              {canSave && (
                <Action
                  title="Save notification preferences"
                  primary
                  disabled={busy}
                  busy={busy && "Saving preferences…"}
                  onPress={save}
                />
              )}
            </>
          )}
        </>
      )}
    </Card>
  );
}
