import { File } from "expo-file-system";
import { GatewayError, object } from "./gateway";
import type { RecordingUploadSource } from "./recordingShares";

const maxBytes = 50 * 1024 * 1024;
const uuid = /^[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}$/i;

export async function recordingForm(
  source: RecordingUploadSource,
  subject: string,
  counterparty: string,
) {
  if (
    !source.uri.startsWith("content://") ||
    !source.name ||
    /[\\/\u0000-\u001f]/.test(source.name)
  )
    throw new GatewayError(
      "Android returned an invalid audio share. Share the original recording again from Phone.",
    );

  const reader = new File(source.uri).stream().getReader();
  const parts: Uint8Array<ArrayBuffer>[] = [];
  let bytes = 0;
  try {
    while (true) {
      const chunk = await reader.read();
      if (chunk.done) break;
      bytes += chunk.value.byteLength;
      if (bytes > maxBytes) {
        await reader.cancel();
        throw new GatewayError(
          "This audio share exceeds the 50 MB recording limit. Share a smaller recording.",
        );
      }
      parts.push(chunk.value);
    }
  } finally {
    await reader.cancel().catch(() => {});
    reader.releaseLock();
  }
  if (!bytes)
    throw new GatewayError(
      "The audio share is empty. Share a recording that plays in Phone.",
    );

  const audio = new Uint8Array(bytes);
  let offset = 0;
  for (const part of parts) {
    audio.set(part, offset);
    offset += part.byteLength;
  }

  const body = new FormData();
  // React Native cannot build a Blob from bytes. expo/fetch sends this shape instead.
  body.append("file", {
    name: source.name,
    type: source.type,
    bytes: async () => audio,
  } as unknown as Blob);
  body.append(
    "metadata",
    JSON.stringify({
      subject: subject.trim(),
      counterparty: counterparty.trim(),
    }),
  );
  return body;
}

export function recordingPreview(value: unknown) {
  const draft = object(value);
  if (
    typeof draft.draftId !== "string" ||
    !uuid.test(draft.draftId) ||
    typeof draft.subjectId !== "string" ||
    !uuid.test(draft.subjectId) ||
    typeof draft.subject !== "string" ||
    !draft.subject ||
    typeof draft.fileName !== "string" ||
    !draft.fileName ||
    typeof draft.consentReminder !== "string" ||
    typeof draft.expiresAt !== "string" ||
    !(Date.parse(draft.expiresAt) > Date.now())
  )
    throw new GatewayError(
      "The Gateway did not return a valid current recording review. Start the review again.",
    );
  return {
    id: draft.draftId,
    subjectId: draft.subjectId,
    subject: draft.subject,
    fileName: draft.fileName,
    consentReminder: draft.consentReminder,
    expiresAt: draft.expiresAt,
    counterparty:
      typeof draft.counterparty === "string" ? draft.counterparty : "",
  };
}

export function recordingReceipt(value: unknown, subjectId: string) {
  const receipt = object(value);
  const stored = object(receipt.recording);
  if (
    stored.subjectId !== subjectId ||
    typeof stored.id !== "string" ||
    !uuid.test(stored.id) ||
    typeof receipt.alreadyImported !== "boolean"
  )
    throw new GatewayError(
      "The home server did not confirm a recording for this destination. Reopen the review and check the saved recordings before retrying.",
    );
  return { id: stored.id, duplicate: receipt.alreadyImported };
}
