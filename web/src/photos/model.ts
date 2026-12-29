import { object, rows } from '@sailfold/shared/client';
import { maxPhotoBytes as maxBytes, maxVideoBytes, type Photo } from '@sailfold/shared/photos';

export { maxCaption, photoList as photos } from '@sailfold/shared/photos';
export { maxBytes, maxVideoBytes, type Photo };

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

const text = (value: unknown) => (typeof value === 'string' ? value.trim() : '');
const label = (kind: string, ...values: unknown[]) => [kind, ...values.map(text).filter(Boolean)].join(' · ');

/** The pet and each of its records, from a full get_pet_record answer. */
export function targets(data: unknown, petId: string): Target[] {
  const record = object(data);
  const of = (list: unknown, kind: string, name: (row: Record<string, unknown>) => string) =>
    rows(list ?? []).flatMap((row) => (text(row.Id) ? [{ kind, recordId: text(row.Id), label: name(row) }] : []));
  return [
    { kind: 'pet', recordId: petId, label: `${text(object(record.profile).name) || 'This pet'} (the pet)` },
    ...of(record.visits, 'visit', (row) => label('Visit', row.Date, row.Reason)),
    ...of(record.vaccinations, 'vaccination', (row) => label('Vaccination', row.Vaccine, row.AdministeredOn)),
    ...of(record.medications, 'medication', (row) => label('Medication', row.Name, row.StartedOn)),
    ...of(record.conditions, 'condition', (row) => label('Condition', row.Name, row.OnsetOn)),
    ...of(record.latestMeasurements, 'measurement', (row) => label('Measurement', row.Kind, row.ObservedOn)),
  ];
}

/** What a photo is attached to, in words. An older measurement is not in the record's latest values. */
export function targetLabel(photo: Photo, all: Target[]): string {
  const target = all.find((item) => item.kind === photo.kind && item.recordId.toLowerCase() === photo.recordId.toLowerCase());
  return target?.label ?? (photo.kind ? photo.kind[0].toUpperCase() + photo.kind.slice(1) : 'A record');
}
