import assert from 'node:assert/strict';
import { test } from 'node:test';
import { handoff } from '../../packages/shared/src/handoffs.ts';

const origin = 'https://sailfold.example.ts.net';
const portal = { title: 'Example Health', slug: 'example-health', fhirBase: 'https://fhir.example.org/r4' };
const expires = new Date(Date.now() + 600_000).toISOString();
const state = 's'.repeat(20);

test('a portal link must be the Gateway’s own connect page', () => {
  const link = `${origin}/health-systems/connect?state=${state}`;
  assert.equal(handoff({ signInLink: link, expires }, origin, 'portal', portal), link);
  for (const refused of [
    `https://portal.example/authorize?state=${state}`,
    `https://other.example/health-systems/connect?state=${state}`,
    `${origin}/health-systems/callback?state=${state}`,
    `${link}#more`,
  ])
    assert.throws(() => handoff({ signInLink: refused, expires }, origin, 'portal', portal), /invalid or expired/);
});
