import React from "react";
import { Text, View } from "react-native";
import Svg, { Path } from "react-native-svg";
import { careWords } from "@sailfold/shared/petCare";
import { dayName } from "@sailfold/shared/attention";
import { Calendar, CircleAlert, Clock } from "./icons";
import { type } from "./type";
import { usePalette } from "./ui";

export type Need = {
  key: string;
  item: string;
  who?: string;
  dueOn: string;
  daysOverdue: number;
  action?: React.ReactNode;
};

/** How soon an item is due: a toned chip with an icon and words, as the web app's rows have. */
function DueChip({ need }: { need: Need }) {
  const c = usePalette();
  const ahead = need.daysOverdue < 0;
  const Icon = ahead ? Calendar : need.daysOverdue ? CircleAlert : Clock;
  const color = ahead ? c.muted : c.attention;
  return (
    <View
      style={{
        flexDirection: "row",
        alignItems: "center",
        alignSelf: "flex-start",
        maxWidth: "100%",
        gap: 4,
        paddingHorizontal: 10,
        paddingVertical: 2,
        borderRadius: 999,
        backgroundColor: ahead ? c.sunk : c.attentionSoft,
      }}
    >
      <Icon size={16} strokeWidth={1.7} color={color} />
      <Text style={[type.small, { fontWeight: "600", color, flexShrink: 1 }]}>
        {careWords(-need.daysOverdue, dayName(need.dueOn))}
      </Text>
    </View>
  );
}

/**
 * The header of a screen: a sail holding whose page this is, its title, and what needs the member. Items due are
 * said in words, so color is never the only sign.
 */
export function Sail({
  title,
  context,
  heading,
  needs = [],
  more = 0,
  children,
}: {
  title: string;
  context?: string;
  heading?: string;
  needs?: Need[];
  /** How many needed items are not listed. */
  more?: number;
  children?: React.ReactNode;
}) {
  const c = usePalette();
  return (
    <View>
      <View style={{ backgroundColor: c.feature, borderTopLeftRadius: 28, borderTopRightRadius: 28, padding: 20, paddingBottom: 8, gap: 8 }}>
        {!!context && <Text style={[type.small, { color: c.onFeatureMuted }]}>{context}</Text>}
        <Text accessibilityRole="header" style={[type.title, { color: c.onFeature }]}>
          {title}
        </Text>
        {!!heading && (
          <Text accessibilityRole="header" accessibilityLiveRegion="polite" style={[type.section, { color: c.onFeature }]}>
            {heading}
          </Text>
        )}
        {needs.map((need) => (
          <View key={need.key} style={{ borderTopWidth: 1, borderColor: c.onFeatureMuted, paddingTop: 8, gap: 4 }}>
            <DueChip need={need} />
            <Text style={[type.item, { color: c.onFeature }]}>{need.item}</Text>
            {/* The chip says how late; this line adds whose it is and, once due, the date. */}
            {!!(need.who || need.daysOverdue >= 0) && (
              <Text style={[type.small, { color: c.onFeatureMuted }]}>
                {[need.who, need.daysOverdue < 0 ? "" : "due " + dayName(need.dueOn)].filter(Boolean).join(" · ")}
              </Text>
            )}
            {need.action}
          </View>
        ))}
        {more > 0 && <Text style={[type.small, { color: c.onFeatureMuted }]}>and {more} more</Text>}
        {children}
      </View>
      {/* The curved edge of the sail. */}
      <View accessibilityElementsHidden importantForAccessibility="no-hide-descendants" style={{ marginTop: -1 }}>
        <Svg width="100%" height={18} viewBox="0 0 100 10" preserveAspectRatio="none">
          <Path d="M0 0H100V3C72 3.5 55 10 30 10C18 10 8 9 0 7.5Z" fill={c.feature} />
        </Svg>
      </View>
    </View>
  );
}
