import React from "react";
import { View } from "react-native";
import { SvgXml } from "react-native-svg";
import { dark } from "@sailfold/shared/tokens";
import { lockup, lockupDark, markSmall, markSmallDark } from "./brandArt";
import { usePalette } from "./ui";

/** The Sailfold mark at header size. Decorative: the screen title is beside it and its button carries the label. */
export function Mark({ size }: { size: number }) {
  const night = usePalette().canvas === dark.canvas;
  return (
    <SvgXml xml={night ? markSmallDark : markSmall} width={size} height={size} accessible={false} importantForAccessibility="no-hide-descendants" />
  );
}

/** The Sailfold mark and drawn wordmark, which the style guide says not to reset in a font. */
export function Lockup({ height }: { height: number }) {
  const night = usePalette().canvas === dark.canvas;
  return (
    <View accessible accessibilityRole="header" accessibilityLabel="Sailfold">
      {/* The lockup master is 387 by 100. */}
      <SvgXml xml={night ? lockupDark : lockup} width={height * 3.87} height={height} />
    </View>
  );
}
