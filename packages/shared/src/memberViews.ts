// How a Lens view reads for the person it is about, and the Finance header's facts.
import { object, rows } from "./client.ts";
import { field, type View } from "./lensViews.ts";
import type { PhotoPerson } from "./people.ts";

/** Whether a person is the signed-in member: the server names that relationship "you". */
export const isMe = (person?: PhotoPerson) => !person || person.relationship.toLowerCase() === "you";

/** A view of the member's own records, asked about someone else. The Gateway decides what may be read. */
export function aboutPerson(view: View, person?: PhotoPerson): View {
  if (isMe(person)) return view;
  return {
    ...view,
    title: view.title.replace(/^My /, "").replace(/^./, (letter) => letter.toUpperCase()),
    args: { ...view.args, person: person!.name },
  };
}

const words = (date: string) =>
  new Date(`${date}T00:00:00Z`).toLocaleDateString("en-US", { month: "long", day: "numeric", year: "numeric", timeZone: "UTC" });

/** Stored dates in a sentence written as words, without shifting them across time zones. */
export const dated = (text: string) => text.replace(/\b\d{4}-(0[1-9]|1[0-2])-(0[1-9]|[12]\d|3[01])\b(?!T)/g, (date) => words(date));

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

/** How many accounts there are and how old the oldest balance is. No total: card and loan balances are debts. */
export function accountsSummary(data: unknown): string {
  const accounts = rows(object(data).accounts).map(object);
  if (!accounts.length) return "No accounts are connected.";
  const count = accounts.length === 1 ? "1 account." : `${accounts.length} accounts.`;
  const times = accounts.map((account) => Date.parse(field(account.retrievedAt))).filter(Number.isFinite);
  if (!times.length) return count;
  // The day in the member's own time zone.
  const oldest = new Date(Math.min(...times));
  const day = [oldest.getFullYear(), oldest.getMonth() + 1, oldest.getDate()].map((part) => String(part).padStart(2, "0")).join("-");
  return `${count} Balances are not live; the oldest was retrieved ${words(day)}.`;
}
