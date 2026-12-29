import React, { useEffect, useRef, useState } from "react";
import { recordingShares, type RecordingSnapshot } from "./recordingShares";
import { Action, Card, Label } from "./ui";
import { RecordingPlayback } from "./RecordingPlayback";
import { RecordingReview } from "./RecordingReview";
import type { Gateway } from "./gateway";
import { useScreenSession } from "./workspaceState";
import { message } from "./gateway";
import { safeErrorCode } from "./session";

/** Records which inbox step failed, with a safe code only, and returns the code to show. */
function diagnose(operation: "snapshot" | "save-discard" | "discard", error: unknown) {
  const code = safeErrorCode(error);
  console.warn("Sailfold audio inbox diagnostic", { operation, code });
  return code;
}

const status = {
  ready: "This audio share is available for review.",
  invalid:
    "This share didn’t include one supported audio file. Open Phone and share the recording again.",
  unavailable:
    "Android couldn’t open this temporary audio share. Open Phone and share it again.",
};

export function RecordingInbox({
  compact = false,
  gateway,
}: {
  compact?: boolean;
  gateway?: Gateway;
}) {
  const { ready, revision } = useScreenSession();
  const [features, setFeatures] = useState<{
    upload: boolean;
    playback: boolean;
    revision: number;
  }>();
  const uploadEnabled = features?.revision === revision && features.upload;
  const playbackEnabled = features?.revision === revision && features.playback;
  const [savedRevision, setSavedRevision] = useState(0);
  const [checkingUpload, setCheckingUpload] = useState(false);
  const [checkFailure, setCheckFailure] = useState("");
  const [notice, setNotice] = useState("");
  useEffect(() => {
    if (compact || !ready || !gateway || !recordingShares?.uploadSource) return;
    let current = true;
    setCheckingUpload(true);
    setCheckFailure("");
    void gateway
      .recordingFeatures()
      .then(
        (availability) => {
          if (current) setFeatures({ ...availability, revision });
        },
        (error) => {
          if (!current) return;
          setFeatures(undefined);
          setCheckFailure(message(error));
        },
      )
      .finally(() => {
        if (current) setCheckingUpload(false);
      });
    return () => {
      current = false;
    };
  }, [compact, gateway, ready, revision]);
  const [snapshot, setSnapshot] = useState<RecordingSnapshot>();
  const [failure, setFailure] = useState("");
  const failed = !!failure;
  const [discarding, setDiscarding] = useState(false);
  const pendingDiscard = useRef(false);
  const refresh = useRef<() => void>(() => {});

  useEffect(() => {
    if (!recordingShares) return;
    let sequence = 0;
    let active = true;

    function load() {
      if (!recordingShares) return;
      const request = ++sequence;
      void recordingShares.snapshot().then(
        (result) => {
          if (!active || sequence !== request) return;
          setFailure("");
          setSnapshot(result);
        },
        (error) => {
          if (!active || sequence !== request) return;
          setFailure(diagnose("snapshot", error));
          setSnapshot(undefined);
        },
      );
    }

    refresh.current = load;
    const subscription = recordingShares.subscribe(load);
    load();
    return () => {
      active = false;
      subscription.remove();
      refresh.current = () => {};
    };
  }, []);

  async function markSaved(id: string, text: string) {
    setNotice(text);
    setSavedRevision((value) => value + 1);
    try {
      await recordingShares?.discard(id);
      refresh.current();
    } catch (error) {
      setFailure(diagnose("save-discard", error));
    }
  }

  async function discard(id: string) {
    if (!recordingShares || pendingDiscard.current) return;
    pendingDiscard.current = true;
    setDiscarding(true);
    try {
      await recordingShares.discard(id);
      refresh.current();
    } catch (error) {
      setFailure(diagnose("discard", error));
    } finally {
      pendingDiscard.current = false;
      setDiscarding(false);
    }
  }

  if (!recordingShares)
    return compact ? null : (
      <Label>
        This build cannot receive Android audio shares. Install the current
        Sailfold app.
      </Label>
    );
  if (compact && !failed && !snapshot?.drafts.length) return null;

  return (
    <>
      <Card>
        <Label kind="heading">Call recording inbox</Label>
        {!!notice && <Label kind="status">{notice}</Label>}
        {failed && (
          <>
            <Label kind="alert">
              Sailfold couldn’t check or update the audio inbox. Try again,
              or reopen Sailfold before sharing from Phone again. (code {failure})
            </Label>
            <Action
              title="Refresh audio drafts"
              onPress={() => refresh.current()}
            />
          </>
        )}
        {!failed && !snapshot && (
          <Label kind="status">Checking Android audio shares…</Label>
        )}
        {snapshot?.drafts.length === 0 && (
          <Label kind="status">
            No audio drafts. Open Phone and choose Share on a recording.
          </Label>
        )}
        {snapshot?.full && (
          <Label kind="alert">
            The inbox is full. Discard a draft before sharing another recording.
          </Label>
        )}
        {snapshot?.drafts.map((draft, index) => (
          <React.Fragment key={draft.id}>
            <Label kind="subheading">Audio draft {index + 1}</Label>
            <Label kind={draft.state === "ready" ? "status" : "alert"}>
              {status[draft.state]}
            </Label>
            {!compact && gateway && uploadEnabled && draft.state === "ready" ? (
              <RecordingReview
                key={draft.id}
                id={draft.id}
                title={"Audio draft " + (index + 1)}
                gateway={gateway}
                saved={(text) => markSaved(draft.id, text)}
                discarding={discarding}
                discard={() => discard(draft.id)}
                // One at a time: only the first ready draft opens by itself.
                opensItself={draft.id === snapshot.drafts.find((other) => other.state === "ready")?.id}
              />
            ) : (
              <Action
                title="Discard draft"
                accessibilityLabel={"Discard audio draft " + (index + 1)}
                disabled={discarding}
                onPress={() => discard(draft.id)}
              />
            )}
          </React.Fragment>
        ))}
        {!compact && !!snapshot?.drafts.length && !uploadEnabled && (
          <Label>
            {checkingUpload
              ? "Checking recording upload access…"
              : checkFailure
                ? "Recording upload access could not be checked. " + checkFailure
                : "Recording upload is not available for this sign-in. Ask your home server operator to check the Gateway version and your native write access."}
          </Label>
        )}
        {!!snapshot?.drafts.length && (
          <Label>
            Local drafts are temporary. Phone keeps recordings according to its
            own retention settings.
          </Label>
        )}
      </Card>
      {!compact && gateway?.has("list_call_recordings") && playbackEnabled && (
        <RecordingPlayback gateway={gateway} refreshToken={savedRevision} />
      )}
    </>
  );
}
