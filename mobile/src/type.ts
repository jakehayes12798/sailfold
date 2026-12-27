import type { TextStyle } from "react-native";

// The phone sizes of docs/brand/sailfold/STYLE-GUIDE.md. Android scales them with the member's text size.
const display = { fontFamily: "Bricolage Grotesque", fontWeight: "500" } satisfies TextStyle;
const sans = { fontFamily: "Instrument Sans", fontWeight: "400", fontVariant: ["tabular-nums"] } satisfies TextStyle;

export const type = {
  title: { ...display, fontWeight: "700", fontSize: 28, lineHeight: 34 },
  featureTitle: { ...display, fontSize: 25, lineHeight: 30 },
  section: { ...display, fontSize: 23, lineHeight: 30 },
  item: { ...display, fontSize: 18, lineHeight: 24, fontVariant: ["tabular-nums"] },
  body: { ...sans, fontSize: 14, lineHeight: 22 },
  input: { ...sans, fontSize: 16, lineHeight: 24 },
  small: { ...sans, fontSize: 12, lineHeight: 18 },
} satisfies Record<string, TextStyle>;
