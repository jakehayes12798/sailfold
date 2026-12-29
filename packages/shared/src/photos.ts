// Photo and video rules both apps apply. The Gateway reads the content and enforces its own limits whatever these say.
import { GatewayError } from "./errors.ts";
import { isUuid, object, rows } from "./validation.ts";

/** The largest photo the Gateway accepts. */
export const maxPhotoBytes = 50 * 1024 * 1024;
/** The largest video the Gateway accepts. */
export const maxVideoBytes = 500 * 1024 * 1024;
export const maxCaption = 500;

export const isVideoType = (contentType: string) => contentType.startsWith("video/");

export type Photo = {
  id: string;
  kind: string;
  recordId: string;
  fileName: string;
  contentType: string;
  caption: string;
  addedAt: string;
  video: boolean;
};

const text = (value: unknown) => (typeof value === "string" ? value.trim() : "");

/** Reads the reply of `list_attachments`. */
export function photoList(value: unknown): Photo[] {
  return rows(value).map((row) => {
    const id = text(row.id);
    if (!isUuid(id))
      throw new GatewayError(
        "The home server listed a photo without an id, so the photos cannot be shown. Reload; if it repeats, update the app and the home server.",
      );
    const contentType = text(row.contentType);
    const video = isVideoType(contentType);
    return {
      id,
      kind: text(row.kind),
      recordId: text(row.recordId),
      fileName: text(row.fileName) || (video ? "Video" : "Photo"),
      contentType,
      caption: text(row.caption),
      addedAt: text(row.addedAt),
      video,
    };
  });
}

/** Confirms the server attached an uploaded photo or video, and says whether it was already there. */
export function uploadReceipt(value: unknown) {
  const receipt = object(value);
  if (typeof object(receipt.attachment).id !== "string" || typeof receipt.alreadyAttached !== "boolean")
    throw new GatewayError(
      "The home server did not confirm the upload. Check the photos on this record before retrying.",
    );
  return { alreadyAttached: receipt.alreadyAttached };
}
