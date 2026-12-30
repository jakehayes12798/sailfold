import React, { useState } from "react";
import { privacyNotice } from "@sailfold/shared/privacy";
import { ScrollView } from "react-native";
import { Action, Card, Label } from "./ui";
import { Sail } from "./Sail";
import { appearances, type Appearance } from "./appearance";

export type SettingsProps = {
  appearance: Appearance;
  busy: boolean;
  error: string;
  chooseAppearance: (value: Appearance) => Promise<void>;
  unlock?: {
    available: boolean;
    enabled: boolean;
    busy: boolean;
    error: string;
    change: (enable: boolean) => Promise<void>;
  };
  capture?: {
    available?: boolean;
    allowed: boolean;
    remembered: boolean;
    busy: boolean;
    error: string;
    change: (allow: boolean) => Promise<void>;
  };
};

const titles: Record<Appearance, string> = {
  system: "System",
  light: "Light",
  dark: "Dark",
};

export function Settings({ appearance, busy, error, chooseAppearance, capture, unlock }: SettingsProps) {
  // Which choice is being saved, so only its button shows that it is working.
  const [choosing, setChoosing] = useState<Appearance>();
  return (
    <ScrollView contentContainerStyle={{ width: "100%", maxWidth: 730, alignSelf: "center", padding: 16, gap: 14 }}>
      <Sail title="Settings" context="How Sailfold behaves for you on this phone" />
      <Card>
        <Label kind="heading">Appearance</Label>
        <Label>System follows your device’s appearance setting.</Label>
        {appearances.map((choice) => (
          <Action
            key={choice}
            title={titles[choice]}
            selected={appearance === choice}
            disabled={busy}
            busy={busy && choosing === choice && "Saving…"}
            onPress={() => {
              setChoosing(choice);
              return chooseAppearance(choice);
            }}
          />
        ))}
        {!!error && <Label kind="alert">{error}</Label>}
      </Card>
      {unlock?.available && (
        <Card>
          <Label kind="heading">Stay signed in</Label>
          <Label>
            After you close Sailfold, open it again with your fingerprint, face or screen lock.
            Anyone who can unlock this phone, including with its PIN, can then open your records.
          </Label>
          <Label kind="status">{unlock.enabled ? "Unlock with this phone is on" : "Full sign-in after closing is on"}</Label>
          <Action
            title={unlock.enabled ? "Require full sign-in" : "Unlock with this phone"}
            disabled={unlock.busy}
            busy={unlock.busy && "Saving…"}
            onPress={() => unlock.change(!unlock.enabled)}
          />
          {!!unlock.error && <Label kind="alert">{unlock.error}</Label>}
        </Card>
      )}
      {capture && (
        <Card>
          <Label kind="heading">Screenshots</Label>
          {capture.available ? (
            <>
              <Label>
                Allowing screenshots also allows screen recordings. Captures may include private records.
                Sailfold remembers your choice for this account on this device.
              </Label>
              <Label kind="status">{capture.allowed ? "Screenshots allowed" : "Screenshots blocked"}</Label>
              <Action
                title={capture.remembered ? "Block screenshots" : "Allow screenshots"}
                disabled={capture.busy}
                busy={capture.busy && "Saving…"}
                onPress={() => capture.change(!capture.remembered)}
              />
              {!!capture.error && <Label kind="alert">{capture.error}</Label>}
            </>
          ) : (
            <Label>Screenshots stay blocked on this device. To allow them, use the current app on Android 13 or newer or on iOS.</Label>
          )}
        </Card>
      )}
      <Card>
        <Label kind="heading">Privacy</Label>
        <Label>{privacyNotice}</Label>
      </Card>
    </ScrollView>
  );
}
