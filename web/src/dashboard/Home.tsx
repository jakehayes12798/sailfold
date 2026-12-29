import { comingUp } from '@sailfold/shared/attention';
import { message, type GatewayClient } from '@sailfold/shared/client';
import { dashboard, pinnedFirst } from '@sailfold/shared/dashboard';
import { useState } from 'react';
import { createPortal } from 'react-dom';
import { Band, Button, ButtonLink, Empty, Failed, Loading, Note, followLink } from '../components.tsx';
import { greeting, type Connection } from '../pages.tsx';
import { ReminderSignal } from '../reminders.tsx';
import { useToolQueries } from '../useToolQuery.ts';
import { Attention, DashboardCard } from './Cards.tsx';
import './dashboard.css';
import { urgentTool } from './model.ts';
import { loadPin, storePin, type Perspective } from './pins.ts';

type Props = {
  name: string;
  member?: string;
  connection: Connection;
  onReconnect: () => void;
  navigate: (path: string) => void;
  now: Date;
};

/** The signed-in landing page: the member's own dashboard first, the household overview one choice away. */
export function Home({ name, member, connection, onReconnect, navigate, now }: Props) {
  const [perspective, setPerspective] = useState<Perspective>('personal');
  // Where the header shows what needs the member. The reminders are read with the cards below.
  const [needs, setNeeds] = useState<HTMLElement | null>(null);
  const choice = (value: Perspective, label: string) => (
    <Button
      kind={perspective === value ? 'primary' : 'secondary'}
      aria-pressed={perspective === value}
      onClick={() => setPerspective(value)}
    >
      {label}
    </Button>
  );
  return (
    <>
      <Band
        title={`${greeting(now.getHours())}, ${name}`}
        context={now.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric' })}
        actions={
          <div className="actions" role="group" aria-label="Whose dashboard">
            {choice('personal', 'Mine')}
            {choice('household', 'Household')}
          </div>
        }
      >
        <div ref={setNeeds} />
      </Band>
      <p className="muted">
        {perspective === 'personal'
          ? 'Your upcoming reminders and latest account snapshots.'
          : 'People and pets you can see with your current access.'}
      </p>
      {connection.ready && connection.gateway && <ReminderSignal gateway={connection.gateway} navigate={navigate} />}
      {connection.problem ? (
        <Failed message={connection.problem} onRetry={onReconnect} retry="Reconnect" />
      ) : connection.ready && connection.gateway ? (
        <Overview
          key={perspective}
          gateway={connection.gateway}
          member={member}
          perspective={perspective}
          navigate={navigate}
          now={now}
          needs={needs}
        />
      ) : (
        <Loading what="your household data" />
      )}
    </>
  );
}

function Overview({
  gateway,
  member,
  perspective,
  navigate,
  now,
  needs,
}: {
  gateway: GatewayClient;
  member?: string;
  perspective: Perspective;
  navigate: (path: string) => void;
  now: Date;
  needs: HTMLElement | null;
}) {
  const [pin, setPin] = useState(() => {
    try {
      return { tool: member ? loadPin(member, perspective) : '', problem: '' };
    } catch (cause) {
      return { tool: '', problem: message(cause) };
    }
  });
  const [available] = useState(() => dashboard(gateway, perspective === 'household'));
  const { answers, retry } = useToolQueries(
    gateway,
    available.map(({ tool, args }) => ({ tool, args })),
  );
  const answerFor = (tool: string) => answers[available.findIndex((view) => view.tool === tool)];
  const cards = pinnedFirst(available, pin.tool);
  const urgent = available.find((view) => view.tool === urgentTool[perspective]);

  function toggle(tool: string) {
    const next = pin.tool === tool ? '' : tool;
    try {
      storePin(member!, perspective, next);
      setPin({ tool: next, problem: '' });
    } catch (cause) {
      setPin({ tool: pin.tool, problem: message(cause) });
    }
  }

  if (!cards.length)
    return (
      <Empty
        title={perspective === 'personal' ? 'Nothing of yours to show yet' : 'Nothing is shared with you here'}
        action={
          <ButtonLink href="/dashboard/lenses" onClick={(event) => followLink(event, '/dashboard/lenses', navigate)}>
            Browse Lenses
          </ButtonLink>
        }
      >
        There are no {perspective} dashboard cards with your current access.
      </Empty>
    );
  return (
    <>
      {pin.problem && <Note tone="danger">{pin.problem}</Note>}
      {needs && createPortal(<Attention view={urgent} answer={urgent && answerFor(urgent.tool)} navigate={navigate} now={now} />, needs)}
      <div className="cards">
        {cards.map((view) => (
          <DashboardCard
            key={view.tool}
            view={view === urgent ? comingUp(view, now) : view}
            answer={answerFor(view.tool)}
            pinned={pin.tool === view.tool}
            onPin={member && (cards.length > 1 || pin.tool === view.tool) ? () => toggle(view.tool) : undefined}
            onRefresh={() => retry(available.indexOf(view))}
            navigate={navigate}
          />
        ))}
      </div>
    </>
  );
}
