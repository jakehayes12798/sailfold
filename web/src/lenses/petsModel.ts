import { object, rows } from '@sailfold/shared/client';
import { field, parts } from '@sailfold/shared/lensViews';

/** One open pet care reminder. `days` is how far ahead it is due: negative once it is late. */
export type Care = { id: string; petId: string; item: string; dueOn: string; days: number };

export type Pet = { id: string; name: string; detail: string };

export type Level = 'overdue' | 'today' | 'soon' | 'none';

export function pets(data: unknown): Pet[] {
  return rows(data)
    .filter((row) => field(object(row).id))
    .map((row) => ({ id: field(row.id).toLowerCase(), name: field(row.name, 'Pet'), detail: parts(row.species, row.breed) }));
}

/** The open, dated reminders of an answer of `get_upcoming_due`, earliest first. `now` is the member's local time. */
export function care(data: unknown, now: Date): Care[] {
  const today = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate());
  return rows(data)
    .filter((row) => !['completed', 'dismissed'].includes(field(row.status).toLowerCase()))
    .filter((row) => /^\d{4}-\d{2}-\d{2}/.test(field(row.dueOn)))
    .map((row) => {
      const dueOn = field(row.dueOn).slice(0, 10);
      return {
        id: field(row.id),
        petId: field(row.petId).toLowerCase(),
        item: field(row.item, 'Care reminder'),
        dueOn,
        days: Math.round((Date.parse(dueOn) - today) / 86_400_000),
      };
    })
    .sort((a, b) => a.dueOn.localeCompare(b.dueOn) || a.item.localeCompare(b.item));
}

export function levelOf(next?: Care): Level {
  if (!next || next.days > 30) return 'none';
  return next.days < 0 ? 'overdue' : next.days === 0 ? 'today' : 'soon';
}

const rank: Record<Level, number> = { overdue: 0, today: 1, soon: 2, none: 3 };

/** Most overdue first, then due today, then due within 30 days by date, then everyone else. Ties go by name. */
export function byUrgency(list: Pet[], reminders: Care[]): Pet[] {
  const key = (pet: Pet) => {
    const next = reminders.find((item) => item.petId === pet.id);
    const level = levelOf(next);
    return { rank: rank[level], dueOn: level === 'none' ? '' : next!.dueOn };
  };
  return [...list].sort((a, b) => {
    const [x, y] = [key(a), key(b)];
    return x.rank - y.rank || x.dueOn.localeCompare(y.dueOn) || a.name.localeCompare(b.name);
  });
}

/** How many faces the switcher shows before the rest go behind "+N more". */
const shownAtMost = 7;

/** Who the switcher shows and who it tucks away. The pet on the page is always shown. */
export function switcherSplit<T extends { id: string }>(list: T[], current: string): { shown: T[]; hidden: T[] } {
  if (list.length <= shownAtMost) return { shown: list, hidden: [] };
  const shown = list.slice(0, shownAtMost - 1);
  const mine = list.find((pet) => pet.id === current);
  if (mine && !shown.includes(mine)) shown[shown.length - 1] = mine;
  return { shown, hidden: list.filter((pet) => !shown.includes(pet)) };
}
