import { dark, light } from "@sailfold/shared/tokens";

export function chrome(darkMode: boolean) {
  const palette = darkMode ? dark : light;
  return {
    palette,
    barStyle: darkMode ? ("light-content" as const) : ("dark-content" as const),
  };
}
