import { GatewayError, problemText } from '@sailfold/shared/client';

/** The header a cookie-authenticated request to the Gateway must carry. The token is held in memory only. */
export const csrfHeader = 'Sailfold-CSRF';

type Options = {
  /** Names the request at the start of a failure message, such as "Signing out". */
  what: string;
  /** Required for everything but reading the session, which is where the page gets it. */
  csrfToken?: string;
  /** Sent as JSON. A request with a body is a POST. */
  body?: unknown;
  /** Only needed for a POST without a body. */
  method?: 'POST';
  send?: typeof fetch;
};

/**
 * One cookie-authenticated JSON request to the Gateway. Redirects are refused, so a request is never replayed to a
 * sign-in page.
 *
 * @throws GatewayError naming the request, the cause and the next step. `message()` shows it to the member as it is.
 */
export async function webJson<T>(path: string, { what, csrfToken, body, method, send = fetch }: Options): Promise<T> {
  let response: Response;
  try {
    response = await send(path, {
      method: method ?? (body === undefined ? 'GET' : 'POST'),
      cache: 'no-store',
      credentials: 'same-origin',
      redirect: 'error',
      headers: {
        ...(csrfToken !== undefined && { [csrfHeader]: csrfToken }),
        ...(body !== undefined && { 'Content-Type': 'application/json' }),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch (cause) {
    const reason = cause instanceof Error ? cause.message : String(cause);
    throw new GatewayError(`${what} could not reach your home server (${reason}). Check your network, then try again.`);
  }
  if (response.status === 401)
    throw new GatewayError(`${what} failed because your sign-in has ended. Sign in again on the website, then reload this page.`);
  if (response.status === 429)
    throw new GatewayError(`${what} reached your home server's rate limit. Wait one minute and try again.`);
  if (!response.ok) {
    const told = problemText(await response.json().catch(() => null));
    throw new GatewayError(
      `${what} failed with status ${response.status}. ${told || 'Reload the page; if it repeats, check the Gateway log.'}`,
    );
  }
  try {
    return (await response.json()) as T;
  } catch (cause) {
    throw new GatewayError(
      `${what} got an answer that could not be read as JSON (${cause instanceof Error ? cause.message : String(cause)}). Reload the page; if it repeats, check the Gateway log.`,
    );
  }
}
