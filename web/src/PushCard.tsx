import { careEvents } from '@sailfold/shared/activity';
import { isUuid, message, type GatewayClient } from '@sailfold/shared/client';
import { parts } from '@sailfold/shared/lensViews';
import { useCallback, useEffect, useState } from 'react';
import { Failed, Loading, Note } from './components.tsx';
import { allowCareReminders, pushState, turnOff, turnOn, type PushState } from './push.ts';
import { useAnswer } from './results.tsx';
import { useSend } from './useSend.ts';

/** Why the switch cannot be used. When it can, it says enough by itself. */
const blockers: Partial<Record<PushState, string>> = {
  install: 'On iPhone and iPad, add Sailfold to your Home Screen (Share, then Add to Home Screen) and open it from there.',
  unsupported: 'This browser cannot receive notifications.',
  unavailable: 'The household administrator has not set up browser notifications yet.',
  blocked: 'Blocked by this browser. Allow notifications in its site settings, then reload.',
};

/** One switch for this browser's notifications. Nothing asks for permission until the member turns it on. */
export function PushCard({ csrfToken, gateway, onAllowed }: { csrfToken: string; gateway: GatewayClient; onAllowed: () => void }) {
  const [state, setState] = useState<PushState>();
  const { run: send, busy, problem } = useSend();

  const run = useCallback((action: () => Promise<PushState>) => send(async () => setState(await action())), [send]);

  const check = useCallback(() => run(() => pushState({ csrfToken })), [run, csrfToken]);
  useEffect(() => void check(), [check]);

  async function enable() {
    const next = await turnOn({ csrfToken });
    if (next === 'on') {
      // The switch stays on even if this fails: the browser is enrolled, and the failure says what is left.
      setState(next);
      if (await allowCareReminders(gateway)) onAllowed();
    }
    return next;
  }

  return (
    <section>
      <label className="switch">
        <span>Notifications in this browser</span>
        <input
          type="checkbox"
          role="switch"
          checked={state === 'on'}
          disabled={busy || (state !== 'on' && state !== 'off')}
          onChange={(event) => void run(event.target.checked ? enable : () => turnOff({ csrfToken }))}
        />
      </label>
      {state && blockers[state] && <p className="muted small">{blockers[state]}</p>}
      {problem && <Failed message={`Notifications could not be changed. ${problem}`} onRetry={() => void check()} />}
    </section>
  );
}

/** The reminder a notification pointed at, shown only if the Gateway still lists it for this member. */
export function NotifiedReminder({ gateway, lens, id }: { gateway: GatewayClient; lens: string; id: string }) {
  const query = useAnswer(gateway, 'list_activity_events', { limit: 100 });
  let event;
  let error = query.error;
  try {
    if (query.items)
      event = careEvents(query.items[0]).find((item) => item.lens.toLowerCase() === lens && item.id.toLowerCase() === id);
  } catch (cause) {
    error = message(cause);
  }
  if (error) return <Failed message={`The reminder from your notification could not load. ${error}`} onRetry={query.retry} />;
  if (!query.items) return <Loading what="the reminder from your notification" />;
  if (!event)
    return (
      <Note tone="attention">
        The reminder from that notification is not available to you. It may have been removed, or is no longer shared with you.
      </Note>
    );
  return (
    <section className="band band-card" aria-label="Reminder from your notification">
      <h2>{event.title}</h2>
      <p className="muted">{parts(event.lens, event.subject, event.scheduledOn, event.status)}</p>
    </section>
  );
}

/** The reminder a path such as /dashboard/activity/health/{id} points at. */
export function notifiedReminder(path: string) {
  const match = /^\/dashboard\/activity\/(health|pets)\/([^/]+)$/i.exec(path);
  return match && isUuid(match[2]) ? { lens: match[1]!.toLowerCase(), id: match[2]!.toLowerCase() } : undefined;
}
