import React, { useEffect, useRef, useState } from "react";
import { Action, DecisionModal, Field, Label, Waiting } from "./ui";
import { GatewayError, message, type Gateway } from "./gateway";
import { recordingShares } from "./recordingShares";
import {
  recordingForm,
  recordingPreview,
  recordingReceipt,
} from "./recordingReviewData";
import { useOpenUntilDismissed, useScreenSession } from "./workspaceState";

export function RecordingReview({
  id,
  title,
  gateway,
  saved,
  discarding,
  discard,
  opensItself,
}: {
  id: string;
  title: string;
  gateway: Gateway;
  saved: (notice: string) => Promise<void>;
  discarding: boolean;
  discard: () => void;
  opensItself: boolean;
}) {
  const { ready, revision } = useScreenSession();
  const current = useRef({ ready, revision });
  current.current = { ready, revision };
  const [subject, setSubject] = useState("");
  const [counterparty, setCounterparty] = useState("");
  const [preview, setPreview] = useState<ReturnType<typeof recordingPreview>>();
  const [operation, setOperation] = useState<"review" | "confirm" | "cancel">();
  const [error, setError] = useState("");
  const pending = useRef(false);
  const [open, dismiss, reopen, closed] = useOpenUntilDismissed("recording:" + id, opensItself);

  useEffect(() => {
    setPreview(undefined);
    setError("");
  }, [gateway, revision]);

  useEffect(
    () => () => {
      current.current = { ready: false, revision: -1 };
    },
    [],
  );

  async function run(next: NonNullable<typeof operation>) {
    if (!ready || pending.current) return;
    pending.current = true;
    setOperation(next);
    setError("");
    const sameView = () =>
      current.current.ready && current.current.revision === revision;
    try {
      if (next === "review") {
        const source = await recordingShares?.uploadSource?.(id);
        if (!source)
          throw new GatewayError(
            "This build cannot read the shared audio. Install the current Android app and share it again.",
          );
        const body = await recordingForm(source, subject, counterparty);
        if (!sameView()) return;
        const draft = recordingPreview(await gateway.previewRecording(body));
        if (sameView()) setPreview(draft);
      } else if (preview) {
        if (next === "cancel") {
          await gateway.discardRecording(preview.id);
          if (sameView()) setPreview(undefined);
        } else {
          if (Date.parse(preview.expiresAt) <= Date.now()) {
            setPreview(undefined);
            throw new GatewayError(
              "The review expired. Send the same local draft for a new review.",
            );
          }
          const result = recordingReceipt(
            await gateway.confirmRecording(preview.id),
            preview.subjectId,
          );
          if (sameView()) {
            setPreview(undefined);
            await saved(
              result.duplicate
                ? "This recording is already saved."
                : "Recording saved.",
            );
          }
        }
      }
    } catch (reason) {
      if (sameView())
        setError(
          message(reason) +
            (next === "confirm"
              ? " If the review is gone, start a new review from the same draft; an identical recording is saved once."
              : ""),
        );
    } finally {
      pending.current = false;
      setOperation(undefined);
    }
  }

  if (!open) return <Waiting title={title} review={reopen} takeFocus={closed} />;
  const content = preview ? (
    <>
      <Label>
        {preview.fileName} for {preview.subject}
      </Label>
      {!!preview.counterparty && (
        <Label>Other party {preview.counterparty}</Label>
      )}
      <Label>{preview.consentReminder}</Label>
      {!!error && <Label kind="alert">{error}</Label>}
      <Action
        title="Confirm and save recording"
        primary
        disabled={!!operation}
        busy={operation === "confirm" && "Saving…"}
        onPress={() => run("confirm")}
      />
      <Action
        title="Cancel review"
        disabled={!!operation}
        busy={operation === "cancel" && "Cancelling…"}
        onPress={() => run("cancel")}
      />
      <Action title="Not now" disabled={!!operation} onPress={dismiss} />
    </>
  ) : (
    <>
      <Field
        label="Person or pet (blank for me)"
        value={subject}
        maxLength={200}
        editable={!operation}
        onChangeText={setSubject}
      />
      <Field
        label="Other party (optional)"
        value={counterparty}
        maxLength={200}
        editable={!operation}
        onChangeText={setCounterparty}
      />
      <Label>
        The home server checks the file and destination for review. Sailfold
        saves the recording after you confirm.
      </Label>
      {!!error && <Label kind="alert">{error}</Label>}
      <Action
        title="Review on home server"
        disabled={!!operation}
        busy={operation === "review" && "Checking…"}
        onPress={() => run("review")}
      />
      <Action
        title="Discard draft"
        accessibilityLabel={"Discard " + title.toLowerCase()}
        disabled={!!operation || discarding}
        onPress={() => {
          dismiss();
          discard();
        }}
      />
      <Action title="Not now" disabled={!!operation} onPress={dismiss} />
    </>
  );
  return (
    <DecisionModal
      title={preview ? "Confirm recording destination" : "Review " + title.toLowerCase()}
      busy={!!operation}
      dismiss={dismiss}
    >
      {content}
    </DecisionModal>
  );
}
