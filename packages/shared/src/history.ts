import { rows } from "./client.ts";
import { field, parts, timestamp } from "./lensViews.ts";

export function history(data: unknown, denials = false) {
  return rows(data)
    .filter((row) => !denials || row.outcome === "denied")
    .map((row) => ({
      title: parts(row.records, field(row.outcome, "Access event")),
      detail: parts(row.domain, field(row.tool).replaceAll("_", " "), row.origin),
      value: timestamp(row.at),
    }));
}
