import { dayName } from '@sailfold/shared/attention';
import { rows, type GatewayClient } from '@sailfold/shared/client';
import { petDetails } from '@sailfold/shared/petDetails';
import { Calendar, CircleAlert, Clock, type LucideIcon } from 'lucide-react';
import { useRef, useState } from 'react';
import { Band, Button, Chip, Empty, Failed, Icon, Loading, Needs, NoAccess, Note, dueWords, followLink } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { contentPath, photos } from '../photos/model.ts';
import { PetPhotos } from '../photos/Photos.tsx';
import { ProfilePhoto } from '../photos/ProfilePhoto.tsx';
import { useAnswer } from '../results.tsx';
import { useSend } from '../useSend.ts';
import { useToolQuery } from '../useToolQuery.ts';
import { byUrgency, care, levelOf, pets, switcherSplit, type Care, type Level, type Pet } from './petsModel.ts';
import { Records } from './Records.tsx';
import { lensPath } from './routes.ts';

type Open = (path: string) => void;

const within = { days: 30 };
const answerRows = (data: unknown) => rows(data) as unknown[];
const noReminders = { has: () => true, call: () => Promise.resolve([]) };

/** The profile photo of a pet at the size of a face, or its initial. Decorative: the name is written beside it. */
function Face({ gateway, pet }: { gateway: GatewayClient; pet: Pet }) {
  return gateway.has('list_attachments') ? (
    <Photo gateway={gateway} pet={pet} />
  ) : (
    <span className="face" aria-hidden="true">{pet.name.charAt(0).toUpperCase()}</span>
  );
}

function Photo({ gateway, pet }: { gateway: GatewayClient; pet: Pet }) {
  const list = useAnswer(gateway, 'list_attachments', { subjectId: pet.id });
  let id: string | undefined;
  try {
    if (list.items) id = photos(list.items[0]).find((photo) => photo.kind === 'profile')?.id;
  } catch {
    id = undefined; // The pet's page says what is wrong with its photo.
  }
  return (
    <span className="face" aria-hidden="true">
      {id ? <img src={contentPath(id)} alt="" /> : pet.name.charAt(0).toUpperCase()}
    </span>
  );
}

const markers: Record<Exclude<Level, 'none'>, LucideIcon> = { overdue: CircleAlert, today: Clock, soon: Calendar };

/** A reminder is marked done only after a second press, because nothing in Sailfold reopens it. */
function MarkDone({
  gateway,
  item,
  pet,
  onDone,
}: {
  gateway: GatewayClient;
  item: Care;
  pet: string;
  onDone: (said: string) => void;
}) {
  const [asking, setAsking] = useState(false);
  const { run, busy, problem } = useSend();
  const what = `${item.item} for ${pet}`;
  const done = () =>
    run(
      async () => {
        await gateway.call('complete_pet_care_reminder', { id: item.id });
        onDone(`${what} is marked done.`);
      },
      (cause) => `${what} was not marked done. ${cause}`,
    );
  if (!asking)
    return (
      <Button aria-label={`Mark done: ${what}`} onClick={() => setAsking(true)}>
        Mark done
      </Button>
    );
  return (
    <div className="confirm" role="group" aria-label={`Confirm ${what}`}>
      <p>Mark {what} done? The medical record does not change, and this cannot be undone here.</p>
      {problem && <Note tone="danger">{problem}</Note>}
      <div className="actions">
        <Button autoFocus disabled={busy} onClick={() => setAsking(false)}>
          Cancel
        </Button>
        <Button kind="primary" busy={busy} onClick={() => void done()}>
          {busy ? 'Saving…' : 'Confirm'}
        </Button>
      </div>
    </div>
  );
}

