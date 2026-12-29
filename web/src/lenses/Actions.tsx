import { approvalStatus } from '@sailfold/shared/activity';
import { message, type GatewayClient } from '@sailfold/shared/client';
import {
  disconnectHealthAction,
  healthConfirmHint,
  healthDisconnectText,
  healthPrepareHint,
} from '@sailfold/shared/healthConnections';
import {
  connectionAfterBrowser,
  connectionRows,
  connections,
  handoff,
  handoffArguments,
  handoffTools,
  healthPortals,
  type HandoffTarget,
} from '@sailfold/shared/handoffs';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { HealthShares } from '../activity.tsx';
import { Approval, canApprove } from '../approval.tsx';
import { Button, ButtonLink, Note } from '../components.tsx';
import { Results } from '../results.tsx';
import { useSend } from '../useSend.ts';
import type { Lens } from './routes.ts';

type Flow = HandoffTarget & { title: string };

const explains: Record<HandoffTarget['kind'], string> = {
  bank: 'This creates a one-use link for your own account. You choose the bank and sign in there, in a new tab.',
  report:
    'This creates a one-use upload link for your own account. Choose a text-based credit report PDF and review the text before saving. You can leave without saving.',
  portal:
    'This creates a one-use sign-in link for your own account. Review the access request with your health system, in a new tab.',
};

type Step =
  | { at: 'confirm'; problem?: string }
  | { at: 'creating' }
  | { at: 'open'; url: string; checking?: boolean; result?: string; problem?: string };

/**
 * A sign-in or upload that finishes on another page. The member confirms, the Gateway makes a one-use link, and the
 * member opens it. The link is kept in memory only, and nothing is reported as done unless the Gateway shows it.
 */
function BrowserHandoff({ gateway, flow, onClose, onChecked }: { gateway: GatewayClient; flow: Flow; onClose: () => void; onChecked?: () => void }) {
  const [step, setStep] = useState<Step>({ at: 'confirm' });
  const { run } = useSend();
  const panel = useRef<HTMLDivElement>(null);
  // The button that opened this can be far down a list, so bring the panel to the keyboard and into view.
  useEffect(() => panel.current?.focus(), []);
  const before = useRef<ReturnType<typeof connectionRows>>(undefined);
  const readTool = flow.kind === 'bank' ? 'list_plaid_connections' : 'list_health_providers';
  const canCheck = flow.kind !== 'report' && gateway.has(readTool);

  const read = async () => connectionRows(await gateway.call(readTool, flow.kind === 'bank' ? { person: 'me' } : {}));

  const create = () =>
    run(async () => {
      setStep({ at: 'creating' });
      try {
        const args = await handoffArguments(gateway, flow);
        // Without a list from before, the outcome is reported as unconfirmed.
        before.current = flow.kind === 'bank' && canCheck ? await read().catch(() => undefined) : undefined;
        const result = await gateway.call(handoffTools[flow.kind], args);
        setStep({ at: 'open', url: handoff(result, location.origin, flow.kind, flow.portal) });
      } catch (cause) {
        setStep({ at: 'confirm', problem: message(cause) });
      }
    });

  async function check(url: string) {
    setStep({ at: 'open', url, checking: true });
    try {
      const now = await read();
      const connected = before.current && connectionAfterBrowser(before.current, now, flow.item);
      setStep({
        at: 'open',
        url,
        result: connected
          ? `Your home server shows ${flow.item ? 'this bank is connected again' : 'a newly connected bank'}.`
          : 'Completion is not confirmed. Finish in the other tab, then check again.',
      });
      onChecked?.();
    } catch (cause) {
      setStep({ at: 'open', url, problem: `Connection status could not be checked. ${message(cause)}` });
    }
  }

  return (
    <div className="review" role="group" aria-label={flow.title} tabIndex={-1} ref={panel}>
      <h3>{flow.title}</h3>
      {step.at !== 'open' ? (
        <>
          <p>{explains[flow.kind]}</p>
          {step.at === 'confirm' && step.problem && <Note tone="danger">{step.problem}</Note>}
          <div className="actions">
            <Button kind="primary" disabled={step.at === 'creating'} onClick={() => void create()}>
              {step.at === 'creating' ? 'Creating the link…' : 'Create link'}
            </Button>
            <Button disabled={step.at === 'creating'} onClick={onClose}>
              Cancel
            </Button>
          </div>
        </>
      ) : (
        <>
          <p>
            {flow.kind === 'report'
              ? 'Open the link and finish there. Sailfold cannot confirm the import from this page, and an unsaved review expires.'
              : 'Open the link and finish there, then come back.'}
          </p>
          {step.result && <Note>{step.result}</Note>}
          {step.problem && <Note tone="danger">{step.problem}</Note>}
          <div className="actions">
            <ButtonLink kind="primary" href={step.url} target="_blank" rel="noopener noreferrer">
              Open in a new tab
            </ButtonLink>
            {canCheck && (
              <Button disabled={step.checking} onClick={() => void check(step.url)}>
                {step.checking ? 'Checking…' : 'Check connection status'}
              </Button>
            )}
            <Button kind="tertiary" onClick={onClose}>
              Done
            </Button>
          </div>
        </>
      )}
    </div>
  );
}

/** A section with at most one link flow open in it. */
function useFlow(gateway: GatewayClient, onChecked?: () => void) {
  const [flow, setFlow] = useState<Flow>();
  const panel = flow && (
    <BrowserHandoff key={flow.title} gateway={gateway} flow={flow} onClose={() => setFlow(undefined)} onChecked={onChecked} />
  );
  return { panel, open: flow !== undefined, start: setFlow };
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <section className="records-section" aria-label={title}>
      <h2>{title}</h2>
      {children}
    </section>
  );
}

