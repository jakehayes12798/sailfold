import { message } from '@sailfold/shared/client';
import { useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react';
import { Button, ButtonLink, Failed, Loading, Note } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { useAnswer } from '../results.tsx';
import {
  accept,
  contentPath,
  isVideo,
  maxCaption,
  photos,
  rejection,
  targetLabel,
  targets,
  viewPath,
  type Photo,
  type Target,
} from './model.ts';
import './photos.css';

/** The photos and videos attached to a pet and its records. */
export function PetPhotos({ gateway, petId }: { gateway: WebGateway; petId: string }) {
  const record = useAnswer(gateway, 'get_pet_record', { petId, full: true });
  let choices: Target[] = [];
  let unreadable = '';
  try {
    if (record.items) choices = targets(record.items[0], petId);
  } catch (cause) {
    unreadable = message(cause);
  }
  return (
    <Gallery
      gateway={gateway}
      query={{ subjectId: petId }}
      choices={choices}
      error={unreadable}
      empty="No photos or videos are attached to this pet or its records."
      waiting={
        record.error ? (
          <Failed message={`Photos and videos cannot be added until the pet record loads. ${record.error}`} onRetry={record.retry} />
        ) : (
          <Loading what="the pet record" />
        )
      }
    />
  );
}

/** The photos and videos attached to one record, such as a health record or a call recording. */
export function RecordPhotos({ gateway, target }: { gateway: WebGateway; target: Target }) {
  return (
    <Gallery
      gateway={gateway}
      query={{ recordId: target.recordId }}
      choices={[target]}
      title={`Photos and videos · ${target.label}`}
      empty="No photos or videos are attached to this record."
    />
  );
}

/**
 * Attached photos and videos with upload, caption and removal. The Gateway checks every request; the controls only follow the
 * tools it listed, so a read-only account sees them and nothing to change them with.
 */
function Gallery({
  gateway,
  query,
  choices,
  title = 'Photos and videos',
  empty,
  error: unreadable = '',
  waiting,
}: {
  gateway: WebGateway;
  query: { subjectId: string } | { recordId: string };
  /** What an upload can be attached to. */
  choices: Target[];
  title?: string;
  empty: string;
  error?: string;
  /** Shown in place of the upload form while there is nothing to attach to. */
  waiting?: ReactNode;
}) {
  const [refresh, setRefresh] = useState(0);
  const [done, setDone] = useState('');
  const list = useAnswer(gateway, 'list_attachments', query, refresh);
  const heading = useRef<HTMLHeadingElement>(null);
  const write = gateway.has('set_attachment_caption');

  let all: Photo[] | undefined;
  let error = unreadable || list.error;
  try {
    // The profile photo has its own place above the record.
    if (list.items) all = photos(list.items[0]).filter((photo) => photo.kind !== 'profile');
  } catch (cause) {
    error = message(cause);
  }

  function changed(outcome: string) {
    setDone(outcome);
    setRefresh((count) => count + 1);
  }

  return (
    <section className="pet-photos" aria-label={title}>
      <h2 tabIndex={-1} ref={heading}>
        {title}
      </h2>
      {done && <Note tone="success">{done}</Note>}
      {write &&
        (choices.length ? (
          <Upload gateway={gateway} choices={choices} onStart={() => setDone('')} onAdded={changed} onFailed={list.retry} />
        ) : (
          waiting
        ))}
      {list.denied ? (
        <Note tone="attention">Your account cannot see these photos and videos.</Note>
      ) : error ? (
        <Failed message={`Photos and videos could not load. ${error}`} onRetry={list.retry} />
      ) : !all ? (
        <Loading what="photos and videos" />
      ) : !all.length ? (
        <p className="muted">{empty}</p>
      ) : (
        <ul className="photo-grid">
          {all.map((photo) => (
            <PhotoCard
              key={photo.id}
              gateway={gateway}
              photo={photo}
              attachedTo={targetLabel(photo, choices)}
              write={write}
              onCaptioned={() => changed('Caption saved.')}
              onRemoved={() => {
                changed(`${photo.contentType.startsWith('video/') ? 'Video' : 'Photo'} removed.`);
                // The card and its button are about to leave, so the keyboard goes to the section.
                heading.current?.focus();
              }}
            />
          ))}
        </ul>
      )}
    </section>
  );
}

function Upload({
  gateway,
  choices,
  onStart,
  onAdded,
  onFailed,
}: {
  gateway: WebGateway;
  choices: Target[];
  onStart: () => void;
  onAdded: (outcome: string) => void;
  onFailed: () => void;
}) {
  const [to, setTo] = useState(0);
  const [file, setFile] = useState<File>();
  const [caption, setCaption] = useState('');
  const [problem, setProblem] = useState('');
  const [sending, setSending] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const busy = useRef(false);
  const target = choices[to] ?? choices[0];
  const noun = file && isVideo(file) ? 'video' : 'photo';
  const Noun = noun === 'video' ? 'Video' : 'Photo';

  async function send(event: FormEvent) {
    event.preventDefault();
    if (busy.current) return;
    onStart();
    const refused = file ? rejection(file) : 'Choose a photo or video first.';
    if (refused || !file) {
      setProblem(refused ?? '');
      return;
    }
    busy.current = true;
    setSending(true);
    setProblem('');
    try {
      const already = await gateway.upload(file, {
        kind: target.kind,
        recordId: target.recordId,
        caption: caption.trim() || undefined,
      });
      setFile(undefined);
      setCaption('');
      if (input.current) input.current.value = '';
      onAdded(already ? `That ${noun} is already attached to ${target.label}. Nothing was added.` : `${Noun} added.`);
    } catch (cause) {
      // The file and caption stay, so the member can try again.
      setProblem(`The ${noun} was not confirmed as added. ${message(cause)} Retrying is safe: the same ${noun} is not added twice.`);
      onFailed();
    } finally {
      busy.current = false;
      setSending(false);
    }
  }

  return (
    <form className="photo-upload" aria-label="Add a photo or video" onSubmit={(event) => void send(event)} noValidate>
      {choices.length > 1 && (
        <label className="field">
          <span>Attach to</span>
          <select value={to} disabled={sending} onChange={(event) => setTo(Number(event.target.value))}>
            {choices.map((choice, index) => (
              <option key={`${choice.kind}-${choice.recordId}`} value={index}>
                {choice.label}
              </option>
            ))}
          </select>
        </label>
      )}
      <label className="field">
        <span>Photo or video</span>
        <input
          ref={input}
          type="file"
          accept={accept}
          disabled={sending}
          onChange={(event) => {
            const chosen = event.target.files?.[0];
            setFile(chosen);
            setProblem(chosen ? (rejection(chosen) ?? '') : '');
          }}
        />
      </label>
      <label className="field">
        <span>Caption (optional)</span>
        <input
          type="text"
          value={caption}
          maxLength={maxCaption}
          disabled={sending}
          autoComplete="off"
          onChange={(event) => setCaption(event.target.value)}
        />
      </label>
      <p className="muted small">
        Photos: JPEG, PNG, WebP or HEIC, up to 50 MB. Videos: MP4, MOV, 3GP or WebM, up to 500 MB; keep this page open while
        one uploads. Sailfold keeps its own copy, including any location the file records.
      </p>
      {problem && <Note tone="danger">{problem}</Note>}
      <button type="submit" className="button button-primary" disabled={sending}>
        {sending ? 'Uploading…' : `Add ${noun}`}
      </button>
    </form>
  );
}

type Mode = 'view' | 'caption' | 'remove';

function PhotoCard({
  gateway,
  photo,
  attachedTo,
  write,
  onCaptioned,
  onRemoved,
}: {
  gateway: WebGateway;
  photo: Photo;
  attachedTo: string;
  write: boolean;
  onCaptioned: () => void;
  onRemoved: () => void;
}) {
  const [mode, setMode] = useState<Mode>('view');
  const [draft, setDraft] = useState('');
  const [problem, setProblem] = useState('');
  const [saving, setSaving] = useState(false);
  const panel = useRef<HTMLFormElement>(null);
  const busy = useRef(false);
  const name = photo.caption || photo.fileName;
  const video = photo.contentType.startsWith('video/');
  const noun = video ? 'video' : 'photo';

  useEffect(() => panel.current?.querySelector<HTMLElement>('input, button')?.focus(), [mode]);

  async function change(tool: string, args: Record<string, string>, failed: string, succeeded: () => void) {
    if (busy.current) return;
    busy.current = true;
    setSaving(true);
    setProblem('');
    try {
      await gateway.call(tool, args);
      setMode('view');
      succeeded();
    } catch (cause) {
      setProblem(`${failed} ${message(cause)}`);
    } finally {
      busy.current = false;
      setSaving(false);
    }
  }

  function save(event: FormEvent) {
    event.preventDefault();
    const caption = draft.trim();
    void change(
      'set_attachment_caption',
      { attachmentId: photo.id, ...(caption ? { caption } : {}) },
      'The caption was not saved.',
      onCaptioned,
    );
  }

  function remove(event: FormEvent) {
    event.preventDefault();
    void change('remove_attachment', { attachmentId: photo.id }, `The ${noun} was not removed.`, onRemoved);
  }

  const open = (next: Mode) => {
    setProblem('');
    setDraft(photo.caption);
    setMode(next);
  };

  return (
    <li className="photo">
      {video ? <Video photo={photo} /> : <Picture photo={photo} />}
      {photo.caption && <p className="photo-caption">{photo.caption}</p>}
      <p className="muted small">
        {attachedTo} · {photo.fileName}
        {photo.addedAt && ` · Added ${new Date(photo.addedAt).toLocaleDateString()}`}
      </p>
      {mode === 'view' && (
        <div className="actions">
          <ButtonLink kind="tertiary" href={contentPath(photo.id)} download={photo.fileName}>
            Download<span className="visually-hidden"> {name}</span>
          </ButtonLink>
          {write && (
            <>
              <Button kind="tertiary" aria-label={`Edit caption of ${name}`} onClick={() => open('caption')}>
                Edit caption
              </Button>
              <Button kind="tertiary" aria-label={`Remove ${name}`} onClick={() => open('remove')}>
                Remove
              </Button>
            </>
          )}
        </div>
      )}
      {mode === 'caption' && (
        <form className="review" aria-label={`Caption of ${name}`} ref={panel} onSubmit={save}>
          <label className="field">
            <span>Caption</span>
            <input type="text" value={draft} maxLength={maxCaption} autoComplete="off" onChange={(event) => setDraft(event.target.value)} />
          </label>
          {problem && <Note tone="danger">{problem}</Note>}
          <div className="actions">
            <button type="submit" className="button button-primary" disabled={saving}>
              {saving ? 'Saving…' : 'Save caption'}
            </button>
            <Button disabled={saving} onClick={() => open('view')}>
              Cancel
            </Button>
          </div>
        </form>
      )}
      {mode === 'remove' && (
        <form className="review" aria-label={`Remove ${name}`} ref={panel} onSubmit={remove}>
          <p>
            Remove this {noun} from Sailfold? The file on your computer or phone is not changed. A backup made earlier may
            still hold a copy.
          </p>
          {problem && <Note tone="danger">{problem}</Note>}
          <div className="actions">
            <Button disabled={saving} onClick={() => open('view')}>
              Keep it
            </Button>
            <button type="submit" className="button button-destructive" disabled={saving}>
              {saving ? 'Removing…' : `Remove ${noun}`}
            </button>
          </div>
        </form>
      )}
    </li>
  );
}

/** The browser's own player, which asks for the parts it needs as it plays and seeks. */
function Video({ photo }: { photo: Photo }) {
  const [failed, setFailed] = useState(false);
  if (failed)
    return (
      <Failed
        message="This video could not be played here. Your sign-in or access may have ended, or this browser cannot play the format. Try again, or download it."
        onRetry={() => setFailed(false)}
      />
    );
  return (
    <video
      src={contentPath(photo.id)}
      controls
      playsInline
      preload="metadata"
      aria-label={photo.caption || `Video ${photo.fileName}`}
      onError={() => setFailed(true)}
    />
  );
}

/** The picture itself, or what to do when this browser cannot show it. Most desktop browsers cannot show HEIC. */
function Picture({ photo }: { photo: Photo }) {
  const [failed, setFailed] = useState(false);
  const [attempt, setAttempt] = useState(0);
  if (failed)
    return photo.contentType === 'image/heic' ? (
      <Note>This browser cannot show HEIC photos. Download it to view it, or open Sailfold in Safari.</Note>
    ) : (
      <Failed
        message="This photo could not be shown. Your sign-in or access may have ended, or the Gateway could not read it."
        onRetry={() => {
          setFailed(false);
          setAttempt((count) => count + 1);
        }}
      />
    );
  return (
    <a href={viewPath(photo.id)} target="_blank" rel="noopener">
      {/* The Gateway accepts this read from an image element only when this site asks for it. */}
      <img
        key={attempt}
        src={contentPath(photo.id)}
        alt={photo.caption || `Photo ${photo.fileName}`}
        loading="lazy"
        onError={() => setFailed(true)}
      />
    </a>
  );
}
