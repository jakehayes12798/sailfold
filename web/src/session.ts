import { problemText } from '@sailfold/shared/client';

/** The Gateway's answer about this browser's session. The session itself is an HttpOnly cookie the page cannot read. */
export type Session =
  | { configured: boolean; signedIn: false; signInAt?: string }
  | {
      configured: true;
      signedIn: true;
      access: 'read' | 'write';
      name: string;
      /** An opaque, stable id for this member, so this browser keeps each member's preferences apart. */
      member?: string;
      csrfToken: string;
      /** True on the admin address, which serves the explorer and no household connection. */
      adminSite?: boolean;
      /** Present for an administrator. `here` is true on the admin address, the only one serving the explorer. */
      admin?: { here: boolean; url: string } | null;
    };

/** The header a cookie-authenticated request to the Gateway must carry. The token is held in memory only. */
export const csrfHeader = 'GuardianEye-CSRF';

type Fetch = typeof fetch;

async function answer(response: Response, what: string): Promise<unknown> {
  if (response.status === 429)
    throw new Error(`${what} reached the Gateway's rate limit. Wait one minute and try again.`);
  if (!response.ok) {
    const told = problemText(await response.json().catch(() => null));
    throw new Error(
      `${what} failed with status ${response.status}. ${told || 'Reload the page; if it repeats, check the Gateway log.'}`,
    );
  }
  return response.json();
}

export async function loadSession(send: Fetch = fetch): Promise<Session> {
  const response = await send('/api/v1/web/session', { cache: 'no-store', credentials: 'same-origin' });
  return (await answer(response, 'Checking your sign-in')) as Session;
}

/** Ends the session and returns the address that also signs out of the identity provider. */
export async function signOut(csrfToken: string, send: Fetch = fetch): Promise<string> {
  const response = await send('/api/v1/web/signout', {
    method: 'POST',
    credentials: 'same-origin',
    headers: { [csrfHeader]: csrfToken },
  });
  return ((await answer(response, 'Signing out')) as { redirect: string }).redirect;
}

/** The sign-in address that comes back to the current page. The Gateway accepts only dashboard pages. */
export function signInUrl(path: string): string {
  const returnUrl = path.startsWith('/dashboard') ? path : '/dashboard';
  return `/web/signin?returnUrl=${encodeURIComponent(returnUrl)}`;
}

/** Explains why the Gateway sent the browser back without a session. */
export function signInProblem(search: string): string | null {
  switch (new URLSearchParams(search).get('signin')) {
    case 'refused':
      return 'This account is not allowed to use this Sailfold. Ask the household administrator to add it.';
    case 'google':
      return 'The web app accepts only Google sign-in. Sign in again and choose your Google account.';
    case 'failed':
      return 'Sign-in did not finish. Try again; if it repeats, the administrator can find the cause in the Gateway log.';
    default:
      return null;
  }
}
