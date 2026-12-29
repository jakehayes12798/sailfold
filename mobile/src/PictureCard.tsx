import React, { useEffect, useState } from "react";
import { Image, Pressable, Text, View } from "react-native";
import { Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

const pictureSize = 64;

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
}: {
  title: string;
  detail: string;
  placeholder: string;
  load?: () => Promise<string | undefined>;
  onPress?: () => void;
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
  const label = [title, detail, uri ? "Has a profile photo" : placeholder]
    .filter(Boolean)
    .join(". ");
  const frame = {
    flexDirection: "row" as const,
    alignItems: "center" as const,
    gap: 12,
    minHeight: 48,
    paddingVertical: 12,
    borderTopWidth: 1,
    borderColor: c.line,
  };
  const content = (
    <>
      <View style={{ flex: 1, gap: 4 }}>
        <Label kind="subheading">{title}</Label>
        {!!detail && <Label>{detail}</Label>}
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
    </>
  );

  return onPress ? (
    <Pressable
      accessibilityRole="button"
      accessibilityLabel={label}
      onPress={onPress}
      style={({ pressed }) => [
        frame,
        pressed && { backgroundColor: c.sunk, borderColor: c.accent },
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
