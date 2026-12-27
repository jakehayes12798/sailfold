import assert from 'node:assert/strict';
import { test } from 'node:test';
import { csrfHeader, loadSession, signInProblem, signInUrl, signOut } from '../src/session.ts';

const reply = (body: unknown, status = 200) => async () => new Response(JSON.stringify(body), { status });

test('sign-out sends the CSRF token and returns where to go', async () => {
  let sent: RequestInit | undefined;
  const address = await signOut('synthetic-token', async (_, init) => {
    sent = init;
    return new Response('{"redirect":"https://idp.test/logout"}');
  });
  assert.equal(address, 'https://idp.test/logout');
  assert.equal(sent?.method, 'POST');
  assert.equal((sent?.headers as Record<string, string>)[csrfHeader], 'synthetic-token');
});

test('failures name the status and the next step', async () => {
  await assert.rejects(loadSession(reply({}, 500)), /status 500.*Gateway log/);
  await assert.rejects(loadSession(reply({}, 429)), /Wait one minute/);
});

test('sign-in returns only to dashboard pages', () => {
  assert.equal(signInUrl('/dashboard/pets'), '/web/signin?returnUrl=%2Fdashboard%2Fpets');
  assert.equal(signInUrl('/'), '/web/signin?returnUrl=%2Fdashboard');
});

test('refusals are explained', () => {
  for (const code of ['refused', 'google', 'failed']) assert.ok(signInProblem(`?signin=${code}`));
  assert.equal(signInProblem('?signin=other'), null);
});
