import React from "react";
import { Text, View } from "react-native";
import { featureLabel, type Feature } from "@sailfold/shared/attention";
import { CircleAlert, CircleCheck } from "./icons";
import { type } from "./type";
import { usePalette } from "./ui";

/**
 * The single most urgent item on Home: a state chip with an icon and words, a title that says what and when,
 * one line saying where it came from, and the actions. Never more than one on a screen.
 */
export function FeatureCard({ children, ...card }: Feature & { children?: React.ReactNode }) {
  const c = usePalette();
  const clear = card.state === "clear";
  const Icon = clear ? CircleCheck : CircleAlert;
  const tone = clear ? c.success : c.attention;
  return (
    <View style={{ backgroundColor: c.feature, borderRadius: 14, padding: 20, gap: 12 }}>
      <View
        style={{
          flexDirection: "row",
          alignItems: "center",
          alignSelf: "flex-start",
          gap: 6,
          borderRadius: 999,
          paddingHorizontal: 10,
          paddingVertical: 3,
          backgroundColor: clear ? c.successSoft : c.attentionSoft,
        }}
      >
        <Icon size={18} strokeWidth={1.7} color={tone} />
        <Text style={[type.small, { fontWeight: "600", color: tone, flexShrink: 1 }]}>{featureLabel(card)}</Text>
      </View>
      <Text accessibilityRole="header" style={[type.featureTitle, { color: c.onFeature }]}>
        {card.title}
      </Text>
      <Text style={[type.body, { color: c.onFeatureMuted }]}>{card.detail}</Text>
      {children}
    </View>
  );
}
