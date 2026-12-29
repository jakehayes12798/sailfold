import assert from 'node:assert/strict';
import { test } from 'node:test';
import { GatewayError, message } from '@sailfold/shared/client';
import { webJson } from '../src/webJson.ts';

const answering = (status: number, body: unknown, seen: RequestInit[] = []) =>
  (async (_: unknown, init: RequestInit) => {
    seen.push(init);
    return new Response(typeof body === 'string' ? body : JSON.stringify(body), { status });
  }) as typeof fetch;

const ask = (send: typeof fetch) => webJson('/api/v1/web/example', { what: 'The example', csrfToken: 'synthetic', send });

test('a request carries the CSRF token, is a POST only when told or given a body, and refuses redirects', async () => {
  const seen: RequestInit[] = [];
  const send = answering(200, { done: true }, seen);
  assert.deepEqual(await ask(send), { done: true });
  await webJson('/x', { what: 'The example', body: { a: 1 }, send });
  await webJson('/x', { what: 'The example', method: 'POST', send });
  assert.deepEqual(seen.map((init) => init.method), ['GET', 'POST', 'POST']);
  assert.deepEqual(seen[0]!.headers, { 'Sailfold-CSRF': 'synthetic' });
  assert.deepEqual(seen[1]!.headers, { 'Content-Type': 'application/json' });
  assert.equal(seen[1]!.body, '{"a":1}');
  assert.ok(seen.every((init) => init.redirect === 'error' && init.credentials === 'same-origin' && init.cache === 'no-store'));
});

test('every failure names the request, the cause and the next step, and survives message()', async () => {
  const offline = (async () => {
    throw new TypeError('fetch failed');
  }) as typeof fetch;
  for (const [send, expected] of [
    [answering(401, {}), /^The example failed because your sign-in has ended\. Sign in again/],
    [answering(429, {}), /^The example reached your home server's rate limit\. Wait one minute/],
    [answering(409, { detail: 'This browser belongs to another member.' }), /^The example failed with status 409\. This browser belongs to another member\.$/],
    [answering(500, 'broken'), /^The example failed with status 500\. Reload the page/],
    [answering(200, 'broken'), /^The example got an answer that could not be read as JSON \(.+\)\. Reload the page/],
    [offline, /^The example could not reach your home server \(fetch failed\)\. Check your network/],
  ] as const) {
    const cause = await ask(send).then(
      () => assert.fail('expected a failure'),
      (error) => error as Error,
    );
    assert.ok(cause instanceof GatewayError);
    assert.match(message(cause), expected);
  }
});
