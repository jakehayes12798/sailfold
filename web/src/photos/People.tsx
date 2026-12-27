import { message } from '@sailfold/shared/client';
import { photoPeople, type PhotoPerson } from '@sailfold/shared/people';
import { UserRound } from 'lucide-react';
import { Failed, Loading, NoAccess, PageHeader } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { useAnswer } from '../results.tsx';
import { ProfilePhoto } from './ProfilePhoto.tsx';

/** The Household page: the profile photo of each person the member may see. */
export function People({ gateway }: { gateway: WebGateway }) {
  return (
    <>
      <PageHeader title="Household" context="Profile photos of you and the people whose records you can see." />
      {gateway.has('list_health_people') && gateway.has('list_attachments') ? <List gateway={gateway} /> : <NoAccess />}
      <p className="muted">Sharing and the other household settings are not in the web app yet.</p>
    </>
  );
}

function List({ gateway }: { gateway: WebGateway }) {
  const answer = useAnswer(gateway, 'list_health_people');
  let people: PhotoPerson[] | undefined;
  let error = answer.error;
  try {
    if (answer.items) people = photoPeople(answer.items[0]);
  } catch (cause) {
    error = message(cause);
  }
  if (error) return <Failed message={`The people in your household could not load. ${error}`} onRetry={answer.retry} />;
  if (!people) return <Loading what="your household" />;
  if (!people.length)
    return <p className="muted">Your sign-in is not linked to a person yet. Ask the household administrator to link it.</p>;
  return (
    <>
      {people.map((person) => (
        <section key={person.id} className="person">
          <h2>{person.name}</h2>
          {person.relationship && <p className="muted small">{person.relationship}</p>}
          <ProfilePhoto gateway={gateway} subjectId={person.id} name={person.name} icon={UserRound} canManage={person.canManage} />
        </section>
      ))}
    </>
  );
}
