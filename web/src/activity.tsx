import {
  approvals,
  approvalStatus,
  careEvents,
  preferenceArguments,
  readPreferences,
  type ApprovalState,
  type CareEvent,
  type Preferences,
} from '@sailfold/shared/activity';
import { message, type Arguments, type GatewayClient } from '@sailfold/shared/client';
import { grants } from '@sailfold/shared/grants';
import { appEventLabel, appEvents } from '@sailfold/shared/webhooks';
import { history } from '@sailfold/shared/history';
import { parts, timestamp } from '@sailfold/shared/lensViews';
import { useRef, useState, type FormEvent } from 'react';
import { Approval, canApprove } from './approval.tsx';
import { Button, Chip, Empty, Note, PageHeader, type Tone } from './components.tsx';
import { lensPath } from './lenses/routes.ts';
import { notifiedReminder, NotifiedReminder, PushCard } from './PushCard.tsx';
import { ReminderChecks } from './reminders.tsx';
import { AppLink, Results, useAnswer, type Item, type Navigate } from './results.tsx';

/** A row of pressed/not pressed buttons that narrows a list. */
function Choice<T extends string>({ label, options, value, onChange }: { label: string; options: readonly T[]; value: T; onChange: (value: T) => void }) {
  return (
    <div className="actions" role="group" aria-label={label}>
      {options.map((option) => (
        <Button key={option} kind={option === value ? 'primary' : 'secondary'} aria-pressed={option === value} onClick={() => onChange(option)}>
          {option}
        </Button>
      ))}
    </div>
  );
}

function CareActivity({ gateway, navigate }: { gateway: GatewayClient; navigate: Navigate }) {
  const [lens, setLens] = useState<'All' | 'Health' | 'Pets'>('All');
  const [show, setShow] = useState<'Everything' | 'Unread'>('Everything');
  const [refresh, setRefresh] = useState(0);
  const [failure, setFailure] = useState('');
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);

  async function change(tool: string, args: Arguments) {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    setFailure('');
    try {
      await gateway.call(tool, args);
    } catch (cause) {
      setFailure(`${message(cause)} The list below was read again; check it before retrying.`);
    } finally {
      pending.current = false;
      setBusy(false);
      // Read again even after a failure: an interrupted change may have been saved.
      setRefresh((count) => count + 1);
    }
  }

  const row = (event: CareEvent): Item => ({
    id: event.id,
    title: event.title,
    value: event.read ? 'Read' : 'Unread',
    detail: parts(
      event.lens,
      event.subject,
      event.scheduledOn,
      event.status,
      event.snoozedUntil && `Snoozed until ${timestamp(event.snoozedUntil)}`,
    ),
    action: (
      <>
        <AppLink to={lensPath(event.lens === 'Health' ? 'health' : 'pets')} navigate={navigate}>
          Open {event.lens}
        </AppLink>
        {!event.read && gateway.has('mark_activity_event_read') && (
          <Button
            disabled={busy}
            aria-label={`Mark as read: ${event.title}`}
            onClick={() => void change('mark_activity_event_read', { eventId: event.id, revision: event.revision })}
          >
            Mark as read
          </Button>
        )}
        {gateway.has('snooze_activity_event') && (
          <Button
            kind="tertiary"
            disabled={busy}
            aria-label={`${event.snoozedUntil ? 'End snooze' : 'Snooze 1 day'}: ${event.title}`}
            onClick={() => void change('snooze_activity_event', { eventId: event.id, hours: event.snoozedUntil ? 0 : 24 })}
          >
            {event.snoozedUntil ? 'End snooze' : 'Snooze 1 day'}
          </Button>
        )}
      </>
    ),
  });

  return (
    <section>
      <h2>Care activity</h2>
      <Choice label="Lens" options={['All', 'Health', 'Pets'] as const} value={lens} onChange={setLens} />
      <Choice label="Read state" options={['Everything', 'Unread'] as const} value={show} onChange={setShow} />
      {failure && <Note tone="danger">{failure}</Note>}
      <Results
        gateway={gateway}
        tool="list_activity_events"
        args={{ limit: 50 }}
        what="Care activity"
        filterable
        refresh={refresh}
        empty="There is no care activity to show yet."
        project={(data) =>
          careEvents(data)
            .filter((event) => (lens === 'All' || event.lens === lens) && (show === 'Everything' || !event.read))
            .map(row)
        }
      />
    </section>
  );
}

