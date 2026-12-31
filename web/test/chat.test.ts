// Free questions in the web app, against a synthetic Gateway: asking, waiting, failing and a session that ends.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { button, click, open, react, text, type, until, window } from './dom.ts';

type Reply = () => Response | Promise<Response>;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

function gateway(state: unknown, reply: Reply, approvals = false) {
  const fake = {
    questions: [] as string[], decisions: [] as unknown[], signedIn: true, reply,
    action: 'pause_personal_reminder_monitor', outcome: 'applied',
  };
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    if (url === '/api/v1/web/session')
      return json(
        fake.signedIn
          ? { configured: true, signedIn: true, access: approvals ? 'write' : 'read', name: 'Alex', csrfToken: 'synthetic-token' }
          : { configured: true, signedIn: false },
      );
    if (url === '/api/v1/web/chat') {
      if (options?.method === 'GET') return json(state);
      fake.questions.push(JSON.parse(options!.body as string).question);
      return fake.reply();
    }
    const request = JSON.parse(options!.body as string);
    let result: unknown = {};
    if (request.method === 'initialize') result = { protocolVersion: '2025-11-25' };
    if (request.method === 'tools/list')
      result = { tools: approvals ? ['prepare_sailfold_action', 'confirm_sailfold_action', 'deny_sailfold_action'].map((name) => ({ name })) : [] };
    if (request.method === 'tools/call') {
      fake.decisions.push(request.params);
      result = { content: [{ type: 'text', text: JSON.stringify({
        id: request.params.arguments.proposalId,
        action: fake.action,
        receiptId: '33333333-3333-4333-8333-333333333333',
        outcome: request.params.name === 'confirm_sailfold_action' ? fake.outcome : 'denied',
      }) }] };
    }
    return json({ jsonrpc: '2.0', id: request.id, result });
  }) as typeof fetch;
  return fake;
}

const answered = () =>
  json({
    answer: 'The synthetic booster is due on 2027-01-05.',
    sources: [
      {
        tool: 'get_health_reminders',
        arguments: '{"person":"me"}',
        records: '[{"item":"<img src=x onerror=alert(1)>"}]',
        truncated: false,
        failed: false,
      },
    ],
  });

async function ask(question: string) {
  await type('Your question', question);
  await click('Ask');
}

test('a question shows that it is waiting, then the answer and its records as plain text', async () => {
  let release = () => {};
  const fake = gateway({ enabled: true }, () => new Promise<Response>((resolve) => (release = () => resolve(answered()))));
  await open('/dashboard/ask');
  await ask('  When is my booster due?  ');
  await until(() => text().includes('can take a minute'), 'the waiting note');
  await type('Your question', 'A second one');
  assert.equal(button('Ask')!.disabled, true, 'one question at a time');
  await react.act(async () => release());
  await until(() => text().includes('due on 2027-01-05'), 'the answer');
  assert.deepEqual(fake.questions, ['When is my booster due?']);
  assert.match(text(), /Records this came from \(1\)/);
  assert.match(text(), /<img src=x onerror=alert\(1\)>/);
  assert.equal(window.document.querySelector('img[src="x"]'), null);
  assert.equal(window.localStorage.length + window.sessionStorage.length, 0);
});

test("a failed question shows the Gateway's cause, can be asked again and leaves the guided questions", async () => {
  const fake = gateway({ enabled: true }, () => json({ error: 'The synthetic model server is stopped. Start it.' }, 502));
  await open('/dashboard/ask');
  await ask('Anything?');
  await until(() => text().includes('The synthetic model server is stopped. Start it.'), 'the error');
  assert.match(text(), /Guided questions/);
  fake.reply = answered;
  await click('Try again');
  await until(() => text().includes('due on 2027-01-05'), 'the answer');
});

test('a session that ends while asking returns to sign-in', async () => {
  const fake = gateway({ enabled: true }, () => {
    fake.signedIn = false;
    return json({}, 401);
  });
  await open('/dashboard/ask');
  await ask('Anything?');
  await until(() => text().includes('Sign in with Google') || window.document.querySelector('a[href^="/web/signin"]'), 'sign-in');
  assert.doesNotMatch(text(), /Ask in your own words/);
});

test('without a model there is no question box, and a refused setting says why', async () => {
  gateway({ enabled: false }, answered);
  await open('/dashboard/ask');
  await until(() => text().includes('Guided questions'), 'the page');
  assert.doesNotMatch(text(), /Ask in your own words|Free questions/);
});

test('a refused setting is explained', async () => {
  gateway({ enabled: false, problem: 'Sailfold:LocalChat:Endpoint must be on this computer.' }, answered);
  await open('/dashboard/ask');
  await until(() => text().includes('must be on this computer'), 'the problem');
  assert.equal(button('Ask'), undefined);
});

