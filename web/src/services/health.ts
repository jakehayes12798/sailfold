import { serviceLink } from '@sailfold/shared/services';

/** The page's own address, as `location` holds it. */
export type PageAddress = { hostname: string; port: string; origin: string };

type Fetch = (url: string, options: RequestInit) => Promise<{ ok: boolean; status: number; json(): Promise<unknown> }>;

const trimmed = (path: string) => path.replace(/\/+$/, '');

// An app with its own port is matched by port, one under a path by that path on the page's own address.
function healthCheckFor(address: string, apps: unknown[], from: PageAddress): string | undefined {
  if (!serviceLink(address) || !URL.canParse(address)) return undefined;
  const url = new URL(address);
  const app = apps
    .map((row) => row as { path?: unknown; port?: unknown; health?: unknown } | null)
    .find((row) =>
      row?.port
        ? url.hostname === from.hostname && url.port === String(row.port)
        : url.origin === from.origin && typeof row?.path === 'string' && trimmed(url.pathname) === trimmed(row.path),
    );
  return typeof app?.health === 'string' && /^[\w-]+$/.test(app.health) ? app.health : undefined;
}

/**
 * Asks the reverse proxy whether the apps at these addresses answer, calling `report(address, down)` as each answer
 * arrives so a slow one holds nothing up. The proxy lists the apps it can check in /_ge/services.json and answers for each at
 * /_ge/health/<name>, passing on only up or down. Down means a server error or no answer in six seconds. An address the
 * proxy does not list is not checked, and without a proxy (404) nothing is.
 */
export async function checkServices(
  addresses: readonly string[],
  from: PageAddress,
  get: Fetch,
  report: (address: string, down: boolean) => void,
): Promise<void> {
  const ask = (url: string) => get(url, { cache: 'no-store', signal: AbortSignal.timeout(6000) });
  let apps: unknown;
  try {
    const response = await ask('/_ge/services.json');
    if (response.status === 404) return;
    if (!response.ok) throw new Error(`it answered ${response.status}`);
    apps = await response.json();
    if (!Array.isArray(apps)) throw new Error('it is not a list');
  } catch (error) {
    console.warn(
      `Services were not checked: reading /_ge/services.json failed (${error instanceof Error ? error.message : error}). Check that the reverse proxy serves that file.`,
    );
    return;
  }
  const list = apps as unknown[];
  await Promise.all(
    addresses.map(async (address) => {
      const health = healthCheckFor(address, list, from);
      if (!health) return;
      let down;
      try {
        down = (await ask(`/_ge/health/${health}`)).status >= 500;
      } catch {
        down = true;
      }
      report(address, down);
    }),
  );
}