/** What the household's other apps sent in. Its text comes from those apps. */
function FromYourApps({ gateway }: { gateway: GatewayClient }) {
  return (
    <section>
      <h2>From your apps</h2>
      <Results
        gateway={gateway}
        tool="list_webhook_events"
        args={{ limit: 50 }}
        what="Events from your apps"
        filterable
        empty="No app has sent an event yet. Set one up under Services."
        project={(data) =>
          appEvents(data).map((event) => ({
            id: event.id,
            title: event.title,
            value: appEventLabel(event.type),
            detail: parts(timestamp(event.receivedAt), event.detail),
            action: event.url ? (
              <a href={event.url} target="_blank" rel="noreferrer noopener" aria-label={`Open: ${event.title}`}>
                Open
              </a>
            ) : undefined,
          }))
        }
      />
    </section>
  );
}

function AccessHistory({ gateway, navigate }: { gateway: GatewayClient; navigate: Navigate }) {
  const [show, setShow] = useState<'All events' | 'Denied attempts'>('All events');
  return (
    <section>
      <h2>Health access history</h2>
      <p className="muted small">
        Health record access for you and children under your guardianship. The latest 50 events appear first.
      </p>
      <Choice label="Access events" options={['All events', 'Denied attempts'] as const} value={show} onChange={setShow} />
      <Results
        gateway={gateway}
        tool="get_health_access_log"
        args={{ limit: 50 }}
        what="Health access history"
        filterable
        empty="No Health access events to show."
        project={(data) => history(data, show === 'Denied attempts')}
      />
      <p className="small">
        <AppLink to={lensPath('health')} navigate={navigate}>
          Open Health
        </AppLink>
      </p>
    </section>
  );
}

const tones: Record<ApprovalState, Tone> = {
  proposed: 'attention',
  pending: 'attention',
  completed: 'success',
  failed: 'danger',
  denied: 'neutral',
};

