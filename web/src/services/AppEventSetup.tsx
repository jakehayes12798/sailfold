import { message } from '@sailfold/shared/client';
import { webhookIssued, webhookSetup, type WebhookIssued, type WebhookSetup } from '@sailfold/shared/webhooks';
import { useCallback, useEffect, useRef, useState } from 'react';
import { Button, Failed, Loading, Note } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';

/** A value with a button that puts it on the clipboard. */
function Copyable({ label, value }: { label: string; value: string }) {
  const [state, setState] = useState('');
  async function copy() {
    try {
      await navigator.clipboard.writeText(value);
      setState('Copied');
    } catch {
      setState('The browser did not allow copying. Select the text and copy it.');
    }
  }
  return (
    <div className="row">
      <div className="row-text">
        <h3>{label}</h3>
        <p className="small">
          <code>{value}</code>
        </p>
        {state && (
          <p className="muted small" role="status">
            {state}
          </p>
        )}
      </div>
      <Button aria-label={`Copy ${label}`} onClick={() => void copy()}>
        Copy
      </Button>
    </div>
  );
}

/** Where the household sets up other apps to send events in. */
export function AppEventSetup({ gateway, canWrite }: { gateway: WebGateway; canWrite: boolean }) {
  const [setup, setSetup] = useState<WebhookSetup>();
  const [loadFailure, setLoadFailure] = useState('');
  const [issued, setIssued] = useState<WebhookIssued>();
  const [problem, setProblem] = useState('');
  const [confirming, setConfirming] = useState(false);
  const [busy, setBusy] = useState(false);
  const sending = useRef(false);

  const load = useCallback(async () => {
    setLoadFailure('');
    try {
      setSetup(webhookSetup(await gateway.webhookGuide()));
    } catch (cause) {
      setLoadFailure(message(cause));
    }
  }, [gateway]);
  useEffect(() => void load(), [load]);

  async function issue(replace: boolean) {
    if (sending.current) return;
    sending.current = true;
    setBusy(true);
    setProblem('');
    try {
      setIssued(webhookIssued(await gateway.issueWebhook(replace)));
      setConfirming(false);
    } catch (cause) {
      setProblem(message(cause));
    } finally {
      sending.current = false;
      setBusy(false);
      // An interrupted request may have issued values, so the state is read again either way.
      await load();
    }
  }

  return (
    <section>
      <h2>Events from your apps</h2>
      <p className="muted small">Your own apps can send events here. Sailfold never connects to them.</p>
      {loadFailure && <Failed message={loadFailure} onRetry={() => void load()} />}
      {!setup && !loadFailure && <Loading what="the webhook setup" />}
      {setup && (
        <>
          <ol>
            {setup.steps.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
          <Copyable label="Address" value={issued?.address ?? setup.addressTemplate} />
          {issued && (
            <>
              <Note tone="attention">Copy these now. They are not shown again.</Note>
              <Copyable label={`Secret header ${issued.secretHeaderName}`} value={issued.secretHeader} />
              {issued.signingSecret && <Copyable label="Signing secret" value={issued.signingSecret} />}
            </>
          )}
          <p className="small">
            Send either the {setup.secretHeaderName} header, or {setup.timestampHeaderName} (seconds since 1970) and{' '}
            {setup.signatureHeaderName} (sha256= and the hex HMAC-SHA256 of the timestamp, a full stop and the body).
          </p>
          {!setup.signatureAvailable && <Note>This host has no document key, so only the secret header works.</Note>}
          {setup.samples.map((sample, index) => (
            <Copyable key={sample} label={`Sample: ${setup.eventTypes[index]}`} value={sample} />
          ))}
          {problem && <Note tone="danger">{problem}</Note>}
          {!canWrite ? (
            <Note>Your account cannot issue the address.</Note>
          ) : !setup.configured ? (
            <Button kind="primary" disabled={busy} onClick={() => void issue(false)}>
              Issue address and secrets
            </Button>
          ) : confirming ? (
            <div className="actions" role="group" aria-label="Confirm replacing the address and secrets">
              <p className="small">Every app using the current values stops working until you give it the new ones.</p>
              <Button kind="destructive" disabled={busy} onClick={() => void issue(true)}>
                Replace them
              </Button>
              <Button onClick={() => setConfirming(false)}>Cancel</Button>
            </div>
          ) : (
            <Button onClick={() => setConfirming(true)}>Replace address and secrets</Button>
          )}
        </>
      )}
    </section>
  );
}
