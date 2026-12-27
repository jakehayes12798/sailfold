import { message } from '@sailfold/shared/client';
import { PawPrint, type LucideIcon } from 'lucide-react';
import { useRef, useState, type FormEvent } from 'react';
import { Button, Failed, Icon, Note } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { useAnswer } from '../results.tsx';
import { contentPath, photoAccept, photoRejection, photos, type Photo } from './model.ts';
import './photos.css';

/**
 * The one profile photo of a pet or person, with set, replace and remove. The Gateway checks every request; a refused
 * replacement leaves the previous photo in place.
 */
export function ProfilePhoto({
  gateway,
  subjectId,
  name,
  icon = PawPrint,
  canManage = true,
}: {
  gateway: WebGateway;
  subjectId: string;
  /** Whose photo it is, where a page shows more than one. */
  name?: string;
  /** Shown when there is no photo. */
  icon?: LucideIcon;
  /** False when the member may only look. */
  canManage?: boolean;
}) {
  const [refresh, setRefresh] = useState(0);
  const [file, setFile] = useState<File>();
  const [problem, setProblem] = useState('');
  const [done, setDone] = useState('');
  const [sending, setSending] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [broken, setBroken] = useState('');
  const input = useRef<HTMLInputElement>(null);
  const busy = useRef(false);
  const list = useAnswer(gateway, 'list_attachments', { subjectId }, refresh);
  const write = canManage && gateway.has('set_attachment_caption');
  const label = name ? `Profile photo of ${name}` : 'Profile photo';

  let current: Photo | undefined;
  let error = list.error;
  try {
    if (list.items) current = photos(list.items[0]).find((photo) => photo.kind === 'profile');
  } catch (cause) {
    error = message(cause);
  }

  async function change(work: () => Promise<string>, failed: string) {
    if (busy.current) return;
    busy.current = true;
    setSending(true);
    setProblem('');
    setDone('');
    try {
      setDone(await work());
      setFile(undefined);
      setRemoving(false);
      if (input.current) input.current.value = '';
    } catch (cause) {
      setProblem(`${failed} ${message(cause)}`);
    } finally {
      busy.current = false;
      setSending(false);
      setRefresh((count) => count + 1);
    }
  }

  function send(event: FormEvent) {
    event.preventDefault();
    const refused = file ? photoRejection(file) : 'Choose a photo first.';
    if (refused || !file) {
      setProblem(refused ?? '');
      return;
    }
    void change(async () => {
      await gateway.upload(file, { kind: 'profile', recordId: subjectId });
      return 'Profile photo saved.';
    }, 'The profile photo was not confirmed as saved, so the previous one is kept unless the page shows the new one.');
  }

  const shown = current && current.id !== broken ? current : undefined;
  return (
    <section className="profile-photo" aria-label={label}>
      {shown ? (
        <img src={contentPath(shown.id)} alt={label} onError={() => setBroken(shown.id)} />
      ) : (
        <div className="profile-photo-empty">
          <Icon of={icon} />
          <span className="small">
            {current ? 'This photo cannot be shown here' : list.items || error ? 'No profile photo' : 'Loading photo…'}
          </span>
        </div>
      )}
      <div className="profile-photo-controls">
        {done && <Note tone="success">{done}</Note>}
        {error && <Failed message={`The profile photo could not load. ${error}`} onRetry={list.retry} />}
        {write && !error && (
          <form onSubmit={send} noValidate>
            <label className="field">
              <span>{current ? 'Replace profile photo' : 'Choose a profile photo'}</span>
              <input
                ref={input}
                type="file"
                accept={photoAccept}
                disabled={sending}
                onChange={(event) => {
                  const chosen = event.target.files?.[0];
                  setFile(chosen);
                  setDone('');
                  setProblem(chosen ? (photoRejection(chosen) ?? '') : '');
                }}
              />
            </label>
            {file && (
              <button type="submit" className="button button-primary" disabled={sending}>
                {sending ? 'Saving…' : 'Save profile photo'}
              </button>
            )}
          </form>
        )}
        {problem && <Note tone="danger">{problem}</Note>}
        {write && current && !removing && (
          <Button kind="tertiary" disabled={sending} onClick={() => setRemoving(true)}>
            Remove profile photo
          </Button>
        )}
        {removing && current && (
          <div className="review">
            <p>Remove this profile photo from Sailfold? The file on your computer or phone is not changed.</p>
            <div className="actions">
              <Button disabled={sending} onClick={() => setRemoving(false)}>
                Keep it
              </Button>
              <Button
                kind="destructive"
                disabled={sending}
                onClick={() =>
                  void change(async () => {
                    await gateway.call('remove_attachment', { attachmentId: current.id });
                    return 'Profile photo removed.';
                  }, 'The profile photo was not removed.')
                }
              >
                Remove photo
              </Button>
            </div>
          </div>
        )}
      </div>
    </section>
  );
}
