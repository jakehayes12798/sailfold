import { uploadReceipt } from "@sailfold/shared/photos";
import { GatewayError, problemText } from "./gateway";

export {
  isVideoType as isVideo,
  maxCaption,
  maxPhotoBytes,
  maxVideoBytes,
  photoList,
  type Photo,
  uploadReceipt as photoReceipt,
} from "@sailfold/shared/photos";

/** One item the photo picker returned. The size is null when Android does not report it. */
export type PickedPhoto = {
  uri: string;
  name: string;
  type: string;
  size: number | null;
};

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
  return uploadReceipt(reply);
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
