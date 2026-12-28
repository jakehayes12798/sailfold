import React, { useEffect, useRef, useState } from "react";
import { useAudioPlayer, useAudioPlayerStatus } from "expo-audio";
import { message, rows, type Gateway } from "./gateway";
import { field, parts, timestamp } from "@sailfold/shared/lensViews";
import { RecordPhotos, type PhotoTarget } from "./RecordPhotos";
import { Results } from "./Results";
import { Action, Label } from "./ui";
import { useScreenSession } from "./workspaceState";

export function RecordingPlayback({
  gateway,
  refreshToken,
}: {
  gateway: Gateway;
  refreshToken: number;
}) {
  const player = useAudioPlayer(null, {
    downloadFirst: false,
    keepAudioSessionActive: false,
  });
  const status = useAudioPlayerStatus(player);
  const { ready, revision } = useScreenSession();
  const current = useRef({ ready, revision });
  current.current = { ready, revision };
  const pending = useRef(false);
  const [selected, setSelected] = useState<string>();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [photos, setPhotos] = useState<PhotoTarget>();

  function stop() {
    player.pause();
    player.replace(null);
    setSelected(undefined);
  }

  useEffect(() => {
    stop();
    setError("");
    return () => {
      current.current = { ready: false, revision: -1 };
    };
  }, [gateway, ready, revision]);

  async function play(id: string) {
    if (!ready || pending.current) return;
    pending.current = true;
    setBusy(true);
    setError("");
    stop();
    try {
      const source = await gateway.recordingAudio(id);
      if (!current.current.ready || current.current.revision !== revision)
        return;
      player.replace(source);
      setSelected(id);
      player.play();
    } catch (reason) {
      if (current.current.ready && current.current.revision === revision)
        setError(message(reason));
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  return (
    <>
      {!!error && <Label kind="alert">{error}</Label>}
      {!!selected && !!status.error && (
        <Label kind="alert">
          Android couldn’t play this recording. Check your connection and
          recording access, then try Play again.
        </Label>
      )}
      <Results
        gateway={gateway}
        title="Saved call recordings"
        tool="list_call_recordings"
        retainOnRefresh={false}
        refreshToken={refreshToken}
        emptyMessage="There are no saved call recordings available to your account."
        limit={5}
        project={(data) =>
          rows(data).map((record) => {
            const id = field(record.Id);
            return {
              title: field(
                record.Counterparty,
                field(record.FileName, "Call recording"),
              ),
              detail: parts(
                record.Subject,
                timestamp(record.CalledAt ?? record.ImportedAt),
              ),
              action: id ? (
                <>
                  <Action
                    title={
                      selected === id && !status.error
                        ? "Stop playback"
                        : "Play recording"
                    }
                    disabled={busy}
                    onPress={() =>
                      selected === id && !status.error ? stop() : play(id)
                    }
                  />
                  {gateway.has("list_attachments") && (
                    <Action
                      title="Photos and videos"
                      accessibilityLabel={"Photos and videos for " + field(record.Counterparty, "call recording")}
                      onPress={() =>
                        setPhotos({
                          kind: "call_recording",
                          recordId: id,
                          title: field(record.Counterparty, field(record.FileName, "Call recording")),
                        })
                      }
                    />
                  )}
                </>
              ) : null,
            };
          })
        }
      />
      {!!photos && (
        <RecordPhotos key={photos.recordId} gateway={gateway} target={photos} close={() => setPhotos(undefined)} />
      )}
    </>
  );
}