/** What was proposed and what became of it. Screens that revoke a share can use {@link HealthShares}. */
function ApprovalHistory({ gateway, refresh }: { gateway: GatewayClient; refresh: number }) {
  const query = useAnswer(gateway, 'list_guardianeye_action_history', undefined, refresh);
  let rows: ReturnType<typeof approvals> | undefined;
  let error = query.error;
  try {
    if (query.items) rows = approvals(query.items[0]);
  } catch (cause) {
    error = message(cause);
  }
  return (
    <section>
      <h2>Approvals</h2>
      {error ? (
        <Note tone="danger" action={<Button onClick={query.retry}>Try again</Button>}>
          Approvals could not load. {error}
        </Note>
      ) : !rows ? (
        <p className="muted" role="status">
          Loading approvals…
        </p>
      ) : rows.length === 0 ? (
        <p className="muted">Nothing has been proposed for approval.</p>
      ) : (
        <ul className="list">
          {rows.map((row) => (
            <li key={row.id}>
              <div className="row-text">
                <h3>{row.title}</h3>
                <p className="muted small">{timestamp(row.at)}</p>
              </div>
              <Chip tone={tones[row.state]}>{row.label}</Chip>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

/** The member's active Health shares, each stoppable through prepare and confirm. Sharing screens can embed it. */
export function HealthShares({ gateway, onSettled }: { gateway: GatewayClient; onSettled?: () => void }) {
  const [refresh, setRefresh] = useState(0);
  const [result, setResult] = useState('');
  function settled(outcome?: string) {
    onSettled?.();
    if (outcome === undefined) return;
    setResult(approvalStatus(outcome)[1]);
    setRefresh((count) => count + 1);
  }
  return (
    <section>
      <h2>Health shares</h2>
      <p className="muted small">Stopping a share takes effect at once. You see its exact effect before you approve.</p>
      {result && <Note tone="info">Last approval: {result}.</Note>}
      <Results
        gateway={gateway}
        tool="list_health_shares"
        what="Health shares"
        empty="No Health records are being shared with you or by you."
        refresh={refresh}
        project={(data) =>
          grants(data).map((share) => ({
            id: share.id,
            title: share.title,
            detail: share.detail,
            action: share.id && (
              <Approval
                gateway={gateway}
                action="revoke_health_share"
                target={share.id}
                label="Stop sharing"
                name={share.title}
                onSettled={settled}
              />
            ),
          }))
        }
      />
    </section>
  );
}

function NotificationChoices({ gateway }: { gateway: GatewayClient }) {
  const query = useAnswer(gateway, 'get_activity_notification_preferences');
  const [edited, setEdited] = useState<Preferences>();
  const [status, setStatus] = useState<{ tone: 'success' | 'danger'; text: string }>();
  const [busy, setBusy] = useState(false);
  const pending = useRef(false);
  const canSave = gateway.has('set_activity_notification_preferences');

  let preferences = edited;
  let error = query.error;
  try {
    if (!preferences && query.items) preferences = readPreferences(query.items[0]);
  } catch (cause) {
    error = message(cause);
  }

  function edit(change: Partial<Preferences>) {
    setStatus(undefined);
    setEdited({ ...preferences!, ...change });
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    if (!preferences || pending.current) return;
    pending.current = true;
    setBusy(true);
    setStatus(undefined);
    try {
      const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC';
      const saved = await gateway.call('set_activity_notification_preferences', preferenceArguments(preferences, timeZone));
      setEdited(readPreferences(saved));
      setStatus({ tone: 'success', text: 'Notification preferences saved.' });
    } catch (cause) {
      setStatus({ tone: 'danger', text: message(cause) });
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }

  const field = (label: string, key: 'quietStart' | 'quietEnd' | 'dailyLimit') => (
    <label className="field">
      <span>{label}</span>
      <input value={preferences![key]} disabled={busy || !canSave} onChange={(event) => edit({ [key]: event.target.value })} />
    </label>
  );

  return (
    <details>
      <summary>Notification choices</summary>
      <p className="muted small">These apply to notifications on your phone and in your browsers, when your household enables them.</p>
      {error ? (
        <Note tone="danger" action={<Button onClick={query.retry}>Try again</Button>}>
          Notification choices could not load. {error}
        </Note>
      ) : !preferences ? (
        <p className="muted" role="status">
          Loading notification choices…
        </p>
      ) : (
        <form onSubmit={(event) => void save(event)}>
          <p className="muted small">Saved time zone: {preferences.timeZone}. Saving uses this device’s time zone.</p>
          <label className="check">
            <input
              type="checkbox"
              checked={preferences.careReminders}
              disabled={busy || !canSave}
              onChange={(event) => edit({ careReminders: event.target.checked })}
            />
            Allow care reminder notifications
          </label>
          {field('Quiet hours start (HH:MM)', 'quietStart')}
          {field('Quiet hours end (HH:MM)', 'quietEnd')}
          {field('Most notifications a day (empty for no limit)', 'dailyLimit')}
          {canSave && (
            <button type="submit" className="button button-primary" disabled={busy}>
              {busy ? 'Saving…' : 'Save'}
            </button>
          )}
          {status && <Note tone={status.tone}>{status.text}</Note>}
        </form>
      )}
    </details>
  );
}

/** Reminders, approvals and record access: what happened, and what waits for the member. */
export function ActivityCenter({
  gateway,
  navigate,
  csrfToken,
  path,
}: {
  gateway: GatewayClient;
  navigate: Navigate;
  csrfToken: string;
  path: string;
}) {
  const [refresh, setRefresh] = useState(0);
  const feed = gateway.has('list_activity_events');
  const log = gateway.has('get_health_access_log');
  const actions = gateway.has('list_guardianeye_action_history');
  const apps = gateway.has('list_webhook_events');
  const shares = gateway.has('list_health_shares') && canApprove(gateway);
  const notified = notifiedReminder(path);
  // Turning browser notifications on can change a saved choice, so the form below reads it again.
  const [choices, setChoices] = useState(0);
  const monitor = gateway.has('get_mobile_authority');
  return (
    <>
      <PageHeader title="Activity" context="Reminders, approvals and record access you are allowed to see" />
      {notified && feed && <NotifiedReminder key={notified.id} gateway={gateway} {...notified} />}
      {!feed && !log && !actions && !shares && !monitor && !apps ? (
        <Empty title="No activity sources">
          Your account has none. Ask the household administrator to check that your login is linked to you.
        </Empty>
      ) : (
        <div className="split">
          <div>
            {feed && <CareActivity gateway={gateway} navigate={navigate} />}
            {apps && <FromYourApps gateway={gateway} />}
            {log && <AccessHistory gateway={gateway} navigate={navigate} />}
          </div>
          <aside aria-label="Approvals and settings">
            {actions && <ApprovalHistory gateway={gateway} refresh={refresh} />}
            {monitor && <ReminderChecks gateway={gateway} onSettled={() => setRefresh((count) => count + 1)} />}
            {shares && <HealthShares gateway={gateway} onSettled={() => setRefresh((count) => count + 1)} />}
            {gateway.has('get_activity_notification_preferences') && (
              <>
                <PushCard csrfToken={csrfToken} gateway={gateway} onAllowed={() => setChoices((count) => count + 1)} />
                <NotificationChoices key={choices} gateway={gateway} />
              </>
            )}
          </aside>
        </div>
      )}
    </>
  );
}
