import React, { useEffect, useState } from "react";
import { Image, Pressable, Text, View } from "react-native";
import type { Level } from "@sailfold/shared/petCare";
import { Calendar, CircleAlert, Clock } from "./icons";
import { type } from "./type";
import { Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

const pictureSize = 64;

const markers = {
  overdue: { size: 52, icon: CircleAlert, fill: "attention", ink: "surface" },
  today: { size: 42, icon: Clock, fill: "attentionSoft", ink: "attention" },
  soon: { size: 32, icon: Calendar, fill: "accentSoft", ink: "accent" },
} as const;

/**
 * A list entry with its picture on the right. With `onPress` the whole card is
 * one button; without it the card is plain text that screen readers read once.
 * The placeholder stays when there is no photo or it cannot be loaded.
 */
export function PictureCard({
  title,
  detail,
  placeholder,
  load,
  onPress,
  level,
  due,
}: {
  title: string;
  detail: string;
  placeholder: string;
  load?: () => Promise<string | undefined>;
  onPress?: () => void;
  /** How soon the subject's next care is. It sets the corner marker and the card's edge. */
  level?: Level;
  /** The words for that care, such as "Due today: Rabies booster". */
  due?: string;
}) {
  const c = usePalette();
  const [uri, setUri] = useState<string>();
  const { ready, revision } = useScreenSession();
  // The list keys each card by its subject, so it never shows another's picture. Leaving the
  // screen drops the photo, and coming back loads it again.
  useEffect(() => {
    if (!ready) return;
    let current = true;
    load?.().then(
      (found) => current && setUri(found),
      // The pet's own page says why a photo cannot be loaded.
      () => {},
    );
    return () => {
      current = false;
      setUri(undefined);
    };
  }, [ready, revision]);
  const label = [title, detail, due, uri ? "Has a profile photo" : placeholder]
    .filter(Boolean)
    .join(". ");
  // Size, icon, edge and words all change with urgency, so color is never the only sign.
  const marker = !level || level === "none" ? undefined : markers[level];
  const frame = {
    flexDirection: "row" as const,
    alignItems: "center" as const,
    gap: 12,
    minHeight: 48,
    padding: 16,
    // A card that can carry a corner marker keeps room for the largest one, so pictures line up down the list.
    paddingRight: level ? markers.overdue.size : 16,
    backgroundColor: c.surface,
    borderRadius: 28,
    borderBottomLeftRadius: 8,
    borderWidth: level === "overdue" ? 3 : level === "today" ? 2 : 1,
    borderStyle: level === "today" ? ("dashed" as const) : ("solid" as const),
    borderColor: level === "overdue" || level === "today" ? c.attention : c.line,
  };
  const content = (
    <>
      <View style={{ flex: 1, gap: 4 }}>
        <Label kind="subheading">{title}</Label>
        {!!detail && <Label>{detail}</Label>}
        {!!due && (
          <Text style={level === "overdue" || level === "today" ? [type.item, { color: c.attention }] : [type.small, { color: c.muted }]}>
            {due}
          </Text>
        )}
      </View>
      {uri ? (
        <Image
          source={{ uri }}
          resizeMode="cover"
          resizeMethod="resize"
          style={{ width: pictureSize, height: pictureSize, borderRadius: pictureSize / 2 }}
          onError={() => setUri(undefined)}
        />
      ) : (
      <View
        style={{
          width: pictureSize,
          height: pictureSize,
          borderRadius: pictureSize / 2,
          backgroundColor: c.accentSoft,
          alignItems: "center",
          justifyContent: "center",
        }}
      >
        {/* Fixed size so it stays inside the picture; the card label carries it too. */}
        <Text
          allowFontScaling={false}
          style={{ fontFamily: "Instrument Sans", color: c.accent, fontSize: 11, textAlign: "center" }}
        >
          {placeholder.replace(" profile ", "\nprofile\n")}
        </Text>
      </View>
      )}
      {marker && (
        <View
          style={{
            position: "absolute",
            top: -1,
            right: -1,
            width: marker.size,
            height: marker.size,
            borderTopRightRadius: 26,
            borderBottomLeftRadius: marker.size,
            alignItems: "flex-end",
            padding: marker.size / 6,
            backgroundColor: c[marker.fill],
          }}
        >
          <marker.icon size={marker.size / 2.4} strokeWidth={2} color={c[marker.ink]} />
        </View>
      )}
    </>
  );

  return onPress ? (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      onPress={onPress}
      style={({ pressed }) => [
        frame,
        pressed && { backgroundColor: c.sunk },
      ]}
    >
      {content}
    </Pressable>
  ) : (
    <View accessible accessibilityLabel={label} style={frame}>
      {content}
    </View>
  );
}
