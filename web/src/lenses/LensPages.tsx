import { capability } from '@sailfold/shared/capabilities';
import type { GatewayClient } from '@sailfold/shared/client';
import { available, type View } from '@sailfold/shared/lensViews';
import { petDetails } from '@sailfold/shared/petDetails';
import { HeartPulse, PawPrint, Wallet, type LucideIcon } from 'lucide-react';
import { useState } from 'react';
import { Button, Chip, Empty, Failed, Icon, Loading, NoAccess, PageHeader, followLink } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import type { Connection } from '../pages.tsx';
import type { Target } from '../photos/model.ts';
import { PetPhotos, RecordPhotos } from '../photos/Photos.tsx';
import { ProfilePhoto } from '../photos/ProfilePhoto.tsx';
import { recordingsPath } from '../routes.ts';
import { actionsFor } from './Actions.tsx';
import { Records, type Columns } from './Records.tsx';
import { lensPath, lensRoute, lenses, type Lens } from './routes.ts';
import './lenses.css';

const icons: Record<Lens['id'], LucideIcon> = { health: HeartPulse, finance: Wallet, pets: PawPrint };

const due: Columns = { title: 'Reminder', detail: 'For', value: 'Status and due date' };

// Headings for what each shared view puts in a row. A view without an entry is shown as a list.
const columns: Record<string, Columns> = {
  get_health_reminders: due,
  get_upcoming_due: due,
  search_health_records: { title: 'Record', detail: 'Date, type and source', value: 'Status' },
  list_finance_accounts: { title: 'Account', detail: 'Institution and freshness', value: 'Balance' },
  list_pets: { title: 'Pet', detail: 'Species, breed and status' },
};

/** What a Lens does elsewhere in Sailfold and not here. The capability matrix says why. */
export const elsewhere: Record<Lens['id'], readonly string[]> = {
  health: ['health-connect-sync'],
  finance: [],
  pets: ['pet-hosted-ask'],
};

type Open = (path: string) => void;

/** The views of a Lens that the Gateway offered this member. */
function offeredViews(gateway: GatewayClient, lens: Lens): View[] {
  return available(gateway).filter((view) => view.lens === lens.name);
}

