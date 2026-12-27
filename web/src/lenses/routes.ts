import { petIdFromRoute, petRoute } from '@sailfold/shared/routes';

export const lenses = [
  { id: 'health', name: 'Health', about: 'Your own reminders and recent records.' },
  { id: 'finance', name: 'Finance', about: 'Your own accounts, with the balances last retrieved.' },
  { id: 'pets', name: 'Pets', about: 'The household’s pets and the care coming up.' },
] as const;

export type Lens = (typeof lenses)[number];
export type LensRoute = { lens?: Lens; petId?: string };

/** The address of the Lens explorer, one Lens, or one pet in the Pets Lens. */
export function lensPath(lens?: Lens['id'], petId?: string): string {
  const pet = lens === 'pets' && petRoute(petId);
  return ['/dashboard/lenses', lens, pet ? pet.slice('pet/'.length) : undefined].filter(Boolean).join('/');
}

/** Reads an address under /dashboard/lenses. Undefined when there is no page there. */
export function lensRoute(path: string): LensRoute | undefined {
  const [, , root, id, pet, ...rest] = path.replace(/\/+$/, '').split('/');
  if (root !== 'lenses' || rest.length) return undefined;
  if (id === undefined) return {};
  const lens = lenses.find((entry) => entry.id === id);
  if (!lens) return undefined;
  if (pet === undefined) return { lens };
  const petId = lens.id === 'pets' ? petIdFromRoute(`pet/${pet}`) : undefined;
  return petId ? { lens, petId } : undefined;
}