function Switcher({ list, current, level, gateway, open }: {
  list: Pet[];
  current: string;
  level: (pet: Pet) => Level;
  gateway: GatewayClient;
  open: Open;
}) {
  const popover = useRef<HTMLDivElement>(null);
  const { shown, hidden } = switcherSplit(list, current);
  const needs = (pet: Pet) => level(pet) === 'overdue' || level(pet) === 'today';
  const link = (pet: Pet) => {
    const path = lensPath('pets', pet.id);
    return (
      <a
        key={pet.id}
        href={path}
        aria-current={pet.id === current ? 'page' : undefined}
        onClick={(event) => {
          popover.current?.hidePopover?.();
          followLink(event, path, open);
        }}
      >
        <Face gateway={gateway} pet={pet} />
        <span>{pet.name}</span>
        {needs(pet) && (
          <>
            <span className="flag" aria-hidden="true">!</span>
            <span className="visually-hidden">, needs you</span>
          </>
        )}
      </a>
    );
  };
  return (
    <nav className="switcher" aria-label="Choose a pet">
      {shown.map(link)}
      {hidden.length > 0 && (
        <>
          <button type="button" className="button" popoverTarget="more-pets">
            +{hidden.length} more
            {hidden.some(needs) && (
              <>
                <span className="flag" aria-hidden="true">!</span>
                <span className="visually-hidden">, one needs you</span>
              </>
            )}
          </button>
          <div id="more-pets" className="more-pets" popover="auto" ref={popover}>
            {hidden.map(link)}
          </div>
        </>
      )}
    </nav>
  );
}

/**
 * The Pets Lens: everyone at once, or one pet. The order is set when the Lens opens, so nothing moves while the member
 * works, including after marking something done.
 */
