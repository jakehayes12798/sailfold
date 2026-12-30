import React, { useEffect, useRef, useState } from "react";
import { Image, Text, View } from "react-native";
import type { Gateway } from "./gateway";
import { photoPicker } from "./photoPicker";
import {
  cause,
  dataUri,
  isVideo,
  photoForm,
  photoList,
  photoReceipt,
  tooLarge,
  type PickedPhoto,
} from "./photos";
import { Action, Label, usePalette } from "./ui";
import { useScreenSession } from "./workspaceState";

/** The profile photo of one pet, or nothing when it has none. The image is held only in memory. */
export async function loadProfilePhoto(gateway: Gateway, subjectId: string) {
  const found = photoList(
    await gateway.call("list_attachments", { subjectId }),
  ).find((photo) => photo.kind === "profile");
  return found
    ? { id: found.id, uri: dataUri(await gateway.photoContent(found.id)) }
    : undefined;
}

const size = 128;

/**
 * Shows, sets, replaces and removes the profile photo of a pet or person. A refused replacement keeps the previous photo.
 * `name` says whose photo it is where a screen shows more than one; `canManage` is false when the member may only look.
 * A new `refreshToken` loads the photo again and keeps a picked photo that is not saved yet.
 */
export function ProfilePhoto({
  gateway,
  subjectId,
  name,
  canManage = true,
  refreshToken = 0,
}: {
  gateway: Gateway;
  subjectId: string;
  name?: string;
  canManage?: boolean;
  refreshToken?: number;
}) {
  const c = usePalette();
  const { ready, revision } = useScreenSession();
  const alive = useRef(true);
  const busy = useRef(false);
  const [working, setWorking] = useState(false);
  // Which button started the work, so only it shows that it is working.
  const [doing, setDoing] = useState<"pick" | "save" | "remove">();
  const [refresh, setRefresh] = useState(0);
  const [photo, setPhoto] = useState<{ id: string; uri: string }>();
  const [status, setStatus] = useState("Loading photo…");
  const [error, setError] = useState("");
  // Apart from `error`, so the reload after a refused write does not wipe why it was refused.
  const [loadError, setLoadError] = useState("");
  const [chosen, setChosen] = useState<PickedPhoto>();
  const [removing, setRemoving] = useState(false);
  const canChange = canManage && gateway.has("set_attachment_caption");
  const of = name ? " of " + name : "";

  useEffect(
    () => () => {
      alive.current = false;
    },
    [],
  );

  // Leaving the screen or a changed session drops the photo, as access may have changed since.
  useEffect(() => {
    setPhoto(undefined);
    setStatus("Loading photo…");
  }, [ready, revision]);

  useEffect(() => {
    if (!ready) return;
    let current = true;
    loadProfilePhoto(gateway, subjectId)
      .then((found) => {
        if (!current) return;
        setPhoto(found);
        setStatus("No profile photo");
        setLoadError("");
      })
      .catch((reason) => {
        if (!current) return;
        setPhoto(undefined);
        setStatus("Photo unavailable");
        setLoadError("The profile photo could not load. " + cause(reason));
      });
    return () => {
      current = false;
    };
  }, [gateway, subjectId, ready, revision, refresh, refreshToken]);

  // Reloads after a write even when it failed, because a timed-out write may still have happened.
  async function run(work: () => Promise<void>, reload = true) {
    if (busy.current) return;
    busy.current = true;
    setWorking(true);
    setError("");
    try {
      await work();
    } catch (reason) {
      if (alive.current) setError(cause(reason));
    } finally {
      busy.current = false;
      if (alive.current) {
        setWorking(false);
        if (reload) setRefresh((value) => value + 1);
      }
    }
  }

  const pick = () =>
    run(async () => {
      setDoing("pick");
      const picked = await photoPicker!.pick(true);
      if (!alive.current || !picked.length) return;
      if (picked.length > 1)
        throw new Error("A profile has one photo. Choose just one and retry.");
      if (isVideo(picked[0]!.type))
        throw new Error("A profile takes a photo, not a video. Choose a photo.");
      setChosen(picked[0]);
    }, false);

  const save = () =>
    run(async () => {
      if (!chosen) return;
      setDoing("save");
      const refusal = tooLarge(chosen);
      if (refusal) throw new Error(refusal);
      const bytes = await photoPicker!.read(chosen.uri);
      photoReceipt(
        await gateway.uploadPhoto(
          photoForm(chosen, bytes, { kind: "profile", recordId: subjectId }, ""),
        ),
      );
      if (alive.current) setChosen(undefined);
    });

  const remove = () =>
    run(async () => {
      setDoing("remove");
      await gateway.call("remove_attachment", { attachmentId: photo!.id });
      if (alive.current) setRemoving(false);
    });

  return (
    <View style={{ gap: 8, alignItems: "flex-start" }}>
      {photo ? (
        <Image
          source={{ uri: photo.uri }}
          accessibilityLabel={"Profile photo" + of}
          resizeMode="cover"
          resizeMethod="resize"
          style={{ width: size, height: size, borderRadius: size / 2 }}
          onError={() => {
            setPhoto(undefined);
            setStatus("Photo unavailable");
          }}
        />
      ) : (
        <View
          style={{
            width: size,
            height: size,
            borderRadius: size / 2,
            backgroundColor: c.accentSoft,
            alignItems: "center",
            justifyContent: "center",
          }}
        >
          <Text style={{ fontFamily: "Instrument Sans", color: c.accent, textAlign: "center" }}>
            {status}
          </Text>
        </View>
      )}
      {!!loadError && <Label kind="alert">{loadError}</Label>}
      {!!error && <Label kind="alert">{error}</Label>}
      {working && <Label kind="status">Working…</Label>}
      {!!chosen && (
        <>
          <Label>{chosen.name}</Label>
          <Action
            title="Save profile photo"
            primary
            disabled={working || !ready}
            busy={working && doing === "save" && "Saving photo…"}
            onPress={save}
          />
          <Action
            title="Don’t use it"
            disabled={working}
            onPress={() => setChosen(undefined)}
          />
        </>
      )}
      {canChange && !!photoPicker && !chosen && (
        <Action
          title={photo ? "Replace profile photo" : "Set profile photo"}
          accessibilityLabel={(photo ? "Replace" : "Set") + " profile photo" + of}
          secondary
          disabled={working}
          busy={working && doing === "pick" && "Choosing photo…"}
          onPress={pick}
        />
      )}
      {canManage && !!photo && gateway.has("remove_attachment") && !removing && (
        <Action
          title="Remove profile photo"
          accessibilityLabel={"Remove profile photo" + of}
          disabled={working}
          onPress={() => setRemoving(true)}
        />
      )}
      {removing && !!photo && (
        <>
          <Label>
            This removes Sailfold’s copy. The photo in your own library is not
            touched.
          </Label>
          <Action
            title="Confirm remove"
            destructive
            disabled={working}
            busy={working && doing === "remove" && "Removing…"}
            onPress={remove}
          />
          <Action
            title="Keep photo"
            disabled={working}
            onPress={() => setRemoving(false)}
          />
        </>
      )}
    </View>
  );
}
