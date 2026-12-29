import { GatewayError, object, rows } from '@sailfold/shared/client';
import { field, parts, timestamp } from '@sailfold/shared/lensViews';

/** The newest recordings `list_call_recordings` returns in one call. */
export const listLimit = 100;

export type Recording = {
  id: string;
  title: string;
  subject: string;
  contentType: string;
  duration: string;
  detail: string;
  facts: [label: string, value: string][];
};

/** `4:05`, or `1:02:03` past an hour. Empty when the file's header states no duration. */
export function length(seconds: unknown): string {
  if (typeof seconds !== 'number' || !Number.isFinite(seconds) || seconds < 0) return '';
  const whole = Math.round(seconds);
  const pad = (value: number) => String(value).padStart(2, '0');
  const minutes = Math.floor(whole / 60) % 60;
  return whole < 3600
    ? `${minutes}:${pad(whole % 60)}`
    : `${Math.floor(whole / 3600)}:${pad(minutes)}:${pad(whole % 60)}`;
}

/** The answer of `list_call_recordings`. The file name is used only when nobody was named as the other party. */
export function recordings(data: unknown): Recording[] {
  return rows(object(data).recordings).map((row) => {
    const id = field(row.id);
    if (!id) throw new GatewayError('Your home server listed a recording without an id. Check the server version and reconnect.');
    const subject = field(row.subject);
    const duration = length(row.durationSeconds);
    const called = field(row.calledAt);
    const when = called ? timestamp(called) : '';
    const facts: Recording['facts'] = [
      ['About', subject],
      ['Call time', when || 'Not recorded'],
      ['Imported', timestamp(row.importedAt)],
      ['Length', duration || 'Not stated by the file'],
      ['Direction', field(row.direction, 'unknown')],
      ['Captured with', field(row.capturedHow, 'unknown')],
      ['Consent note', field(row.consentNote, 'unknown')],
      ['Notes', field(row.notes)],
      // A date alone, so it is shown as stored rather than shifted into the browser's time zone.
      ['Due for deletion', field(row.expiresOn) && `${field(row.expiresOn)}${row.expired === true ? ' (passed)' : ''}`],
    ];
    return {
      id,
      title: field(row.counterparty, field(row.fileName, 'Call recording')),
      subject,
      contentType: field(row.contentType),
      duration,
      detail: parts(subject, when || timestamp(row.importedAt), duration),
      facts: facts.filter(([, value]) => value),
    };
  });
}

/** The recordings about one person or pet (all when blank) whose title or facts contain the text. */
export function matching(all: Recording[], text: string, subject: string): Recording[] {
  const wanted = text.trim().toLowerCase();
  return all.filter(
    (item) =>
      (!subject || item.subject === subject) &&
      [item.title, ...item.facts.map(([, value]) => value)].join(' ').toLowerCase().includes(wanted),
  );
}

/** The recordings before and after one in the queue. Neither when it is not in the queue. */
export function neighbors(queue: Recording[], id: string | undefined): { previous?: Recording; next?: Recording } {
  const index = queue.findIndex((item) => item.id === id);
  return index < 0 ? {} : { previous: queue[index - 1], next: queue[index + 1] };
}

/** Where the player reads a recording. The Gateway checks the session and access on every request. */
export const audioPath = (id: string) => `/api/v1/web/recordings/${encodeURIComponent(id)}/audio`;