export function Pets({
  gateway,
  petId,
  about,
  open,
  now,
}: {
  gateway: WebGateway;
  petId?: string;
  about: string;
  open: Open;
  now: Date;
}) {
  const list = useToolQuery<unknown>(gateway, 'list_pets', undefined, answerRows);
  const canRead = gateway.has('get_upcoming_due');
  const due = useToolQuery<unknown>(canRead ? gateway : noReminders, 'get_upcoming_due', within, answerRows);
  const [said, setSaid] = useState('');
  const [filter, setFilter] = useState('');
  const order = useRef<string[]>(undefined);

  let all: Pet[] = [];
  let reminders: Care[] = [];
  let problem = list.error;
  let dueProblem = due.error;
  try {
    if (list.items) all = pets(list.items);
    if (canRead && due.items) reminders = care(due.items, now);
  } catch (cause) {
    problem = cause instanceof Error ? cause.message : String(cause);
  }
  const known = canRead && !!due.items && !dueProblem;
  if (!order.current && list.items && (known || !canRead || dueProblem))
    order.current = byUrgency(all, reminders).map((pet) => pet.id);
  const place = (pet: Pet) => {
    const at = order.current?.indexOf(pet.id) ?? -1;
    return at < 0 ? Number.MAX_SAFE_INTEGER : at;
  };
  const ordered = [...all].sort((a, b) => place(a) - place(b) || a.name.localeCompare(b.name));
  const next = (pet: Pet) => reminders.find((item) => item.petId === pet.id);
  const level = (pet: Pet) => levelOf(next(pet));
  const named = (item: Care) => all.find((pet) => pet.id === item.petId)?.name ?? 'a pet';
  const marked = (text: string) => {
    setSaid(text);
    due.retry();
  };
  const action = (item: Care) =>
    item.id && gateway.has('complete_pet_care_reminder') ? (
      <MarkDone gateway={gateway} item={item} pet={named(item)} onDone={marked} />
    ) : undefined;
  const rowsFor = (items: Care[]) =>
    items.map((item) => ({
      key: item.id || `${item.petId}-${item.item}`,
      item: item.item,
      who: petId ? '' : named(item),
      dueOn: item.dueOn,
      daysOverdue: -item.days,
      action: action(item),
    }));

  if (petId) {
    const mine = reminders.filter((item) => item.petId === petId);
    const pet = all.find((item) => item.id === petId);
    const back = lensPath('pets');
    return (
      <>
        <a className="back" href={back} onClick={(event) => followLink(event, back, open)}>
          All pets
        </a>
        {ordered.length > 1 && <Switcher list={ordered} current={petId} level={level} gateway={gateway} open={open} />}
        <Band title={pet?.name ?? 'Pet'} context={pet?.detail}>
          {said && <Note tone="success">{said}</Note>}
          {dueProblem && <Failed message={`Care reminders did not load. ${dueProblem}`} onRetry={due.retry} />}
          {known &&
            (mine.length ? (
              <>
                <h2>Care, in order</h2>
                <Needs items={rowsFor(mine)} />
              </>
            ) : (
              <p>Nothing is due in the next 30 days.</p>
            ))}
        </Band>
        {gateway.has('get_pet_record') ? (
          <>
            {gateway.has('list_attachments') && <ProfilePhoto key={`profile-${petId}`} gateway={gateway} subjectId={petId} />}
            <Records key={petId} gateway={gateway} view={petDetails(petId)} open={open} />
            {gateway.has('list_attachments') && <PetPhotos key={`photos-${petId}`} gateway={gateway} petId={petId} />}
          </>
        ) : (
          <NoAccess />
        )}
      </>
    );
  }

  const needing = reminders.filter((item) => item.days <= 0);
  const matching = ordered.filter((pet) => pet.name.toLowerCase().includes(filter.trim().toLowerCase()));
  const header = (
    <Band title="Pets" context={about}>
      {said && <Note tone="success">{said}</Note>}
      {canRead && dueProblem && <Failed message={`Care reminders did not load. ${dueProblem}`} onRetry={due.retry} />}
      {known && (
        <>
          <h2>{!needing.length ? 'Nothing needs you today' : needing.length === 1 ? '1 needs you' : `${needing.length} need you`}</h2>
          <Needs items={rowsFor(needing.slice(0, 3))} />
          {needing.length > 3 && <p className="muted">and {needing.length - 3} more</p>}
        </>
      )}
      {canRead && !due.items && !dueProblem && <Loading what="care reminders" />}
    </Band>
  );
  const instead = list.denied ? (
    <NoAccess />
  ) : problem ? (
    <Failed message={`Household pets did not load. ${problem}`} onRetry={list.retry} />
  ) : !list.items ? (
    <Loading what="household pets" />
  ) : !all.length ? (
    <Empty title="No pets yet">Pets added to your household appear here.</Empty>
  ) : undefined;
  if (instead)
    return (
      <>
        {header}
        {instead}
      </>
    );
  return (
    <>
      {header}
      {all.length > 12 && (
        <label className="field">
          <span>Find a pet by name</span>
          <input type="search" value={filter} autoComplete="off" onChange={(event) => setFilter(event.target.value)} />
        </label>
      )}
      {!matching.length && <p className="muted">No pet’s name matches. Clear the search to see them all.</p>}
      <ul className="subjects" aria-label="Household pets">
        {matching.map((pet) => {
          const item = next(pet);
          const state = level(pet);
          const path = lensPath('pets', pet.id);
          return (
            <li key={pet.id} className={`subject subject-${state}`}>
              {state !== 'none' && (
                <span className="marker">
                  <Icon of={markers[state]} />
                </span>
              )}
              <Face gateway={gateway} pet={pet} />
              <h2>
                <a href={path} onClick={(event) => followLink(event, path, open)}>
                  {pet.name}
                </a>
              </h2>
              <p className="muted small">{pet.detail}</p>
              {known &&
                (item && state !== 'none' ? (
                  <>
                    <Chip tone={state === 'soon' ? 'neutral' : 'attention'}>
                      <Icon of={markers[state]} />
                      {state === 'soon' ? `Due ${dayName(item.dueOn)}` : dueWords(-item.days)}
                    </Chip>
                    <p className="small">{item.item}</p>
                  </>
                ) : (
                  <p className="muted small">Nothing due in 30 days</p>
                ))}
            </li>
          );
        })}
      </ul>
    </>
  );
}
