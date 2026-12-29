import { csrfHeader, webJson } from './webJson.ts';

export { csrfHeader };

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

export async function loadSession(send: typeof fetch = fetch): Promise<Session> {
  return webJson<Session>('/api/v1/web/session', { what: 'Checking your sign-in', send });
}

/** Ends the session and returns the address that also signs out of the identity provider. */
export async function signOut(csrfToken: string, send: typeof fetch = fetch): Promise<string> {
  const answer = await webJson<{ redirect: string }>('/api/v1/web/signout', { what: 'Signing out', method: 'POST', csrfToken, send });
  return answer.redirect;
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
