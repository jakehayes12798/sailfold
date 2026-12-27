// Free questions in the web app, against a synthetic Gateway: asking, waiting, failing and a session that ends.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { button, click, open, react, text, type, until, window } from './dom.ts';

type Reply = () => Response | Promise<Response>;

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });

function gateway(state: unknown, reply: Reply) {
  const fake = { questions: [] as string[], signedIn: true, reply };
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    if (url === '/api/v1/web/session')
      return json(
        fake.signedIn
          ? { configured: true, signedIn: true, access: 'read', name: 'Alex', csrfToken: 'synthetic-token' }
          : { configured: true, signedIn: false },
      );
    if (url === '/api/v1/web/chat') {
      if (options?.method === 'GET') return json(state);
      fake.questions.push(JSON.parse(options!.body as string).question);
      return fake.reply();
    }
    const request = JSON.parse(options!.body as string);
    const result =
      request.method === 'initialize' ? { protocolVersion: '2025-11-25' } : request.method === 'tools/list' ? { tools: [] } : {};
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
  gateway({ enabled: false, problem: 'GuardianEye:LocalChat:Endpoint must be on this computer.' }, answered);
  await open('/dashboard/ask');
  await until(() => text().includes('must be on this computer'), 'the problem');
  assert.equal(button('Ask'), undefined);
});
