import React, { useEffect, useRef } from "react";
import {
  AccessibilityInfo,
  ActivityIndicator,
  BackHandler,
  ScrollView,
  View,
} from "react-native";
import { Action, Label, usePalette } from "./ui";

/**
 * Takes the whole screen while this device signs out. With an `error`, the home server did not
 * confirm the sign-out, and the member chooses to retry or to sign out on this phone only.
 */
export function SigningOut({
  error,
  retry,
  leave,
}: {
  error?: string;
  retry: () => void;
  leave: () => void;
}) {
  const c = usePalette();
  const progress = useRef<React.ComponentRef<typeof View>>(null);

  useEffect(() => {
    if (error) {
      AccessibilityInfo.announceForAccessibility("Sign-out not confirmed. " + error);
      return;
    }
    AccessibilityInfo.announceForAccessibility("Signing out");
    if (progress.current)
      AccessibilityInfo.sendAccessibilityEvent(progress.current, "focus");
    // Back does nothing until sign-out finishes or fails.
    const handler = BackHandler.addEventListener("hardwareBackPress", () => true);
    return () => handler.remove();
  }, [error]);

  return (
    <ScrollView
      contentContainerStyle={{
        flexGrow: 1,
        justifyContent: "center",
        padding: 24,
        gap: 14,
        width: "100%",
        maxWidth: 490,
        alignSelf: "center",
      }}
    >
      {error ? (
        <>
          <Label kind="heading">Sign-out isn’t confirmed</Label>
          <Label kind="alert">
            Your home server didn’t confirm that this device session was removed. {error}
          </Label>
          <Label>
            You can try again, or sign out on this phone only. The session may then stay listed.
            To remove it, open Household → Devices on a signed-in device and sign it out.
          </Label>
          <Action title="Try again" primary onPress={retry} />
          <Action title="Sign out on this phone anyway" destructive onPress={leave} />
        </>
      ) : (
        <View ref={progress} accessible accessibilityLabel="Signing out" style={{ alignItems: "center", gap: 20 }}>
          <ActivityIndicator size={96} color={c.accent} />
          <Label kind="title">Signing out...</Label>
        </View>
      )}
    </ScrollView>
  );
}
