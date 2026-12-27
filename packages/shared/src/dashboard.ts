import { available, field, parts, type View } from "./lensViews.ts";
import { object, rows, type GatewayClient } from "./client.ts";
export const people: View[] = [
  {
    lens: "Health",
    title: "Health access",
    tool: "list_health_people",
    project: visibility,
  },
  {
    lens: "Finance",
    title: "Finance access",
    tool: "list_finance_shares",
    project: visibility,
  },
];
function visibility(data: unknown) {
  return rows(object(data).people).map((row) => ({
    title: field(row.name, "Member"),
    detail: parts(
      row.relationship,
      row.includesSensitive === true || row.includesSensitiveAccounts === true
        ? "Includes sensitive records"
        : "Standard access",
    ),
  }));
}
export function sharingViews(gateway: Pick<GatewayClient, "has">) {
  return people.filter((view) => gateway.has(view.tool));
}
/** The member's pinned card first; the rest keep their order. Both apps store the pin per member and perspective. */
export function pinnedFirst<T extends { tool: string }>(cards: readonly T[], pin?: string): T[] {
  return [...cards].sort((a, b) => Number(b.tool === pin) - Number(a.tool === pin));
}
export function dashboard(gateway: Pick<GatewayClient, "has">, household = false) {
  const cards = available(gateway);
  return household
    ? [...sharingViews(gateway), ...cards.filter((v) => v.lens === "Pets")]
    : cards.filter(
        (v) => v.args?.person === "me" && v.tool !== "search_health_records",
      );
}
