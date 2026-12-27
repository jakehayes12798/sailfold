import { createContext } from "react";

export const appearances = ["system", "light", "dark"] as const;
export type Appearance = (typeof appearances)[number];
export const AppearanceContext = createContext<Appearance>("system");

export function darkAppearance(appearance: Appearance, system: string | null | undefined) {
  return appearance === "dark" || (appearance === "system" && system === "dark");
}
