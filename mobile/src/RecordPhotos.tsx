import React, { useEffect, useRef, useState } from "react";
import { Image, View } from "react-native";
import { message, type Gateway } from "./gateway";
import { photoPicker } from "./photoPicker";
import {
  cause,
  dataUri,
  isVideo,
  maxCaption,
  photoForm,
  photoList,
  photoReceipt,
  tooLarge,
  uploadMetadata,
  videoReceipt,
  type Photo,
  type PickedPhoto,
} from "./photos";
import { Action, DecisionModal, Field, Label } from "./ui";
import { VideoPlayer } from "./VideoPlayer";
import { useScreenSession } from "./workspaceState";

export type PhotoTarget = { kind: string; recordId: string; title: string };

type Pending = PickedPhoto & { key: number; caption: string; error: string };

/**
 * Attaches, shows, captions and removes the photos and videos of one pet, pet record, health record or call recording. Picked items stay listed until
 * the home server confirms each one, so a failed upload can be retried without picking again.
 */
export function RecordPhotos({
  gateway,
  target,
  close,
}: {
  gateway: Gateway;
  target: PhotoTarget;
  close: () => void;
}) {
  const { ready, revision } = useScreenSession();
  const alive = useRef(true);
  const busy = useRef(false);
  const keys = useRef(0);
  // Moves on each session change, so a picture still loading from before it is not shown.
  const session = useRef(0);
  const [working, setWorking] = useState(false);
  // The write or upload in progress, so only the button that started it shows that it is working.
  const [doing, setDoing] = useState("");
  const [refresh, setRefresh] = useState(0);
  const [photos, setPhotos] = useState<Photo[]>();
  const [listError, setListError] = useState("");
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");
  const [pending, setPending] = useState<Pending[]>([]);
  const [shown, setShown] = useState<{
    id: string;
    uri?: string;
    video?: { uri: string; headers: Record<string, string> };
  }>();
  const [editing, setEditing] = useState<{ id: string; caption: string }>();
  const [removing, setRemoving] = useState<string>();
  const canAdd = gateway.has("set_attachment_caption");
  const canRemove = gateway.has("remove_attachment");

  useEffect(
    () => () => {
      alive.current = false;
    },
    [],
  );

  // Leaving the screen or a changed session drops what was loaded, as access may have changed since.
  useEffect(() => {
    session.current++;
    setPhotos(undefined);
    setShown(undefined);
  }, [ready, revision]);

  useEffect(() => {
    if (!ready) return;
    let current = true;
    setListError("");
    gateway
      .call("list_attachments", { recordId: target.recordId })
      .then((data) => {
        // The profile photo has its own place above the record.
        if (current)
          setPhotos(photoList(data).filter((photo) => photo.kind !== "profile"));
      })
      .catch((reason) => {
        if (!current) return;
        setPhotos(undefined);
        setShown(undefined);
        setListError(message(reason));
      });
    return () => {
      current = false;
    };
  }, [gateway, ready, revision, refresh]);

  async function run(work: () => Promise<void>) {
    if (busy.current) return;
    busy.current = true;
    setWorking(true);
    setError("");
    setNotice("");
    try {
      await work();
    } catch (reason) {
      if (alive.current) setError(cause(reason));
    } finally {
      busy.current = false;
      if (alive.current) {
        setWorking(false);
        setDoing("");
      }
    }
  }

  // The picker sends the app to the background, so its result is kept whatever the session check is doing by
  // then. Nothing is sent until the member presses Attach.
  const pick = () =>
    run(async () => {
      const picked = await photoPicker!.pick();
      if (!alive.current || !picked.length) return;
      setPending((before) => [
        ...before,
        ...picked
          .filter((photo) => !before.some((item) => item.uri === photo.uri))
          .map((photo) => ({
            ...photo,
            key: ++keys.current,
            caption: "",
            error: "",
          })),
      ]);
    });

  const change = (key: number, next: Partial<Pending>) =>
    setPending((items) =>
      items.map((item) => (item.key === key ? { ...item, ...next } : item)),
    );
  const drop = (key: number) =>
    setPending((items) => items.filter((item) => item.key !== key));

  const attach = () =>
    run(async () => {
      setDoing("attach");
      let added = 0;
      let existing = 0;
      for (const item of pending) {
        if (!alive.current || gateway.closed) return;
        change(item.key, { error: "" });
        try {
          const video = isVideo(item.type);
          const refusal = tooLarge(item);
          if (refusal) throw new Error(refusal);
          // A video is streamed from the phone; a photo is small enough to read first.
          const receipt = video
            ? videoReceipt(
                await photoPicker!.upload(
                  item.uri,
                  await gateway.videoUploadTarget(),
                  uploadMetadata(target, item.caption),
                ),
              )
            : photoReceipt(
                await gateway.uploadPhoto(
                  photoForm(
                    item,
                    await photoPicker!.read(item.uri),
                    target,
                    item.caption,
                  ),
                ),
              );
          if (receipt.alreadyAttached) existing++;
          else added++;
          if (alive.current) drop(item.key);
        } catch (reason) {
          if (alive.current) change(item.key, { error: cause(reason) });
        }
      }
      if (!alive.current) return;
      setNotice(
        [
          added ? "Attached " + added + "." : "",
          existing ? existing + " already on this record." : "",
        ]
          .filter(Boolean)
          .join(" "),
      );
      setRefresh((value) => value + 1);
    });

  const view = ({ id, video }: Photo) =>
    run(async () => {
      setShown(undefined);
      const started = session.current;
      const next = video
        ? { id, video: await gateway.attachmentVideo(id) }
        : { id, uri: dataUri(await gateway.photoContent(id)) };
      if (alive.current && session.current === started) setShown(next);
    });

  // Reloads after a write even when it failed, because a timed-out write may still have happened.
  const write = (tool: string, args: Record<string, string>) =>
    run(async () => {
      setDoing(tool + args.attachmentId);
      try {
        await gateway.call(tool, args);
        if (!alive.current) return;
        setEditing(undefined);
        setRemoving(undefined);
      } finally {
        if (alive.current) setRefresh((value) => value + 1);
      }
    });

  return (
    <DecisionModal
      title={"Photos and videos · " + target.title}
      busy={working}
      dismiss={close}
    >
      {!!listError && (
        <>
          <Label kind="alert">Photos and videos couldn’t load. {listError}</Label>
          <Action
            title="Try again"
            onPress={() => setRefresh((value) => value + 1)}
          />
        </>
      )}
      {!photos && !listError && <Label kind="status">Loading photos and videos…</Label>}
      {photos && !photos.length && <Label>No photos or videos attached yet.</Label>}
      {photos?.map((photo) => {
        const name = photo.caption || photo.fileName;
        return (
          <View key={photo.id} style={{ gap: 4 }}>
            <Label kind="subheading">{name}</Label>
            {shown?.id === photo.id && shown.video && (
              <VideoPlayer source={shown.video} label={"Video: " + name} />
            )}
            {shown?.id === photo.id && shown.uri && (
              <Image
                source={{ uri: shown.uri }}
                accessibilityLabel={"Photo: " + name}
                resizeMode="contain"
                resizeMethod="resize"
                style={{ width: "100%", height: 320 }}
                onError={() =>
                  setError(
                    "This phone cannot display " +
                      photo.fileName +
                      ". It stays attached; open it on another device.",
                  )
                }
              />
            )}
            <Action
              title={shown?.id === photo.id ? "Hide" : "View"}
              accessibilityLabel={
                (shown?.id === photo.id ? "Hide " : "View ") + name
              }
              disabled={working}
              onPress={() =>
                shown?.id === photo.id ? setShown(undefined) : view(photo)
              }
            />
            {editing?.id === photo.id ? (
              <>
                <Field
                  label={"Caption for " + photo.fileName}
                  value={editing.caption}
                  maxLength={maxCaption}
                  editable={!working}
                  onChangeText={(caption) =>
                    setEditing({ id: photo.id, caption })
                  }
                />
                <Action
                  title="Save caption"
                  disabled={working}
                  busy={working && doing === "set_attachment_caption" + photo.id && "Saving caption…"}
                  onPress={() =>
                    write("set_attachment_caption", {
                      attachmentId: photo.id,
                      caption: editing.caption.trim(),
                    })
                  }
                />
              </>
            ) : (
              canAdd && (
                <Action
                  title="Edit caption"
                  accessibilityLabel={"Edit caption of " + name}
                  disabled={working}
                  onPress={() =>
                    setEditing({ id: photo.id, caption: photo.caption })
                  }
                />
              )
            )}
            {removing === photo.id ? (
              <>
                <Label>
                  This removes Sailfold’s copy. The{" "}
                  {photo.video ? "video" : "photo"} in your own library is not
                  touched.
                </Label>
                <Action
                  title="Confirm remove"
                  destructive
                  disabled={working}
                  busy={working && doing === "remove_attachment" + photo.id && "Removing…"}
                  onPress={() =>
                    write("remove_attachment", { attachmentId: photo.id })
                  }
                />
                <Action
                  title={photo.video ? "Keep video" : "Keep photo"}
                  disabled={working}
                  onPress={() => setRemoving(undefined)}
                />
              </>
            ) : (
              canRemove && (
                <Action
                  title="Remove"
                  accessibilityLabel={"Remove " + name}
                  disabled={working}
                  onPress={() => setRemoving(photo.id)}
                />
              )
            )}
          </View>
        );
      })}

      {pending.map((item) => (
        <View key={item.key} style={{ gap: 4 }}>
          <Field
            label={"Caption for " + item.name + " (optional)"}
            value={item.caption}
            maxLength={maxCaption}
            editable={!working}
            onChangeText={(caption) => change(item.key, { caption })}
          />
          {!!item.error && <Label kind="alert">{item.error}</Label>}
          <Action
            title="Don’t attach"
            accessibilityLabel={"Don’t attach " + item.name}
            disabled={working}
            onPress={() => drop(item.key)}
          />
        </View>
      ))}
      {!!error && <Label kind="alert">{error}</Label>}
      {!!notice && <Label kind="status">{notice}</Label>}
      {working && <Label kind="status">Working…</Label>}
      {working && pending.some((item) => isVideo(item.type)) && (
        <Label>Keep Sailfold open while a video uploads.</Label>
      )}
      {!!pending.length && (
        <Action
          title={
            pending.some((item) => item.error)
              ? "Retry upload"
              : "Attach " +
                pending.length +
                (pending.some((item) => isVideo(item.type))
                  ? pending.every((item) => isVideo(item.type))
                    ? " video"
                    : " item"
                  : " photo") +
                (pending.length === 1 ? "" : "s")
          }
          primary
          disabled={working || !ready}
          busy={working && doing === "attach" && "Uploading…"}
          onPress={attach}
        />
      )}
      {canAdd &&
        (photoPicker ? (
          <Action
            title="Choose photos or videos"
            secondary
            disabled={working}
            onPress={pick}
          />
        ) : (
          <Label>
            This build cannot pick photos. Install the current Android app to add
            them.
          </Label>
        ))}
      <Action title="Close" disabled={working} onPress={close} />
    </DecisionModal>
  );
}
