import React, { useRef, useState } from "react";
import { Results } from "./Results";
import { message } from "./gateway";
import { parts } from "@sailfold/shared/lensViews";
import { careEvents } from "@sailfold/shared/activity";
import { Action, Label } from "./ui";
import { useScreenSession } from "./workspaceState";
import type { Screen } from "./Workspace";
import { ActivityPreferences } from "./ActivityPreferences";
import { PushCard } from "./PushCard";
import type { ActivityEvent } from "./notificationRoute";

/** The care activity feed, or the single reminder a notification pointed at. */
export function CareActivity({
  gateway,
  open,
  event,
}: Screen & { event?: ActivityEvent }) {
  const [unread, setUnread] = useState(false);
  const [refresh, setRefresh] = useState(0);
  const [busy, setBusy] = useState(false);
  // The write in progress, so only the button that started it shows that it is working.
  const [writing, setWriting] = useState("");
  const [failure, setFailure] = useState("");
  const pending = useRef(false);
  const { ready } = useScreenSession();
  const canMark = gateway.has("mark_activity_event_read");
  const canSnooze = gateway.has("snooze_activity_event");

  async function change(tool: string, args: Record<string, string | number>) {
    if (!ready || pending.current) return;
    pending.current = true;
    setBusy(true);
    setWriting(tool + String(args.eventId));
    setFailure("");
    try {
      await gateway.call(tool, args);
      setRefresh((value) => value + 1);
    } catch (error) {
      setFailure(message(error));
    } finally {
      setBusy(false);
      pending.current = false;
    }
  }

  return (
    <>
      {event ? (
        <Action title="Show all activity" onPress={() => open("Activity")} />
      ) : (
        <Action
          title="Unread care activity only"
          selected={unread}
          onPress={() => setUnread((value) => !value)}
        />
      )}
      {!!failure && <Label kind="alert">{failure}</Label>}
      <Results
        gateway={gateway}
        tool="list_activity_events"
        title={event ? "Care reminder" : "Care activity"}
        args={event ? { limit: 100 } : undefined}
        refreshToken={refresh}
        retainOnRefresh={false}
        limit={10}
        emptyMessage={
          event
            ? "This reminder isn’t available to your account. It may have been removed or belong to someone else."
            : unread
            ? "There is no unread care activity."
            : "There is no care activity to show yet."
        }
        project={(data) =>
          careEvents(data).flatMap((row) => {
            const { id, revision, lens, title, snoozedUntil: snoozed } = row;
            // The Gateway lists only what this account may see, so a missing event stays hidden.
            if (event) {
              if (id.toLowerCase() !== event.id || lens.toLowerCase() !== event.lens) return [];
            } else if (unread && row.read) return [];
            return [
              {
                title,
                detail: parts(
                  lens,
                  row.subject,
                  row.scheduledOn,
                  row.status,
                  snoozed && "Snoozed until " + new Date(snoozed).toLocaleString(),
                ),
                value: row.read ? "Read" : "Unread",
                action: (
                  <>
                    <Action
                      title={"Open " + lens + " Lens"}
                      onPress={() => open("Lenses", lens)}
                    />
                    {!row.read && canMark && (
                      <Action
                        title="Mark as read"
                        accessibilityLabel={"Mark " + title + " as read"}
                        disabled={busy}
                        busy={busy && writing === "mark_activity_event_read" + id && "Marking as read…"}
                        onPress={() =>
                          change("mark_activity_event_read", {
                            eventId: id,
                            revision,
                          })
                        }
                      />
                    )}
                    {canSnooze && (
                      <Action
                        title={snoozed ? "End snooze" : "Snooze 1 day"}
                        accessibilityLabel={
                          (snoozed ? "End snooze for " : "Snooze for 1 day: ") +
                          title
                        }
                        disabled={busy}
                        busy={busy && writing === "snooze_activity_event" + id && "Saving…"}
                        onPress={() =>
                          change("snooze_activity_event", {
                            eventId: id,
                            hours: snoozed ? 0 : 24,
                          })
                        }
                      />
                    )}
                  </>
                ),
              },
            ];
          })
        }
      />
      {!event && gateway.has("register_push_device") && (
        <PushCard gateway={gateway} />
      )}
      {!event && gateway.has("get_activity_notification_preferences") && (
        <ActivityPreferences gateway={gateway} />
      )}
    </>
  );
}
