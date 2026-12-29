import { GatewayError, message, object, problemText, rows } from "./gateway";

export const maxPhotoBytes = 50 * 1024 * 1024;
export const maxVideoBytes = 500 * 1024 * 1024;
export const maxCaption = 500;

export const isVideo = (type: string) => type.startsWith("video/");

/** One item the photo picker returned. The size is null when Android does not report it. */
export type PickedPhoto = {
  uri: string;
  name: string;
  type: string;
  size: number | null;
};

export type Photo = {
  id: string;
  kind: string;
  fileName: string;
  caption: string;
  video: boolean;
};

/** Reads the reply of `list_attachments`. */
export function photoList(value: unknown): Photo[] {
  return rows(value).map((row) => {
    if (typeof row.id !== "string" || typeof row.fileName !== "string")
      throw new GatewayError(
        "The home server returned a photo list this app cannot read. Update the app and the home server, then open the photos again.",
      );
    return {
      id: row.id,
      kind: typeof row.kind === "string" ? row.kind : "",
      fileName: row.fileName,
      caption: typeof row.caption === "string" ? row.caption : "",
      video: typeof row.contentType === "string" && isVideo(row.contentType),
    };
  });
}

/** Builds the upload of one picked photo, keeping its bytes exactly as the picker gave them. */
export function photoForm(
  photo: PickedPhoto,
  bytes: Uint8Array<ArrayBuffer>,
  target: { kind: string; recordId: string },
  caption: string,
) {
  if (!bytes.byteLength)
    throw new GatewayError(
      photo.name + " is empty. Choose the photo again in the photo picker.",
    );
  const body = new FormData();
  // React Native cannot build a Blob from bytes. expo/fetch sends this shape instead.
  body.append("file", {
    name: photo.name,
    type: photo.type,
    bytes: async () => bytes,
  } as unknown as Blob);
  body.append("metadata", uploadMetadata(target, caption));
  return body;
}

/** What an upload is attached to, as the server reads it. */
export function uploadMetadata(
  target: { kind: string; recordId: string },
  caption: string,
) {
  return JSON.stringify({
    kind: target.kind,
    recordId: target.recordId,
    caption: caption.trim() || null,
  });
}

/** Reads the server's reply to a video upload, which the phone sends outside the shared client. */
export function videoReceipt({ status, body }: { status: number; body: string }) {
  let reply: unknown;
  try {
    reply = JSON.parse(body);
  } catch {
    reply = undefined;
  }
  if (status !== 200) {
    throw new GatewayError(
      problemText(reply) ||
        "The home server refused the video (HTTP " +
          status +
          "). Check the connection and your sign-in, then retry.",
    );
  }
  return photoReceipt(reply);
}

/** Confirms the server attached the photo, and says whether it was already there. */
export function photoReceipt(value: unknown) {
  const receipt = object(value);
  if (
    typeof object(receipt.attachment).id !== "string" ||
    typeof receipt.alreadyAttached !== "boolean"
  )
    throw new GatewayError(
      "The home server did not confirm the photo. Check the photos on this record before retrying.",
    );
  return { alreadyAttached: receipt.alreadyAttached };
}

/** An image source held only in memory. */
export function dataUri({ type, bytes }: { type: string; bytes: Uint8Array }) {
  if (!type.startsWith("image/"))
    throw new GatewayError(
      "The home server did not return an image. Close the photos, open them again and retry.",
    );
  let binary = "";
  for (let at = 0; at < bytes.length; at += 0x8000)
    binary += String.fromCharCode(...bytes.subarray(at, at + 0x8000));
  return "data:" + type + ";base64," + btoa(binary);
}

/** Why an action failed. Errors from the picker are not gateway errors, and their text names what Android refused. */
export const cause = (reason: unknown) =>
  reason instanceof Error && reason.message ? reason.message : message(reason);

/** Why a picked photo or video is over its upload limit, or undefined when it may be sent. An unreported size is left to the server. */
export function tooLarge({ type, size }: PickedPhoto) {
  const video = isVideo(type);
  if (size === null || size <= (video ? maxVideoBytes : maxPhotoBytes)) return undefined;
  return video
    ? "This video exceeds the 500 MB upload limit. Trim it or choose a smaller copy."
    : "This photo exceeds the 50 MB upload limit. Choose a smaller copy.";
}