test('a chat proposal shows the exact effect and waits for an explicit decision', async () => {
  const proposal = {
    action: 'pause_personal_reminder_monitor',
    proposalId: '11111111-1111-4111-8111-111111111111',
    idempotencyKey: '22222222-2222-4222-8222-222222222222',
    hash: 'a'.repeat(64),
    effect: 'Pause the synthetic reminder monitor across this login.',
    expiresAt: new Date(Date.now() + 300_000).toISOString(),
  };
  const fake = gateway({ enabled: true }, () => json({ answer: 'Review the pause.', sources: [], proposal }), true);
  await open('/dashboard/ask');
  await ask('Pause my reminders');
  await until(() => text().includes(proposal.effect), 'the pause preview');
  assert.deepEqual(fake.decisions, []);
  await click('Approve');
  await until(() => fake.decisions.length === 1, 'the approval');
  assert.deepEqual(fake.decisions, [{
    name: 'confirm_sailfold_action',
    arguments: { proposalId: proposal.proposalId, hash: proposal.hash, idempotencyKey: proposal.idempotencyKey },
  }]);

  const declined = { ...proposal, proposalId: '44444444-4444-4444-8444-444444444444' };
  fake.reply = () => json({ answer: 'Review the pause.', sources: [], proposal: declined });
  await ask('Please pause my reminders');
  await until(() => !!button('Deny'), 'another pause preview');
  await click('Deny');
  await until(() => fake.decisions.length === 2, 'the denial');
  assert.deepEqual(fake.decisions[1], {
    name: 'deny_sailfold_action', arguments: { proposalId: declined.proposalId },
  });
});

test('a decided proposal stays decided after leaving Ask and coming back', async () => {
  const proposal = {
    action: 'pause_personal_reminder_monitor',
    proposalId: '11111111-1111-4111-8111-111111111111',
    idempotencyKey: '22222222-2222-4222-8222-222222222222',
    hash: 'a'.repeat(64),
    effect: 'Pause the synthetic reminder monitor across this login.',
    expiresAt: new Date(Date.now() + 300_000).toISOString(),
  };
  const fake = gateway({ enabled: true }, () => json({ answer: 'Review the pause.', sources: [], proposal }), true);
  await open('/dashboard/ask');
  await ask('Pause my reminders');
  await click('Approve');
  await until(() => text().includes('Completed'), 'the receipt');

  const go = (path: string) =>
    react.act(async () => {
      window.history.pushState(null, '', path);
      window.dispatchEvent(new window.PopStateEvent('popstate'));
    });
  await go('/dashboard/household');
  await until(() => !text().includes('Review the pause.'), 'another page');
  await go('/dashboard/ask');
  await until(() => text().includes('Review the pause.'), 'the answer again');
  assert.match(text(), /Completed/);
  assert.equal(button('Approve'), undefined);
  assert.equal(button('Deny'), undefined);
  assert.equal(fake.decisions.length, 1);
});

for (const [action, heading, effect, outcome, message] of [
  ['set_goal_state', 'Change goal state', 'Pause Synthetic Reading through May 4.',
    'applied', 'Completed'],
  ['set_commitment_status', 'Update commitment status', 'Change Synthetic Chore from open to done.',
    'resource-changed', 'The record changed after review. Prepare a new proposal.'],
  ['add_to_watch_list', 'Add to household watch list', 'Keep Synthetic Feature on the shared household watch list.',
    'unchanged', 'Already matched your request. Nothing changed.'],
]) {
  test(`the browser reviews the exact effect of ${action} and displays its receipt`, async () => {
    const proposal = {
      action, effect, expiresAt: new Date(Date.now() + 300_000).toISOString(),
      proposalId: '11111111-1111-4111-8111-111111111111',
      idempotencyKey: '22222222-2222-4222-8222-222222222222', hash: 'a'.repeat(64),
    };
    const fake = gateway({ enabled: true }, () => json({ answer: 'Review the pending change.', sources: [], proposal }), true);
    fake.action = action;
    fake.outcome = outcome;
    await open('/dashboard/ask');
    await ask('Prepare a synthetic change');
    await until(() => text().includes(effect), 'the effect');
    assert.ok(window.document.querySelector(`[aria-label="Review: ${heading}"]`));
    assert.deepEqual(fake.decisions, []);
    await click('Approve');
    await until(() => text().includes(message), 'the receipt');
    assert.deepEqual(fake.decisions, [{
      name: 'confirm_sailfold_action',
      arguments: { proposalId: proposal.proposalId, hash: proposal.hash, idempotencyKey: proposal.idempotencyKey },
    }]);
  });
}
