import { petIdFromRoute, petRoute } from '@sailfold/shared/routes';

/** What a question is about: a Lens, or one pet. It narrows the choices and grants nothing. */
export type AskContext = 'Health' | 'Finance' | 'Pets' | { petId: string };

const lenses = ['Health', 'Finance', 'Pets'] as const;

/** The Ask page about one thing, for dashboard cards and Lens screens to link to. */
export function askPath(context?: AskContext): string {
  if (!context) return '/dashboard/ask';
  if (typeof context === 'string') return `/dashboard/ask/${context.toLowerCase()}`;
  const pet = petRoute(context.petId);
  return pet ? `/dashboard/ask/${pet}` : '/dashboard/ask/pets';
}

/** The context of an Ask address, in the form the shared questions take: a Lens name or `pet/<id>`. */
export function askContext(path: string): string | undefined {
  const rest = path.replace(/^\/dashboard\/ask\/?/, '').replace(/\/+$/, '');
  if (petIdFromRoute(rest)) return rest;
  return lenses.find((lens) => lens.toLowerCase() === rest);
}
