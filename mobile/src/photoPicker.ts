import { requireOptionalNativeModule } from "expo";
import type { PickedPhoto } from "./photos";

type NativePhotos = {
  pickPhotos?: (photosOnly: boolean) => Promise<PickedPhoto[]>;
  readPickedPhoto?: (uri: string) => Promise<Uint8Array<ArrayBuffer>>;
  uploadPickedVideo?: (
    uri: string,
    url: string,
    headers: Record<string, string>,
    metadata: string,
  ) => Promise<{ status: number; body: string }>;
};

const native = requireOptionalNativeModule<NativePhotos>(
  "SailfoldCapabilities",
);

/** The phone's photo picker; undefined where this build has none. */
export const photoPicker =
  native?.pickPhotos && native.readPickedPhoto && native.uploadPickedVideo
    ? {
        pick: (photosOnly = false) => native.pickPhotos!(photosOnly),
        read: (uri: string) => native.readPickedPhoto!(uri),
        /** Streams a picked video from the phone to the home server. */
        upload: (
          uri: string,
          to: { url: string; headers: Record<string, string> },
          metadata: string,
        ) => native.uploadPickedVideo!(uri, to.url, to.headers, metadata),
      }
    : undefined;
