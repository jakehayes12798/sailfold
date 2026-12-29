import React, { useContext, useEffect, useRef, useState } from "react";
import {
  AccessibilityInfo,
  Modal,
  Pressable,
  ScrollView,
  Text,
  TextInput,
  type TextInputProps,
  View,
  useColorScheme,
} from "react-native";
import { chrome } from "./chrome";
import { AppearanceContext, darkAppearance } from "./appearance";
import { type } from "./type";
import { useScreenSession } from "./workspaceState";

export function usePalette() {
  const appearance = useContext(AppearanceContext);
  return chrome(darkAppearance(appearance, useColorScheme())).palette;
}

type Children = { children: React.ReactNode };

/** A panel: one group on a surface of its own. `boxed` adds an edge, for a dialog over the screen. */
export function Card({ children, boxed = false }: Children & { boxed?: boolean }) {
  const c = usePalette();
  return (
    <View
      style={{
        backgroundColor: c.surface,
        borderColor: c.line,
        borderWidth: boxed ? 1 : 0,
        borderRadius: 22,
        padding: 16,
        gap: 8,
        boxShadow: "0px 2px 10px rgba(22, 26, 51, 0.06)",
      }}
    >
      {children}
    </View>
  );
}

type LabelKind =
  "title" | "heading" | "subheading" | "figure" | "warning" | "caption" | "body" | "alert" | "status";
export function Label({
  children,
  kind = "body",
}: Children & { kind?: LabelKind }) {
  const c = usePalette();
  const heading =
    kind === "title" || kind === "heading" || kind === "subheading";
  const style = {
    title: [type.title, { color: c.ink }],
    heading: [type.section, { color: c.ink }],
    subheading: [type.item, { color: c.ink }],
    figure: [type.item, { color: c.ink }],
    warning: [type.item, { color: c.danger }],
    caption: [type.small, { color: c.muted }],
    body: [type.body, { color: c.muted }],
    alert: [type.body, { color: c.danger }],
    status: [type.body, { color: c.ink }],
  }[kind];
  return (
    <Text
      accessibilityRole={
        heading ? "header" : kind === "alert" ? "alert" : undefined
      }
      accessibilityLiveRegion={
        kind === "alert" || kind === "status" ? "polite" : undefined
      }
      style={style}
    >
      {children}
    </Text>
  );
}

export function Action({
  title,
  onPress,
  primary = false,
  secondary = false,
  destructive = false,
  disabled = false,
  selected,
  expanded,
  accessibilityLabel,
}: {
  title: string;
  onPress: () => void;
  primary?: boolean;
  /** A surface button with a border. Without `primary` or `secondary`, a button is text only. */
  secondary?: boolean;
  destructive?: boolean;
  disabled?: boolean;
  selected?: boolean;
  expanded?: boolean;
  accessibilityLabel?: string;
}) {
  const c = usePalette();
  const filled = primary && !destructive;
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={accessibilityLabel}
      accessibilityState={{ disabled, selected, expanded }}
      disabled={disabled}
      onPress={onPress}
      style={({ pressed }) => ({
        alignSelf: "flex-start",
        maxWidth: "100%",
        minHeight: 48,
        minWidth: 48,
        paddingHorizontal: filled || secondary || destructive || selected ? 18 : 12,
        paddingVertical: 8,
        justifyContent: "center",
        borderRadius: 999,
        borderWidth: disabled || destructive || selected || (secondary && !filled) ? 1 : 0,
        // Disabled is a sunk fill and a dashed edge, not only a fainter button.
        borderStyle: disabled ? "dashed" : "solid",
        borderColor: disabled ? c.control : destructive ? c.danger : selected ? c.accent : c.control,
        backgroundColor: disabled
          ? c.sunk
          : filled
          ? c.accent
          : selected
            ? c.accentSoft
            : pressed
              ? destructive
                ? c.dangerSoft
                : c.sunk
              : secondary
                ? c.surface
                : "transparent",
        opacity: filled && pressed ? 0.8 : 1,
      })}
    >
      <Text
        style={[
          type.body,
          {
            fontWeight: "600",
            color: disabled
              ? c.muted
              : filled
              ? c.onAccent
              : destructive
                ? c.danger
                : secondary && !selected
                  ? c.ink
                  : c.accent,
          },
        ]}
      >
        {title}
      </Text>
    </Pressable>
  );
}

export function Field({
  label,
  invalid = false,
  ...props
}: TextInputProps & { label: string; invalid?: boolean }) {
  const c = usePalette();
  const [focused, setFocused] = useState(false);
  return (
    <View style={{ gap: 5 }}>
      <Label>{label}</Label>
      <TextInput
        {...props}
        accessibilityLabel={label}
        accessibilityState={{ disabled: props.editable === false }}
        onFocus={() => setFocused(true)}
        onBlur={() => setFocused(false)}
        placeholderTextColor={c.muted}
        style={[
          type.input,
          {
            color: c.ink,
            backgroundColor: props.editable === false ? c.sunk : c.surface,
            minHeight: 48,
            paddingHorizontal: 14,
            paddingVertical: 8,
            borderRadius: 14,
            borderWidth: 1,
            borderColor: invalid ? c.danger : c.control,
            outlineWidth: focused ? 3 : 0,
            outlineColor: c.accent,
            outlineOffset: 2,
          },
        ]}
      />
    </View>
  );
}

function focus(view: React.ComponentRef<typeof View> | null) {
  if (view) AccessibilityInfo.sendAccessibilityEvent(view, "focus");
}

/**
 * A decision the app is waiting on, shown over the screen. The caller supplies the buttons,
 * including the one that closes it without deciding; Android back does the same as `dismiss`.
 * It is hidden whenever its screen is not the visible, validated one.
 */
export function DecisionModal({
  title,
  dismiss,
  busy = false,
  children,
}: Children & { title: string; dismiss: () => void; busy?: boolean }) {
  const { ready } = useScreenSession();
  const heading = useRef<React.ComponentRef<typeof View>>(null);
  return (
    <Modal
      visible={ready}
      transparent
      animationType="fade"
      onShow={() => focus(heading.current)}
      onRequestClose={() => {
        if (!busy) dismiss();
      }}
    >
      <View
        accessibilityViewIsModal
        style={{ flex: 1, justifyContent: "center", padding: 16, backgroundColor: "rgba(8, 14, 24, 0.55)" }}
      >
        <ScrollView
          style={{ flexGrow: 0, width: "100%", maxWidth: 490, alignSelf: "center" }}
          keyboardShouldPersistTaps="handled"
        >
          <Card boxed>
            <View ref={heading} accessible accessibilityRole="header">
              <Label kind="heading">{title}</Label>
            </View>
            {children}
          </Card>
        </ScrollView>
      </View>
    </Modal>
  );
}

/** Stands in for a dismissed decision that is still pending, so the person can find it again. */
export function Waiting({
  title,
  review,
  takeFocus,
}: {
  title: string;
  review: () => void;
  takeFocus: boolean;
}) {
  const row = useRef<React.ComponentRef<typeof View>>(null);
  useEffect(() => {
    if (takeFocus) focus(row.current);
  }, []);
  return (
    <View style={{ gap: 4 }}>
      <View ref={row} accessible>
        <Label kind="status">Waiting for you: {title}</Label>
      </View>
      <Action title="Review" accessibilityLabel={"Review " + title} primary onPress={review} />
    </View>
  );
}
