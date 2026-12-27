import { feature } from '@sailfold/shared/attention';
import { message } from '@sailfold/shared/client';
import type { View } from '@sailfold/shared/lensViews';
import type { Snapshot } from '@sailfold/shared/query';
import { Heart, PawPrint, Pin, Wallet, type LucideIcon } from 'lucide-react';
import { useState } from 'react';
import { Button, ButtonLink, Chip, Failed, FeatureCard, Icon, Loading, NoAccess, Row, followLink } from '../components.tsx';
import { recordPath, scope, sourcePath } from './model.ts';

const icons: Record<string, LucideIcon> = { Health: Heart, Finance: Wallet, Pets: PawPrint };

/** How many rows a card shows before "Show all". */
const shortList = 3;

type Navigate = (path: string) => void;

/** The raw answer of one tool call, as the shared query hook holds it. */
export type Answer = Snapshot<unknown>;

function LensLink({ path, navigate, children }: { path: string; navigate: Navigate; children: string }) {
  return (
    <ButtonLink href={path} onClick={(event) => followLink(event, path, navigate)}>
      {children}
    </ButtonLink>
  );
}

/** What needs the member first. Nothing is shown until the reminders are known, so "nothing due" is never a guess. */
export function Attention({
  view,
  answer,
  navigate,
  now,
}: {
  view?: View;
  answer?: Answer;
  navigate: Navigate;
  now: Date;
}) {
  if (!view || !answer?.items) return null;
  let card;
  try {
    card = feature(view.lens, answer.items[0], now);
  } catch {
    return null; // The card for the same answer says what is wrong with it.
  }
  const open = (
    <LensLink key="open" path={sourcePath(view)} navigate={navigate}>
      {`Open ${view.lens}`}
    </LensLink>
  );
  return <FeatureCard {...card} actions={[open]} />;
}

export function DashboardCard({
  view,
  answer,
  pinned,
  onPin,
  onRefresh,
  navigate,
}: {
  view: View;
  answer?: Answer;
  pinned: boolean;
  /** Absent when pinning would change nothing. */
  onPin?: () => void;
  onRefresh: () => void;
  navigate: Navigate;
}) {
  const [expanded, setExpanded] = useState(false);
  let items: ReturnType<View['project']> | undefined;
  let error = answer?.error;
  try {
    if (answer?.items) items = view.project(answer.items[0]);
  } catch (cause) {
    error = message(cause);
  }
  const loading = !error && (!items || !!answer?.loading);
  const { label, note } = scope(view);
  const id = `card-${view.tool}`;
  return (
    <section className="card" aria-labelledby={id}>
      <div className="card-head">
        <h2 id={id}>{view.title}</h2>
        <Chip>{label}</Chip>
      </div>
      <p className="muted small">
        {note}
        {pinned && ' Pinned to the top.'}
      </p>
      {answer?.denied ? (
        <NoAccess action={<Button onClick={onRefresh}>Try again</Button>} />
      ) : error ? (
        <Failed message={`${view.title} did not load. ${error}`} onRetry={onRefresh} />
      ) : !items ? (
        <Loading what={view.title} />
      ) : items.length === 0 ? (
        <p className="card-empty muted">{view.emptyMessage ?? 'No records are available in this view.'}</p>
      ) : (
        <div>
          {items.slice(0, expanded ? undefined : shortList).map((item, index) => {
            const path = recordPath(item.petId);
            return (
              <Row
                key={index}
                lead={<Icon of={icons[view.lens] ?? Heart} />}
                title={item.title}
                detail={[item.value, item.detail].filter(Boolean).join(' · ')}
              >
                {path && (
                  <a href={path} aria-label={`Open ${item.title}`} onClick={(event) => followLink(event, path, navigate)}>
                    Open
                  </a>
                )}
              </Row>
            );
          })}
        </div>
      )}
      {answer?.checkedAt && (
        <p className="muted small" role="status">
          {loading ? 'Refreshing…' : `Checked ${new Date(answer.checkedAt).toLocaleTimeString('en-US')}`}
        </p>
      )}
      <div className="actions">
        <LensLink path={sourcePath(view)} navigate={navigate}>
          {`Open ${view.lens}`}
        </LensLink>
        {items && items.length > shortList && (
          <Button kind="tertiary" aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>
            {expanded ? 'Show less' : `Show all (${items.length})`}
          </Button>
        )}
        {!error && (
          <Button kind="tertiary" disabled={loading} aria-label={`Refresh ${view.title}`} onClick={onRefresh}>
            Refresh
          </Button>
        )}
        {onPin && (
          <Button kind="tertiary" aria-pressed={pinned} aria-label={`Pin ${view.title}`} onClick={onPin}>
            <Icon of={Pin} />
            {pinned ? 'Unpin' : 'Pin to top'}
          </Button>
        )}
      </div>
    </section>
  );
}
