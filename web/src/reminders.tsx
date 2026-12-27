import { approvalStatus } from '@sailfold/shared/activity';
import { message, type GatewayClient } from '@sailfold/shared/client';
import { authority, decide, emergencyVersion, label, signal, success, type Decision } from '@sailfold/shared/monitor';
import { useEffect, useRef, useState } from 'react';
import { Approval, canApprove } from './approval.tsx';
import { Button, Failed, Loading, Note } from './components.tsx';
import './reminders.css';
import { AppLink, useAnswer, type Navigate } from './results.tsx';

/**
 * The member's own reminder checks: propose a schedule, then approve it, as on the phone. The Gateway offers these tools only to
 * a signed-in app, never to an assistant (ADR 0007).
 */
export function ReminderChecks({ gateway, onSettled }: { gateway: GatewayClient; onSettled?: () => void }) {
  const [refresh, setRefresh] = useState(0);
  const [busy, setBusy] = useState<Decision>();
  const [status, setStatus] = useState<{ tone: 'success' | 'danger'; text: string }>();
  // A ref, not state: two clicks in one frame must still send once.
  const sending = useRef(false);
  const query = useAnswer(gateway, 'get_mobile_authority', undefined, refresh);
  const writable = gateway.has('change_mobile_monitor');

  let record: ReturnType<typeof authority> | undefined;
  let error = query.error;
  try {
    if (query.items) record = authority(query.items[0]);
  } catch (cause) {
    error = message(cause);
  }

  function reload() {
    setRefresh((count) => count + 1);
    onSettled?.();
  }

  async function change(decision: Decision, version: string) {
    if (sending.current) return;
    sending.current = true;
    setBusy(decision);
    setStatus(undefined);
    try {
      await decide(gateway, decision, version);
      setStatus({ tone: 'success', text: success(decision) });
    } catch (cause) {
      setStatus({ tone: 'danger', text: `${message(cause)} Review the latest schedule before trying again.` });
    } finally {
      sending.current = false;
      setBusy(undefined);
      reload();
    }
  }

  return (
    <section className="reminders">
      <h2>Reminder checks</h2>
      <p className="muted small">
        Only you can approve a schedule for this login. The check counts reminders. It cannot contact anyone or change records.
      </p>
      {status && <Note tone={status.tone}>{status.text}</Note>}
      {error ? (
        <Failed message={`Reminder checks could not load. ${error}`} onRetry={query.retry} />
      ) : !record ? (
        <Loading what="reminder checks" />
      ) : (
        <>
          <h3>{record.title}</h3>
          <p className="muted small">{record.description}</p>
          {writable ? (
            <div className="actions">
              {record.choices.map((choice) =>
                choice === 'pause' && canApprove(gateway) ? (
                  <Approval
                    key={`pause:${record.version}`}
                    gateway={gateway}
                    action="pause_personal_reminder_monitor"
                    label={label('pause')}
                    name="my reminder checks"
                    onSettled={(outcome) => {
                      if (outcome === undefined) return;
                      setStatus(
                        outcome === 'applied'
                          ? { tone: 'success', text: success('pause') }
                          : { tone: 'danger', text: `Checks were not paused: ${approvalStatus(outcome)[1]}. Review the latest schedule.` },
                      );
                      reload();
                    }}
                  />
                ) : (
                  <Button
                    key={choice}
                    kind={choice === 'approve' ? 'primary' : choice === 'revoke' ? 'destructive' : 'secondary'}
                    disabled={!!busy || query.loading}
                    onClick={() => void change(choice, record.version)}
                  >
                    {label(choice)}
                  </Button>
                ),
              )}
            </div>
          ) : (
            <Note>You can review these checks. Sign in with a write-enabled account to change them.</Note>
          )}
        </>
      )}
      {writable && (
        <>
          <p className="muted small">
            An emergency pause stops checks on the web and every phone on this login. A check already running may finish.
          </p>
          <Button kind="destructive" disabled={!!busy} onClick={() => void change('emergency', emergencyVersion)}>
            {label('emergency')}
          </Button>
        </>
      )}
      {record && record.history.length > 0 && (
        <>
          <h3>Recent decisions</h3>
          <ul className="list">
            {record.history.map((entry, index) => (
              <li key={index}>
                <div className="row-text">
                  <p>{entry.title}</p>
                  <p className="muted small">{entry.detail}</p>
                </div>
              </li>
            ))}
          </ul>
        </>
      )}
    </section>
  );
}

// The server answers each interval once, so the answer is kept while the app stays open rather than lost on the next page.
const answers = new WeakMap<GatewayClient, string>();

/**
 * Runs the approved check while the app is open: on opening Home and on coming back to it. The Gateway decides whether it is
 * due. Shows only the count, or why checks paused.
 */
export function ReminderSignal({ gateway, navigate }: { gateway: GatewayClient; navigate: Navigate }) {
  const [shown, setShown] = useState(() => answers.get(gateway) ?? '');
  const [error, setError] = useState('');
  const running = gateway.has('run_mobile_monitor');

  useEffect(() => {
    if (!running) return;
    let live = true;
    let pending = false;
    async function check() {
      if (pending || document.visibilityState === 'hidden') return;
      pending = true;
      try {
        const [next] = signal(await gateway.call('run_mobile_monitor'));
        if (next) answers.set(gateway, next);
        if (live) {
          setError('');
          if (next) setShown(next);
        }
      } catch (cause) {
        if (live) setError(`Your reminder check did not run. ${message(cause)}`);
      } finally {
        pending = false;
      }
    }
    void check();
    const visible = () => void check();
    document.addEventListener('visibilitychange', visible);
    return () => {
      live = false;
      document.removeEventListener('visibilitychange', visible);
    };
  }, [gateway, running]);

  const text = error || shown;
  if (!text) return null;
  return (
    <Note
      tone={error ? 'danger' : 'info'}
      action={
        <AppLink to="/dashboard/activity" navigate={navigate}>
          Review reminder checks
        </AppLink>
      }
    >
      {text}
    </Note>
  );
}
