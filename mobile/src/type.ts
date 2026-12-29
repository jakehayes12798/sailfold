import type { TextStyle } from "react-native";

// The phone sizes of docs/brand/sailfold/STYLE-GUIDE.md. Android scales them with the member's text size.
const display = { fontFamily: "Bricolage Grotesque", fontWeight: "500" } satisfies TextStyle;
const sans = { fontFamily: "Instrument Sans", fontWeight: "400", fontVariant: ["tabular-nums"] } satisfies TextStyle;

export const type = {
  title: { ...display, fontWeight: "700", fontSize: 30, lineHeight: 36 },
  section: { ...display, fontSize: 21, lineHeight: 28 },
  item: { ...display, fontSize: 17, lineHeight: 24, fontVariant: ["tabular-nums"] },
  body: { ...sans, fontSize: 15, lineHeight: 23 },
  input: { ...sans, fontSize: 16, lineHeight: 24 },
  small: { ...sans, fontSize: 13, lineHeight: 19 },
  chip: { ...sans, fontWeight: "600", fontSize: 12, lineHeight: 17 },
} satisfies Record<string, TextStyle>;