function NotHere({ lens }: { lens: Lens }) {
  const missing = elsewhere[lens.id].flatMap((id) => {
    const { title, support } = capability(id);
    // A capability that reaches the web later leaves the list by itself; the lenses test then asks for its id to go too.
    return support.web.status === 'available' ? [] : [{ id, title, reason: support.web.reason }];
  });
  if (!missing.length) return null;
  return (
    <section className="not-here">
      <h2>Not in the web app</h2>
      <ul>
        {missing.map(({ id, title, reason }) => (
          <li key={id}>
            <strong>{title}.</strong> <span className="muted">{reason}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

function Catalog({ gateway, open }: { gateway: GatewayClient; open: Open }) {
  return (
    <>
      <PageHeader title="Lenses" context="Each Lens shows one part of your household’s information." />
      <ul className="catalog">
        {lenses.map((lens) => {
          const views = offeredViews(gateway, lens);
          const path = lensPath(lens.id);
          return (
            <li key={lens.id}>
              <span className="tile">
                <Icon of={icons[lens.id]} />
              </span>
              <h2>
                {views.length ? (
                  <a href={path} onClick={(event) => followLink(event, path, open)}>
                    {lens.name}
                  </a>
                ) : (
                  lens.name
                )}
              </h2>
              <p>{lens.about}</p>
              {views.length ? (
                <p className="muted small">{views.map((view) => view.title).join(' · ')}</p>
              ) : (
                <Chip>Not available to your account</Chip>
              )}
            </li>
          );
        })}
      </ul>
    </>
  );
}

function PetPanel({ gateway, petId, open }: { gateway: WebGateway; petId: string; open: Open }) {
  const back = lensPath('pets');
  return (
    <div className="detail">
      <a className="back" href={back} onClick={(event) => followLink(event, back, open)}>
        Close pet details
      </a>
      {gateway.has('list_attachments') && gateway.has('get_pet_record') && (
        <ProfilePhoto key={`profile-${petId}`} gateway={gateway} subjectId={petId} />
      )}
      {gateway.has('get_pet_record') ? (
        <Records gateway={gateway} view={petDetails(petId)} open={open} />
      ) : (
        <NoAccess />
      )}
      {gateway.has('list_attachments') && gateway.has('get_pet_record') && (
        <PetPhotos key={`photos-${petId}`} gateway={gateway} petId={petId} />
      )}
    </div>
  );
}

function LensPage({ gateway, lens, petId, open }: { gateway: WebGateway; lens: Lens; petId?: string; open: Open }) {
  const views = offeredViews(gateway, lens);
  const actions = actionsFor(gateway, lens.id);
  const current = petId ? lensPath('pets', petId) : undefined;
  const all = lensPath();
  // The record whose photos and videos are open.
  const [photos, setPhotos] = useState<Target>();
  return (
    <>
      <a className="back" href={all} onClick={(event) => followLink(event, all, open)}>
        All Lenses
      </a>
      <PageHeader title={lens.name} context={lens.about} />
      {lens.id !== 'finance' && gateway.has('list_call_recordings') && (
        <a href={recordingsPath} onClick={(event) => followLink(event, recordingsPath, open)}>
          Call recordings
        </a>
      )}
      <div className={petId ? 'lens-split lens-split-open' : 'lens-split'}>
        <div className="overview">
          {!views.length && !actions.length && !petId && <NoAccess />}
          {views.map((view) => (
            <Records
              key={view.tool}
              gateway={gateway}
              view={view}
              columns={columns[view.tool]}
              filterable
              current={current}
              action={(item) => {
                const record = item.photos;
                if (!record || !gateway.has('list_attachments')) return null;
                const label = [item.title, item.detail].filter(Boolean).join(' · ');
                return (
                  <Button kind="tertiary" aria-label={`Photos and videos for ${label}`} onClick={() => setPhotos({ ...record, label })}>
                    Photos and videos
                  </Button>
                );
              }}
              link={(item) =>
                item.petId && gateway.has('get_pet_record') && lensPath('pets', item.petId) !== lensPath('pets')
                  ? lensPath('pets', item.petId)
                  : undefined
              }
              open={open}
            />
          ))}
          {photos && (
            <>
              <RecordPhotos key={photos.recordId} gateway={gateway} target={photos} />
              <Button kind="tertiary" onClick={() => setPhotos(undefined)}>
                Close photos and videos
              </Button>
            </>
          )}
          {actions}
          <NotHere lens={lens} />
        </div>
        {petId && <PetPanel gateway={gateway} petId={petId} open={open} />}
      </div>
    </>
  );
}

/** Everything under /dashboard/lenses. */
export function Lenses({
  path,
  connection,
  onReconnect,
  navigate,
}: {
  path: string;
  connection: Connection;
  onReconnect: () => void;
  navigate: Open;
}) {
  const route = lensRoute(path);
  const gateway = connection.ready ? connection.gateway : undefined;

  // A link inside the explorer keeps the filters typed so far, so opening a pet does not clear the list beside it.
  const open: Open = (to) => {
    const state: unknown = history.state;
    navigate(to);
    history.replaceState(state, '');
  };

  return (
    <div className="lenses">
      {!route ? (
        <>
          <PageHeader title="Page not found" />
          <Empty title="There is nothing at this address">Choose Lenses from the menu.</Empty>
        </>
      ) : connection.problem ? (
        <>
          <PageHeader title={route.lens?.name ?? 'Lenses'} />
          <Failed message={connection.problem} onRetry={onReconnect} retry="Reconnect" />
        </>
      ) : !gateway ? (
        <>
          <PageHeader title={route.lens?.name ?? 'Lenses'} />
          <Loading what="your household data" />
        </>
      ) : route.lens ? (
        <LensPage key={route.lens.id} gateway={gateway} lens={route.lens} petId={route.petId} open={open} />
      ) : (
        <Catalog gateway={gateway} open={open} />
      )}
    </div>
  );
}
