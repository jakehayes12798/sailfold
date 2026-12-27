import { object, rows, type Arguments } from './client.ts';

/** The launcher icons. ConnectedServiceStore.Icons on the Gateway holds the same list. */
export const serviceIcons = [
  'app',
  'video',
  'requests',
  'books',
  'search',
  'recipes',
  'games',
  'photos',
  'music',
  'files',
  'home',
] as const;

export type ServiceIcon = (typeof serviceIcons)[number];

export type ConnectedService = {
  id: string;
  name: string;
  subtitle: string;
  url: string;
  icon: ServiceIcon;
  enabled: boolean;
};

/** What the add and edit form holds. An id means an existing service is being edited. */
export type ServiceDraft = { id?: string; name: string; subtitle: string; url: string; icon: ServiceIcon };

export const blankService: ServiceDraft = { name: '', subtitle: '', url: '', icon: 'app' };

/** One change to the list: the tool to call, what to send it, and what to tell the member afterwards. */
export type ServiceWrite = { tool: string; args: Arguments; done: string };

export function saveService(draft: ServiceDraft): ServiceWrite {
  // The draft can carry the row's other fields; sending them would undo a change made while the form was open.
  const { id, name, subtitle, url, icon } = draft;
  const values = { name, subtitle, url, icon };
  return id
    ? { tool: 'update_connected_service', args: { id, ...values }, done: `Saved ${name}.` }
    : { tool: 'add_connected_service', args: values, done: `Added ${name}.` };
}

export function toggleService({ id, name, enabled }: ConnectedService): ServiceWrite {
  return {
    tool: 'update_connected_service',
    args: { id, enabled: !enabled },
    done: `${name} is now ${enabled ? 'hidden' : 'shown'}.`,
  };
}

/** Moves the service at `index` by `by` places. The tool takes the whole order. */
export function moveService(services: readonly ConnectedService[], index: number, by: number): ServiceWrite {
  const ids = services.map((service) => service.id);
  ids.splice(index + by, 0, ...ids.splice(index, 1));
  return { tool: 'reorder_connected_services', args: { ids }, done: 'Order saved.' };
}

/** What to say after a write the Gateway accepted. */
export const serviceWritten = (result: unknown, { done }: ServiceWrite): string =>
  (result as { alreadyListed?: boolean } | null)?.alreadyListed ? 'It was already listed, so nothing was added.' : done;

/** Starting points for common kinds of app. The household enters its own address. */
export const servicePresets: ReadonlyArray<{ name: string; subtitle: string; icon: ServiceIcon }> = [
  { name: 'Movies and shows', subtitle: 'Watch films and shows', icon: 'video' },
  { name: 'Requests', subtitle: 'Ask for films and shows', icon: 'requests' },
  { name: 'Books', subtitle: 'Read books', icon: 'books' },
  { name: 'Book search', subtitle: 'Find books', icon: 'search' },
  { name: 'Recipes', subtitle: 'Recipes and shopping lists', icon: 'recipes' },
  { name: 'Photos', subtitle: 'Family photos', icon: 'photos' },
  { name: 'Music', subtitle: 'Listen to music', icon: 'music' },
  { name: 'Files', subtitle: 'Shared files', icon: 'files' },
  { name: 'Home controls', subtitle: 'Lights, heating and sensors', icon: 'home' },
  { name: 'Games', subtitle: 'Stream games', icon: 'games' },
];

/** Only a web address is ever turned into a link. */
export const serviceLink = (url: string): string | undefined => (/^https?:\/\//i.test(url) ? url : undefined);

/** The rows of list_connected_services, in launcher order. */
export function connectedServices(data: unknown): ConnectedService[] {
  return rows(object(data).services).map((row) => ({
    id: String(row.id),
    name: String(row.name),
    subtitle: typeof row.subtitle === 'string' ? row.subtitle : '',
    url: typeof row.url === 'string' ? row.url : '',
    icon: serviceIcons.find((icon) => icon === row.icon) ?? 'app',
    enabled: row.enabled !== false,
  }));
}
