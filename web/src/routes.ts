/** The five places in the menu. Every one is under /dashboard, which is all the Gateway serves the app on. */
export const sections = [
  { id: 'home', label: 'Home', path: '/dashboard' },
  { id: 'lenses', label: 'Lenses', path: '/dashboard/lenses' },
  { id: 'ask', label: 'Ask', path: '/dashboard/ask' },
  { id: 'activity', label: 'Activity', path: '/dashboard/activity' },
  { id: 'household', label: 'Household', path: '/dashboard/household' },
] as const;

export const recordingsPath = '/dashboard/recordings';
export const servicesPath = '/dashboard/services';
export const householdLocationPath = '/dashboard/household/location';

export type Section = (typeof sections)[number];
export type SectionId = Section['id'];

/** The menu entry a path belongs to, or undefined when the app has no page there. */
export function sectionAt(path: string): Section | undefined {
  const trimmed = path.replace(/\/+$/, '') || '/';
  if (trimmed === '/' || trimmed === '/dashboard') return sections[0];
  // Recordings are reached from the Health and Pets Lenses, so the menu shows Lenses as current.
  if (trimmed === recordingsPath) return sections[1];
  // The launcher's settings are the household's.
  if (trimmed === servicesPath) return sections[4];
  return sections.slice(1).find((section) => trimmed === section.path || trimmed.startsWith(`${section.path}/`));
}
