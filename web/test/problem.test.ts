import assert from 'node:assert/strict';
import { test } from 'node:test';
import { AccessError, GatewayError, problemText } from '@sailfold/shared/client';
import { webGateway } from '../src/gateway.ts';
import { loadSession } from '../src/session.ts';

const problem = (status: number, detail: string) =>
  new Response(JSON.stringify({ status, code: 'synthetic', detail, error: detail }), {
    status,
    headers: { 'content-type': 'application/problem+json' },
  });

const upload = (status: number, detail: string) => {
  let accept = '';
  const gateway = webGateway('synthetic-token', () => assert.fail('the session did not expire'), async (_, options) => {
    accept = options.headers.Accept;
    return problem(status, detail);
  });
  const file = new File(['synthetic'], 'synthetic.jpg', { type: 'image/jpeg' });
  return { sent: gateway.upload(file, { kind: 'pet', recordId: 'synthetic' }), accept: () => accept };
};

test('a refusal shows the detail of the problem, which names the cause and next step', async () => {
  for (const [status, type] of [
    [400, GatewayError],
    [403, AccessError],
    [429, GatewayError],
    [500, GatewayError],
  ] as const) {
    const { sent, accept } = upload(status, `Synthetic cause ${status}. Synthetic next step.`);
    await assert.rejects(sent, (error: Error) => error instanceof type && error.message === `Synthetic cause ${status}. Synthetic next step.`);
    assert.match(accept(), /application\/problem\+json/);
  }
});

test('an error body gives its detail, or the error member of an older Gateway, and nothing else', () => {
  assert.equal(problemText({ detail: 'Synthetic detail', error: 'older' }), 'Synthetic detail');
  assert.equal(problemText({ error: 'Synthetic older' }), 'Synthetic older');
  for (const body of [null, undefined, 'text', {}, { detail: 5 }, { detail: 'x'.repeat(601) }]) assert.equal(problemText(body), '');
});

test('a failed session check shows the cause the Gateway gave', async () => {
  await assert.rejects(loadSession(async () => problem(503, 'Synthetic cause. Synthetic next step.')), /503\. Synthetic cause\. Synthetic next step\./);
});
