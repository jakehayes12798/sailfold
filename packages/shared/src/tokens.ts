// The Sailfold colors of docs/brand/sailfold/tokens.json, named by role. A test keeps them equal to that file.
// The mobile app draws with these; the web app carries the same values as CSS in web/src/design/tokens.css.
// Each app owns its own components and layout.
export const light = {
  canvas: "#F7F6F2",
  surface: "#FFFFFF",
  sunk: "#ECEBE5",
  ink: "#161A33",
  muted: "#54597A",
  line: "#DDDBD2",
  control: "#767A94",
  accent: "#3D4475",
  onAccent: "#FFFFFF",
  accentSoft: "#E6E7F4",
  attention: "#93390F",
  attentionSoft: "#FDE8DC",
  success: "#1D6E4B",
  successSoft: "#E0F0E8",
  danger: "#A3303A",
  dangerSoft: "#FBE6E8",
  info: "#245C85",
  infoSoft: "#E2EFF8",
  feature: "#161A33",
  onFeature: "#F7F6F2",
  onFeatureMuted: "#BBC0DD",
  highlight: "#E8643A",
};

/** The colors a theme supplies. */
export type Palette = typeof light;

export const dark: Palette = {
  canvas: "#0F1022",
  surface: "#191B34",
  sunk: "#0A0B18",
  ink: "#F1F0EA",
  muted: "#B3B7D0",
  line: "#2C2F4E",
  control: "#777CA4",
  accent: "#AAB4F2",
  onAccent: "#161A33",
  accentSoft: "#262B52",
  attention: "#FFAE8A",
  attentionSoft: "#3D2318",
  success: "#6CCB9C",
  successSoft: "#12352A",
  danger: "#F2929A",
  dangerSoft: "#3C1D26",
  info: "#8CC3EC",
  infoSoft: "#152F45",
  feature: "#262B52",
  onFeature: "#F1F0EA",
  onFeatureMuted: "#C3C7E2",
  highlight: "#FF8A5C",
};
