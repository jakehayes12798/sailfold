import { dark, light } from "@sailfold/shared/tokens";

export function chrome(workspace: boolean, darkMode: boolean) {
  const night = !workspace || darkMode;
  const palette = night ? dark : light;
  return {
    palette,
    barStyle: night ? ("light-content" as const) : ("dark-content" as const),
  };
}
