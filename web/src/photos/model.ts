import { GatewayError, isUuid, object, rows } from '@sailfold/shared/client';

/** The largest photo the Gateway accepts. */
export const maxBytes = 50 * 1024 * 1024;
/** The largest video the Gateway accepts. */
export const maxVideoBytes = 500 * 1024 * 1024;
export const maxCaption = 500;

/** What the file chooser offers. The Gateway reads the content itself and has the last word. */
export const photoAccept = 'image/jpeg,image/png,image/webp,image/heic,image/heif,.jpg,.jpeg,.png,.webp,.heic,.heif';
export const accept = `${photoAccept},video/mp4,video/quicktime,video/3gpp,video/webm,.mp4,.m4v,.mov,.3gp,.webm`;

/** Whether the file is sent and shown as a video. A browser may report no type, so the name counts too. */
export const isVideo = (file: { name: string; type: string }) =>
  /^video\//.test(file.type) || /\.(mp4|m4v|mov|3gp|webm)$/i.test(file.name);

export const contentPath = (id: string) => `/api/v1/attachments/${id}/content`;
export const viewPath = (id: string) => `/attachments/${id}/view`;

/** Why this file would be refused where only a photo will do, such as a profile. */
export function photoRejection(file: { name: string; size: number; type: string }): string | undefined {
  return isVideo(file) ? `"${file.name}" is a video. A profile takes a photo: choose a JPEG, PNG, WebP or HEIC file.` : rejection(file);
}

/** Why this file would be refused, known before it is sent. Undefined when it may be sent. */
export function rejection(file: { name: string; size: number; type: string }): string | undefined {
  if (isVideo(file)) {
    if (!/\.(mp4|m4v|mov|3gp|webm)$/i.test(file.name) && !/^video\/(mp4|quicktime|3gpp|webm)$/.test(file.type))
      return `"${file.name}" is not a video Sailfold can store. Choose an MP4, MOV, 3GP or WebM file.`;
    if (!file.size) return `"${file.name}" is empty. Choose the video again.`;
    if (file.size > maxVideoBytes) return `"${file.name}" is larger than the 500 MB limit. Trim it or choose a smaller copy.`;
    return undefined;
  }
  // A browser often reports no type for HEIC, so the name counts too.
  if (!/\.(jpe?g|png|webp|heic|heif)$/i.test(file.name) && !/^image\/(jpeg|png|webp|heic|heif)$/.test(file.type))
    return `"${file.name}" is not a photo or video Sailfold can store. Choose a JPEG, PNG, WebP or HEIC photo, or an MP4, MOV, 3GP or WebM video (documents are not accepted).`;
  if (!file.size) return `"${file.name}" is empty. Choose the photo again.`;
  if (file.size > maxBytes) return `"${file.name}" is larger than the 50 MB limit. Choose a smaller copy.`;
  return undefined;
}

/** Something a photo can be attached to: a pet, one of its records, a health record or a call recording. */
export type Target = { kind: string; recordId: string; label: string };

export type Photo = {
  id: string;
  kind: string;
  recordId: string;
  fileName: string;
  contentType: string;
  caption: string;
  addedAt: string;
};

const text = (value: unknown) => (typeof value === 'string' ? value.trim() : '');
const label = (kind: string, ...values: unknown[]) => [kind, ...values.map(text).filter(Boolean)].join(' · ');

/** The pet and each of its records, from a full get_pet_record answer. */
export function targets(data: unknown, petId: string): Target[] {
  const record = object(data);
  const of = (list: unknown, kind: string, name: (row: Record<string, unknown>) => string) =>
    rows(list ?? []).flatMap((row) => (text(row.id) ? [{ kind, recordId: text(row.id), label: name(row) }] : []));
  return [
    { kind: 'pet', recordId: petId, label: `${text(object(record.profile).name) || 'This pet'} (the pet)` },
    ...of(record.visits, 'visit', (row) => label('Visit', row.date, row.reason)),
    ...of(record.vaccinations, 'vaccination', (row) => label('Vaccination', row.vaccine, row.administeredOn)),
    ...of(record.medications, 'medication', (row) => label('Medication', row.name, row.startedOn)),
    ...of(record.conditions, 'condition', (row) => label('Condition', row.name, row.onsetOn)),
    ...of(record.latestMeasurements, 'measurement', (row) => label('Measurement', row.kind, row.observedOn)),
  ];
}

/** The rows of list_attachments. */
export function photos(data: unknown): Photo[] {
  return rows(data).map((row) => {
    const id = text(row.id);
    if (!isUuid(id))
      throw new GatewayError('Your home server listed a photo without an id. Reload the page; if it repeats, ask your home server operator to update Sailfold.');
    return {
      id,
      kind: text(row.kind),
      recordId: text(row.recordId),
      fileName: text(row.fileName) || (text(row.contentType).startsWith('video/') ? 'Video' : 'Photo'),
      contentType: text(row.contentType),
      caption: text(row.caption),
      addedAt: text(row.addedAt),
    };
  });
}

/** What a photo is attached to, in words. An older measurement is not in the record's latest values. */
export function targetLabel(photo: Photo, all: Target[]): string {
  const target = all.find((item) => item.kind === photo.kind && item.recordId.toLowerCase() === photo.recordId.toLowerCase());
  return target?.label ?? (photo.kind ? photo.kind[0].toUpperCase() + photo.kind.slice(1) : 'A record');
}
