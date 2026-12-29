import type { Gateway } from "./gateway";

export function HealthSummaries(_: { gateway: Gateway; member: string; onReleased?: () => void }) {
  return null;
}
