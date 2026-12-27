import { petRoute } from '@sailfold/shared/routes';
import { type View } from '@sailfold/shared/lensViews';
import { lensPath, type Lens } from '../lenses/routes.ts';

/** Whose information a card holds, in words a member can act on. */
export function scope(view: View): { label: string; note: string } {
  if (view.args?.person === 'me') return { label: 'Yours', note: 'Your own records.' };
  if (view.lens === 'Pets') return { label: 'Household', note: 'Pets belong to the whole household.' };
  return { label: 'Access you have', note: 'People whose records your account can read now.' };
}

/** The Lens a card comes from. */
export function sourcePath(view: View): string {
  return lensPath(view.lens.toLowerCase() as Lens['id']);
}

/** The source of one row: a pet's own page when the row names a pet, otherwise none. */
export function recordPath(petId?: string): string | undefined {
  return petRoute(petId) && lensPath('pets', petId);
}

// What needs the member first is shared with the mobile app.
export { dayName, mostUrgent, urgentTool, type Urgent } from '@sailfold/shared/attention';
