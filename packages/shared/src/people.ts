import { field, parts } from "./lensViews.ts";
import { object, rows, GatewayError } from "./client.ts";

/** One person the member may see, as far as their profile photo goes. */
export type PhotoPerson = {
  id: string;
  name: string;
  relationship: string;
  /** True for the member and a child they are guardian of. The Gateway checks every change whatever this says. */
  canManage: boolean;
};

/** Reads the reply of `list_health_people`. */
export function photoPeople(data: unknown): PhotoPerson[] {
  return rows(object(data).people).map((row) => {
    if (typeof row.id !== "string" || !row.id)
      throw new GatewayError(
        "The home server listed a person without an id, so their photo cannot be shown. Update the home server, then reload.",
      );
    return {
      id: row.id,
      name: field(row.name, "Member"),
      relationship: parts(row.relationship),
      canManage: row.canManage === true,
    };
  });
}
