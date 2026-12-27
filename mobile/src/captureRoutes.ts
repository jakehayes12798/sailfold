import type { HandoffTarget } from "./Handoff";

/** A Lens destination a member can send a captured document to. */
export type CaptureRoute = {
  id: string;
  lens: string;
  title: string;
  /** The gateway tool that starts this destination's upload; the route is offered only when the member can call it. */
  tool: string;
  /** Plain-language description of what happens, shown before anything is sent. */
  summary: string;
  /** Words in a member's description of the document that point to this destination. */
  keywords: string[];
  target: Extract<HandoffTarget, { kind: "report" }>;
};

export const captureRoutes: CaptureRoute[] = [
  {
    id: "finance-credit-report",
    lens: "Finance",
    title: "Credit report (Finance)",
    tool: "start_credit_report_import",
    summary:
      "Opens a one-use upload link for a text-based credit report PDF. You review the extracted text before anything is saved to Finance. The PDF itself is not kept.",
    keywords: ["credit", "report", "equifax", "experian", "transunion", "fico", "score"],
    target: { kind: "report" },
  },
];

/** Routes the signed-in member is allowed to start. A route the gateway does not list is never shown. */
export function availableRoutes(gateway: { has(tool: string): boolean }) {
  return captureRoutes.filter((route) => gateway.has(route.tool));
}

export type RouteSuggestion = {
  /** The single best guess, or undefined when the description does not clearly point to one destination. */
  suggested?: CaptureRoute;
  /** True when the member must pick the destination themselves. */
  ambiguous: boolean;
};

/**
 * Suggest a destination from the member's own description of the document.
 * A suggestion only highlights a route; the caller still needs an explicit member choice before anything is sent.
 * No match, or a tie between destinations, is ambiguous and suggests nothing.
 */
export function suggestRoute(
  routes: CaptureRoute[],
  description: string,
): RouteSuggestion {
  const words = new Set(description.toLowerCase().match(/[a-z0-9]+/g) ?? []);
  const scored = routes
    .map((route) => ({
      route,
      score: route.keywords.filter((word) => words.has(word)).length,
    }))
    .filter((entry) => entry.score > 0)
    .sort((a, b) => b.score - a.score);
  const [best, next] = scored;
  if (!best || (next && next.score === best.score))
    return { ambiguous: true };
  return { suggested: best.route, ambiguous: false };
}
