// Proves a browser app can build against the shared package: DOM types only, no React Native or Expo.
// `pnpm check` type-checks it and `pnpm build` bundles it for the browser. Nothing runs it.
import { offered } from "@sailfold/shared/capabilities";
import { GatewayClient, message } from "@sailfold/shared/client";
import { dashboard } from "@sailfold/shared/dashboard";
import { light, type Palette } from "@sailfold/shared/tokens";

export async function start(csrf: () => string, expired: (reason: string) => void) {
  const gateway = new GatewayClient(
    { kind: "cookie", headers: () => ({ "X-CSRF-Token": csrf() }) },
    (url, options) => fetch(url, options),
    expired,
    { name: "Sailfold web", version: "0.1.0" },
  );
  const theme: Palette = light;
  try {
    await gateway.connect();
    return { theme, cards: dashboard(gateway), offered: offered("web", gateway), problem: "" };
  } catch (error) {
    return { theme, cards: [], offered: [], problem: message(error) };
  }
}
