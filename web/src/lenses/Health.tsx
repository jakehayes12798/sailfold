import { comingUp, needsYou } from '@sailfold/shared/attention';
import { message, type GatewayClient } from '@sailfold/shared/client';
import type { View } from '@sailfold/shared/lensViews';
import { photoPeople, type PhotoPerson } from '@sailfold/shared/people';
import { useState, type ReactNode } from 'react';
import { Band, Failed, Needs } from '../components.tsx';
import { Switcher } from '../subjects.tsx';
import { useAnswer } from '../results.tsx';
import { useToolQuery } from '../useToolQuery.ts';
import { inWords } from './dates.ts';

// The server names the signed-in person's relationship "you".
const mine = (person?: PhotoPerson) => !person || person.relationship.toLowerCase() === 'you';

/** A view of the member's own records, asked about someone else. The Gateway decides what may be read. */
export function about(view: View, person?: PhotoPerson): View {
  if (mine(person)) return view;
  return {
    ...view,
    title: view.title.replace(/^My /, '').replace(/^./, (letter) => letter.toUpperCase()),
    args: { ...view.args, person: person!.name },
  };
}

/** The reminders in the header: what needs the chosen person now. Nothing is said until they are known. */
function Due({ gateway, view, now, refresh }: { gateway: GatewayClient; view: View; now: Date; refresh: number }) {
  const query = useToolQuery<unknown>(gateway, view.tool, view.args, answer, refresh);
  let due;
  try {
    if (query.items && !query.error) due = needsYou(query.items[0], now);
  } catch {
    return null; // The list of the same answer says what is wrong with it.
  }
  if (!due) return null;
  return (
    <>
      <h2>{!due.length ? 'Nothing needs you today' : due.length === 1 ? '1 needs you' : `${due.length} need you`}</h2>
      <Needs items={due.map((item) => ({ ...item, who: '' }))} />
    </>
  );
}

const answer = (data: unknown) => [data];

/** The Health Lens: whose records these are, what is due, then their reminders and records. */
export function Health({
  gateway,
  views,
  about: description,
  now,
  records,
  onPerson,
}: {
  gateway: GatewayClient;
  views: View[];
  about: string;
  now: Date;
  /** Draws one view as a list, the same way every Lens does. */
  records: (view: View, onRefresh?: () => void) => ReactNode;
  /** Runs when another person is chosen, so nothing opened for the last one stays on screen. */
  onPerson: () => void;
}) {
  return gateway.has('list_health_people') ? (
    <WithPeople gateway={gateway} views={views} about={description} now={now} records={records} onPerson={onPerson} />
  ) : (
    <For gateway={gateway} views={views} about={description} now={now} records={records} />
  );
}

type Shown = {
  gateway: GatewayClient;
  views: View[];
  about: string;
  now: Date;
  records: (view: View, onRefresh?: () => void) => ReactNode;
};

function WithPeople(props: Shown & { onPerson: () => void }) {
  const list = useAnswer(props.gateway, 'list_health_people');
  const [chosen, setChosen] = useState('');
  // Without the list, the member's own records are still shown, and the failure is said with a way to ask again.
  let people: PhotoPerson[] = [];
  let problem = list.error;
  try {
    if (list.items) people = photoPeople(list.items[0]);
  } catch (cause) {
    problem = message(cause);
  }
  const person = people.find((item) => item.id === chosen) ?? people.find(mine);
  return (
    <>
      {people.length > 1 && (
        <Switcher
          label="Whose records"
          list={people}
          current={person?.id ?? ''}
          gateway={props.gateway}
          onPick={(item) => {
            if (item.id !== person?.id) props.onPerson();
            setChosen(item.id);
          }}
        />
      )}
      <For {...props} person={person} />
      {problem && <Failed message={`Sailfold could not list whose records you can see. ${problem}`} onRetry={list.retry} />}
    </>
  );
}

function For({ gateway, views, about: description, now, records, person }: Shown & { person?: PhotoPerson }) {
  const shown = views.map((view) => about(view, person));
  // Asking the list again asks the header again too, so the two never disagree about what is due.
  const [refresh, setRefresh] = useState(0);
  const reminders = shown.find((view) => view.tool === 'get_health_reminders');
  return (
    <>
      <Band title="Health" context={mine(person) ? description : `Records for ${person!.name}`}>
        {reminders && <Due key={person?.id} gateway={gateway} view={reminders} now={now} refresh={refresh} />}
      </Band>
      {shown.map((view) => (
        <div key={`${view.tool}-${person?.id ?? ''}`}>
          {view.tool === 'get_health_reminders'
            ? records(comingUp(view, now), () => setRefresh((count) => count + 1))
            : records(inWords(view))}
        </div>
      ))}
    </>
  );
}
