import { message } from '@sailfold/shared/client';
import { SkipBack, SkipForward } from 'lucide-react';
import { useEffect, useState, type SyntheticEvent } from 'react';
import { Button, Empty, Failed, Icon, Loading, NoAccess, Note, PageHeader } from '../components.tsx';
import type { WebGateway } from '../gateway.ts';
import { RecordPhotos } from '../photos/Photos.tsx';
import { useAnswer } from '../results.tsx';
import { audioPath, listLimit, matching, neighbors, recordings, type Recording } from './model.ts';
import './recordings.css';

/**
 * Call recordings and their player. The list and the audio are both checked by the Gateway on each request; nothing is kept
 * after the page is left. There is deliberately no audio upload, delete, share, transcript or
 * download here; the selected recording's details take photos and videos.
 */
export function Recordings({ gateway }: { gateway: WebGateway }) {
  const header = <PageHeader title="Recordings" context="Phone calls saved for people and pets you can access." />;
  return (
    <div className="recordings">
      {header}
      {gateway.has('list_call_recordings') ? <Library gateway={gateway} /> : <NoAccess />}
    </div>
  );
}

function Library({ gateway }: { gateway: WebGateway }) {
  const query = useAnswer(gateway, 'list_call_recordings', { limit: listLimit });
  const [text, setText] = useState('');
  const [subject, setSubject] = useState('');
  const [selected, setSelected] = useState<string>();

  let all: Recording[] | undefined;
  let error = query.error;
  try {
    if (query.items) all = recordings(query.items[0]);
  } catch (cause) {
    error = message(cause);
  }

  // A recording that left the list (deleted, or its share revoked) stops being shown and played.
  const current = all?.find((item) => item.id === selected);
  useEffect(() => {
    if (all && selected && !current) setSelected(undefined);
  }, [all, selected, current]);

  if (query.denied) return <NoAccess action={<Button onClick={query.retry}>Try again</Button>} />;
  if (error) return <Failed message={`Call recordings could not load. ${error}`} onRetry={query.retry} />;
  if (!all) return <Loading what="call recordings" />;
  if (!all.length)
    return (
      <Empty title="No call recordings yet" action={<Button onClick={query.retry}>Refresh</Button>}>
        Share a call recording to Sailfold from the Android app, or ask the household administrator to import one.
        Recordings you are allowed to play appear here.
      </Empty>
    );

  const queue = matching(all, text, subject);
  const subjects = [...new Set(all.map((item) => item.subject))].sort();
  return (
    <>
      <div className="recording-filters">
        <label className="field">
          <span>Filter recordings</span>
          <input type="search" value={text} onChange={(event) => setText(event.target.value)} autoComplete="off" />
        </label>
        <label className="field">
          <span>Person or pet</span>
          <select value={subject} onChange={(event) => setSubject(event.target.value)}>
            <option value="">Everyone</option>
            {subjects.map((name) => (
              <option key={name}>{name}</option>
            ))}
          </select>
        </label>
        <Button kind="tertiary" onClick={query.retry} disabled={query.loading}>
          {query.loading ? 'Refreshing…' : 'Refresh'}
        </Button>
      </div>
      {all.length >= listLimit && <Note>Showing the newest {listLimit} recordings. Older ones are not listed here.</Note>}
      {queue.length === 0 ? (
        <p className="muted" role="status">
          Nothing matches those filters. Clear them to see everything loaded.
        </p>
      ) : (
        // The details follow their row, so a narrow page opens them in place. A wide page moves them beside the list.
        <ul className="recording-list" style={{ gridTemplateRows: `repeat(${queue.length}, auto) 1fr` }}>
          {queue.map((item) => (
            <Row
              key={item.id}
              item={item}
              selected={item.id === selected}
              gateway={gateway}
              onSelect={() => setSelected(item.id)}
            />
          ))}
        </ul>
      )}
      {current && <Player item={current} queue={queue} onSelect={setSelected} onFailed={query.retry} />}
    </>
  );
}

function Row({
  gateway,
  item,
  selected,
  onSelect,
}: {
  gateway: WebGateway;
  item: Recording;
  selected: boolean;
  onSelect: () => void;
}) {
  return (
    <>
      <li className="recording">
        <button type="button" aria-current={selected ? 'true' : undefined} onClick={onSelect}>
          <strong>{item.title}</strong>
          <span className="muted small">{item.detail}</span>
        </button>
      </li>
      {selected && (
        <li className="recording-facts">
          <h2>{item.title}</h2>
          <dl>
            {item.facts.map(([label, value]) => (
              <div key={label}>
                <dt className="muted small">{label}</dt>
                <dd>{value}</dd>
              </div>
            ))}
          </dl>
          {gateway.has('list_attachments') && (
            <RecordPhotos key={item.id} gateway={gateway} target={{ kind: 'call_recording', recordId: item.id, label: item.title }} />
          )}
        </li>
      )}
    </>
  );
}

function Player({
  item,
  queue,
  onSelect,
  onFailed,
}: {
  item: Recording;
  queue: Recording[];
  onSelect: (id: string) => void;
  onFailed: () => void;
}) {
  const [problem, setProblem] = useState<{ id: string; text: string }>();
  const [attempt, setAttempt] = useState(0);
  const { previous, next } = neighbors(queue, item.id);

  function failed(event: SyntheticEvent<HTMLAudioElement>) {
    const type = item.contentType;
    const unsupported = type && event.currentTarget.canPlayType?.(type) === '';
    setProblem({
      id: item.id,
      text: unsupported
        ? 'This browser cannot play this audio format. Open the recording in a current version of Chrome, Edge, Firefox or Safari.'
        : 'This recording could not be played. Your access or sign-in may have ended, or your home server could not read it. Try again, or choose another recording.',
    });
    // The list says whether the recording is still this member's to see.
    if (!unsupported) onFailed();
  }

  return (
    <section className="player" aria-label="Player">
      {problem?.id === item.id && (
        <Failed
          message={problem.text}
          onRetry={() => {
            setProblem(undefined);
            setAttempt((count) => count + 1);
          }}
        />
      )}
      <p className="player-title">
        <strong>{item.title}</strong> <span className="muted small">{item.detail}</span>
      </p>
      <div className="player-controls">
        <Button onClick={() => previous && onSelect(previous.id)} disabled={!previous} aria-label="Previous recording">
          <Icon of={SkipBack} />
        </Button>
        <Button onClick={() => next && onSelect(next.id)} disabled={!next} aria-label="Next recording">
          <Icon of={SkipForward} />
        </Button>
        {/* The browser's own controls give play, pause, progress, seeking, volume and keyboard access. */}
        <audio
          key={attempt}
          src={audioPath(item.id)}
          aria-label={`Audio of ${item.title}`}
          controls
          controlsList="nodownload noremoteplayback"
          autoPlay
          preload="metadata"
          onPlay={() => setProblem(undefined)}
          onEnded={() => next && onSelect(next.id)}
          onError={failed}
        />
      </div>
    </section>
  );
}
