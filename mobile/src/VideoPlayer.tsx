import React from "react";
import { useEvent } from "expo";
import { useVideoPlayer, VideoView } from "expo-video";
import { Label } from "./ui";

/** Plays one attached video with the system controls, streaming it with the signed-in headers. Nothing is cached. */
export function VideoPlayer({
  source,
  label,
}: {
  source: { uri: string; headers: Record<string, string> };
  label: string;
}) {
  const player = useVideoPlayer(source, (created) => created.play());
  const { status } = useEvent(player, "statusChange", {
    status: player.status,
  });
  return (
    <>
      <VideoView
        player={player}
        nativeControls
        surfaceType="textureView"
        contentFit="contain"
        accessibilityLabel={label}
        style={{ width: "100%", height: 320 }}
      />
      {status === "error" && (
        <Label kind="alert">
          Android couldn’t play this video. Check your connection and access,
          then press View again. If it still fails, open it on another device.
        </Label>
      )}
    </>
  );
}
