import { requireOptionalNativeModule } from "expo";

export type RecordingDraft = {
  id: string;
  state: "ready" | "invalid" | "unavailable";
};

export type RecordingSnapshot = { drafts: RecordingDraft[]; full: boolean };

export type RecordingUploadSource = { uri: string; name: string; type: string };

type NativeRecordingShares = {
  getRecordingUploadSource?: (id: string) => Promise<RecordingUploadSource>;
  getRecordingShares?: () => Promise<RecordingSnapshot>;
  discardRecordingShare?: (id: string) => Promise<void>;
  addListener?: (
    event: "recordingSharesChanged",
    handler: () => void,
  ) => { remove: () => void };
};

const native = requireOptionalNativeModule<NativeRecordingShares>(
  "SailfoldCapabilities",
);

export const recordingShares =
  native?.getRecordingShares &&
  native.discardRecordingShare &&
  native.addListener
    ? {
        snapshot: () => native.getRecordingShares!(),
        uploadSource: native.getRecordingUploadSource
          ? (id: string) => native.getRecordingUploadSource!(id)
          : undefined,
        discard: (id: string) => native.discardRecordingShare!(id),
        // Drafts live as long as the app process, so they must go when their member does.
        clear: async () => {
          const { drafts } = await native.getRecordingShares!();
          for (const draft of drafts) await native.discardRecordingShare!(draft.id);
        },
        subscribe: (handler: () => void) =>
          native.addListener!("recordingSharesChanged", handler),
      }
    : undefined;