function BankConnections({ gateway }: { gateway: GatewayClient }) {
  const [refresh, setRefresh] = useState(0);
  const [result, setResult] = useState('');
  const reload = () => setRefresh((count) => count + 1);
  const { panel, open, start } = useFlow(gateway, reload);
  const canStart = gateway.has(handoffTools.bank);

  function settled(outcome?: string) {
    if (outcome === undefined) return;
    setResult(approvalStatus(outcome)[1]);
    reload();
  }

  return (
    <Section title="Bank connections">
      {canStart && !open && (
        <div className="actions">
          <Button kind="primary" onClick={() => start({ kind: 'bank', title: 'Connect a bank' })}>
            Connect a bank
          </Button>
        </div>
      )}
      {panel}
      {result && <Note>Last approval: {result}.</Note>}
      {gateway.has('list_plaid_connections') && (
        <Results
          gateway={gateway}
          tool="list_plaid_connections"
          args={{ person: 'me' }}
          what="bank connections"
          empty="No banks are connected for your account."
          refresh={refresh}
          project={(data) => {
            const raw = connectionRows(data);
            return connections(data, true, canStart).map((row, index) => {
              const item = typeof raw[index].itemId === 'string' ? (raw[index].itemId as string) : '';
              return {
                id: item || undefined,
                title: row.title,
                value: row.value,
                detail: row.detail,
                action: (
                  <>
                    {row.reconnect && !open && (
                      <Button onClick={() => start({ kind: 'bank', item: row.reconnect, title: `Reconnect ${row.title}` })}>
                        Reconnect
                      </Button>
                    )}
                    {item && canApprove(gateway) && (
                      <Approval
                        gateway={gateway}
                        action="disconnect_bank_connection"
                        target={item}
                        label="Disconnect"
                        name={row.title}
                        onSettled={settled}
                      />
                    )}
                  </>
                ),
              };
            });
          }}
        />
      )}
    </Section>
  );
}

function CreditReport({ gateway }: { gateway: GatewayClient }) {
  const { panel, open, start } = useFlow(gateway);
  return (
    <Section title="Credit report">
      <p className="muted">Import a text-based credit report PDF for your own account.</p>
      {!open && (
        <div className="actions">
          <Button onClick={() => start({ kind: 'report', title: 'Import a credit report' })}>Import a credit report</Button>
        </div>
      )}
      {panel}
    </Section>
  );
}

function PortalConnections({ gateway }: { gateway: GatewayClient }) {
  const [refresh, setRefresh] = useState(0);
  const [result, setResult] = useState('');
  // A finished disconnection gives its own row a fresh button, so an unfinished one can be repeated. Other rows keep theirs.
  const [rounds, setRounds] = useState<Record<string, number>>({});
  const reload = () => setRefresh((count) => count + 1);
  const { panel, open, start } = useFlow(gateway, reload);
  const canStart = gateway.has(handoffTools.portal) && gateway.has('list_connectable_health_systems');

  function settled(connectionId: string, outcome?: string) {
    if (outcome === undefined) return;
    setResult(healthDisconnectText(outcome));
    setRounds((before) => ({ ...before, [connectionId]: (before[connectionId] ?? 0) + 1 }));
    reload();
  }

  return (
    <Section title="Patient portal connections">
      {panel}
      {result && <Note>{result}</Note>}
      <Results
        gateway={gateway}
        tool="list_health_providers"
        what="Health connections"
        empty="No Health connections are visible with your current access."
        refresh={refresh}
        project={(data) =>
          connections(data, false).map(({ title, value, detail, disconnect }) => ({
            id: disconnect || undefined,
            title,
            value,
            detail,
            action: disconnect && canApprove(gateway) && (
              <Approval
                key={`${disconnect}:${rounds[disconnect] ?? 0}`}
                gateway={gateway}
                action={disconnectHealthAction}
                target={disconnect}
                label="Disconnect"
                name={title}
                onSettled={(outcome) => settled(disconnect, outcome)}
                hints={{ prepare: healthPrepareHint, confirm: healthConfirmHint }}
              />
            ),
          }))
        }
      />
      {canStart && (
        <>
          <h3>Patient portal sign-in</h3>
          <Results
            gateway={gateway}
            tool="list_connectable_health_systems"
            what="patient portals"
            empty="No patient portals are available. Ask your home server operator to check the portal setup."
            project={(data) =>
              healthPortals(data).map((portal) => ({
                id: portal.slug,
                title: portal.title,
                detail: '',
                action: !open && (
                  <Button onClick={() => start({ kind: 'portal', portal, title: `Sign in to ${portal.title}` })}>
                    Sign in<span className="visually-hidden"> to {portal.title}</span>
                  </Button>
                ),
              }))
            }
          />
        </>
      )}
    </Section>
  );
}

/** What a member can do in a Lens, limited to the tools the Gateway listed for them. It authorizes each call again. */
export function actionsFor(gateway: GatewayClient, lens: Lens['id']): ReactNode[] {
  if (lens === 'finance')
    return [
      (gateway.has('list_plaid_connections') || gateway.has(handoffTools.bank)) && <BankConnections key="banks" gateway={gateway} />,
      gateway.has(handoffTools.report) && <CreditReport key="report" gateway={gateway} />,
    ].filter(Boolean);
  if (lens === 'health')
    return [
      gateway.has('list_health_shares') && canApprove(gateway) && (
        <div key="shares" className="records-section">
          <HealthShares gateway={gateway} />
        </div>
      ),
      gateway.has('list_health_providers') && <PortalConnections key="portals" gateway={gateway} />,
    ].filter(Boolean);
  return [];
}
