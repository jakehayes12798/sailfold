import type { View } from '@sailfold/shared/lensViews';

const words = (date: string) =>
  new Date(`${date}T00:00:00Z`).toLocaleDateString('en-US', { month: 'long', day: 'numeric', year: 'numeric', timeZone: 'UTC' });

/** Stored dates in a sentence written as words, without shifting them across time zones. */
export const dated = (text: string) =>
  text.replace(/\b\d{4}-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])\b(?!T)/g, (date) => words(date));

/** A shared view whose rows show dates as words. */
export function inWords(view: View): View {
  return {
    ...view,
    project: (data) =>
      view.project(data).map((row) => ({
        ...row,
        title: dated(row.title),
        detail: dated(row.detail),
        value: row.value === undefined ? undefined : dated(row.value),
      })),
  };
}
