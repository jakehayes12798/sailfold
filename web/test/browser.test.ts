// Drives the whole app in a DOM against a synthetic Gateway, the way a member would.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { button, click, open, react, text, tick, unmount, until, window } from './dom.ts';

const id = (n: number) => `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`;

type Handler = (args: Record<string, unknown>) => unknown;
type Fake = {
  calls: Array<{ tool: string; args: Record<string, unknown> }>;
  handlers: Record<string, Handler>;
  signedIn: boolean;
};

/** Answers the session and MCP requests. A handler that throws a `TypeError` is a dropped connection. */
function gatewayFor(tools: Record<string, Handler>): Fake {
  const fake: Fake = { calls: [], handlers: tools, signedIn: true };
  const json = (body: unknown, status = 200) =>
    new Response(JSON.stringify(body), { status, headers: { 'content-type': 'application/json' } });
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    if (url === '/api/v1/web/session')
      return json(
        fake.signedIn
          ? { configured: true, signedIn: true, access: 'write', name: 'Alex', csrfToken: 'synthetic-token' }
          : { configured: true, signedIn: false },
      );
    if (!fake.signedIn) return json({}, 401);
    const request = JSON.parse(options!.body as string);
    const reply = (result: unknown) => json({ jsonrpc: '2.0', id: request.id, result });
    if (request.method === 'initialize') return reply({ protocolVersion: '2025-11-25' });
    if (request.method === 'notifications/initialized') return json({}, 202);
    if (request.method === 'tools/list') return reply({ tools: Object.keys(fake.handlers).map((name) => ({ name })) });
    const { name, arguments: args } = request.params;
    fake.calls.push({ tool: name, args });
    return reply({ content: [{ type: 'text', text: JSON.stringify(await fake.handlers[name](args)) }] });
  }) as typeof fetch;
  return fake;
}

const called = (fake: Fake, tool: string) => fake.calls.filter((call) => call.tool === tool);

const health = {
  search_health_records: () => ({ records: [{ display: 'Synthetic record', date: '2026-01-02' }] }),
  get_health_reminders: () => [{ item: 'Synthetic booster', dueOn: '2027-01-05' }],
  list_pets: () => [{ name: 'Synthetic pet', Species: 'Cat' }],
};

test('Ask offers the curated questions, answers from a tool and saves nothing', async () => {
  const fake = gatewayFor(health);
  await open('/dashboard/ask');
  await click('What care is due for me?');
  await until(() => text().includes('Synthetic booster'), 'the answer');
  assert.deepEqual(called(fake, 'get_health_reminders')[0].args, { person: 'me', days: 30 });
  assert.equal(window.document.querySelector('textarea'), null, 'Ask is not a free chat');
  assert.match(text(), /Sailfold does not save your chats/);
  assert.equal(window.localStorage.length + window.sessionStorage.length, 0);
});

test('a contextual Ask narrows the questions and grants nothing extra', async () => {
  gatewayFor(health);
  await open('/dashboard/ask/pets');
  await until(() => button('Which pets are in our household?'), 'the pet question');
  assert.equal(button('What care is due for me?'), undefined);
  // The member was not given the pet care tool, so its question is not offered either.
  assert.equal(button('What care is due for our pets?'), undefined);
});

const event = (n: number, lens: string, title: string, read: boolean) => ({
  id: id(n),
  updatedAt: '2026-12-01T10:00:00+00:00',
  type: 'care-reminder',
  lens,
  title,
  read,
});

test('Activity filters by Lens and unread, and a double click marks read once', async () => {
  let release = () => {};
  const fake = gatewayFor({
    list_activity_events: () => ({
      schemaVersion: 1,
      events: [event(1, 'health', 'Synthetic check-up', false), event(2, 'pets', 'Synthetic vaccine', true)],
    }),
    mark_activity_event_read: () => new Promise((resolve) => (release = () => resolve({ read: true }))),
  });
  await open('/dashboard/activity');
  await until(() => text().includes('Synthetic vaccine'), 'the feed');

  await click('Pets');
  assert.ok(!text().includes('Synthetic check-up'));
  await click('All');
  await click('Unread');
  assert.ok(text().includes('Synthetic check-up') && !text().includes('Synthetic vaccine'));

  const mark = button('Mark as read: Synthetic check-up')!;
  await react.act(async () => {
    mark.click();
    mark.click();
  });
  await tick();
  assert.equal(called(fake, 'mark_activity_event_read').length, 1);
  await react.act(async () => release());
});

test('an interrupted change says so and reads the feed again', async () => {
  const fake = gatewayFor({
    list_activity_events: () => ({ schemaVersion: 1, events: [event(1, 'health', 'Synthetic check-up', false)] }),
    mark_activity_event_read: () => {
      throw new TypeError('synthetic dropped connection');
    },
  });
  await open('/dashboard/activity');
  await click('Mark as read: Synthetic check-up');
  await until(() => text().includes('could not be reached'), 'the interruption message');
  await until(() => called(fake, 'list_activity_events').length === 2, 'the feed to be read again');
  assert.equal(called(fake, 'mark_activity_event_read').length, 1);
});

const share = id(7);

function sharing(confirm: Handler) {
  let shared = true;
  return gatewayFor({
    list_health_shares: () => ({
      sharedByYouOrYourChildren: shared ? [{ shareId: share, records: 'Synthetic records', with: 'Sam' }] : [],
      sharedWithYou: [],
    }),
    list_guardianeye_action_history: () => [],
    prepare_guardianeye_action: () => ({
      proposalId: id(1),
      idempotencyKey: id(2),
      hash: 'a'.repeat(64),
      action: 'revoke_health_share',
      effect: 'Synthetic effect: Sam loses access now.',
      expiresAt: new Date(Date.now() + 300_000).toISOString(),
    }),
    confirm_guardianeye_action: async (args) => {
      const answer = await confirm(args);
      shared = false;
      return answer;
    },
    deny_guardianeye_action: () => ({ outcome: 'denied' }),
    // Listed so a direct call would be possible; the page must never make one.
    revoke_health_share: () => assert.fail('the browser revoked without approval'),
  });
}

const applied = { id: id(1), action: 'revoke_health_share', outcome: 'applied', receiptId: id(3) };
const stop = 'Stop sharing: Synthetic records · shared with Sam';

test('stopping a share shows its effect first and runs once, only after approval', async () => {
  const fake = sharing(() => applied);
  await open('/dashboard/activity');
  await click(stop);
  await until(() => text().includes('Synthetic effect'), 'the effect to review');
  assert.equal(called(fake, 'confirm_guardianeye_action').length, 0);

  const approve = button('Approve')!;
  await react.act(async () => {
    approve.click();
    approve.click();
  });
  await until(() => text().includes('Last approval: Completed.'), 'the outcome');
  assert.equal(called(fake, 'confirm_guardianeye_action').length, 1);
  assert.equal(called(fake, 'prepare_guardianeye_action').length, 1);
});

test('denying changes nothing', async () => {
  const fake = sharing(() => applied);
  await open('/dashboard/activity');
  await click(stop);
  await click('Deny');
  await until(() => text().includes('Denied, nothing changed'), 'the denial');
  assert.equal(called(fake, 'confirm_guardianeye_action').length, 0);
});

test('an unanswered approval is repeated with the same proof, never prepared again', async () => {
  let attempts = 0;
  const fake = sharing(() => {
    if (++attempts === 1) throw new TypeError('synthetic dropped connection');
    return applied;
  });
  await open('/dashboard/activity');
  await click(stop);
  await click('Approve');
  await until(() => text().includes('The result is not known'), 'the unknown result');
  await click('Send the approval again');
  await until(() => text().includes('Completed'), 'the receipt');
  const [first, second] = called(fake, 'confirm_guardianeye_action');
  assert.deepEqual(first.args, second.args);
  assert.equal(called(fake, 'prepare_guardianeye_action').length, 1);
});

test('an expired session returns to sign-in and shows no household data', async () => {
  const fake = gatewayFor(health);
  await open('/dashboard/ask');
  await click('What care is due for me?');
  await until(() => text().includes('Synthetic booster'), 'the answer');

  fake.signedIn = false;
  await click('What are my latest health records?');
  await until(() => text().includes('Your session ended'), 'the sign-in page');
  assert.ok(!text().includes('Synthetic booster'));
  assert.match(text(), /Sign in with Google/);
});

const soon = () => new Date(Date.now() + 600_000).toISOString();
const site = 'https://guardianeye.example';
const started = (tool: string) => tool.startsWith('start_');
const link = () => window.document.querySelector<HTMLAnchorElement>('a[target="_blank"]');

test('connecting a bank asks first, offers a one-use link and reports only what the Gateway then lists', async () => {
  let connected = false;
  const fake = gatewayFor({
    list_finance_accounts: () => ({ accounts: [] }),
    list_plaid_connections: () => ({
      connections: connected ? [{ itemId: 'synthetic-item', institution: 'Example Bank', status: 'active' }] : [],
    }),
    start_plaid_link: () => ({ linkUrl: `${site}/plaid/link?state=synthetic`, expiresAt: soon() }),
  });
  await open('/dashboard/lenses/finance');
  await click('Connect a bank');
  assert.equal(fake.calls.filter((call) => started(call.tool)).length, 0, 'nothing starts before the member confirms');
  await click('Create link');
  await until(link, 'the link');
  assert.equal(link()!.href, `${site}/plaid/link?state=synthetic`);
  assert.match(link()!.rel, /noreferrer/);
  assert.deepEqual(called(fake, 'start_plaid_link')[0].args, { person: 'me' });
  await click('Check connection status');
  await until(() => text().includes('Completion is not confirmed'), 'the unconfirmed outcome');
  connected = true;
  await click('Check connection status');
  await until(() => text().includes('Your home server shows a newly connected bank'), 'the confirmed outcome');
});

test('a link to another site or one already expired is never offered', async () => {
  for (const result of [
    { linkUrl: 'https://elsewhere.example/plaid/link?state=synthetic', expiresAt: soon() },
    { linkUrl: `${site}/plaid/link?state=synthetic`, expiresAt: '2000-01-01T00:00:00Z' },
  ]) {
    gatewayFor({ list_finance_accounts: () => ({ accounts: [] }), start_plaid_link: () => result });
    await open('/dashboard/lenses/finance');
    await click('Connect a bank');
    await click('Create link');
    await until(() => text().includes('invalid or expired'), 'the refusal');
    assert.equal(link(), null);
    await unmount();
  }
});

test('disconnecting a bank is prepared, shown and approved, never called directly', async () => {
  const fake = gatewayFor({
    list_finance_accounts: () => ({ accounts: [] }),
    list_plaid_connections: () => ({
      connections: [{ itemId: 'synthetic-item', institution: 'Example Bank', status: 'needs-reconnect' }],
    }),
    start_plaid_link: () => ({}),
    disconnect_bank_connection: () => assert.fail('the direct tool must not be called'),
    prepare_guardianeye_action: () => ({
      proposalId: id(1),
      idempotencyKey: id(2),
      hash: 'a'.repeat(64),
      action: 'disconnect_bank_connection',
      effect: 'Synthetic effect: the bank is disconnected.',
      expiresAt: soon(),
    }),
    confirm_guardianeye_action: () => ({ action: 'disconnect_bank_connection', id: id(1), receiptId: id(3), outcome: 'applied' }),
    deny_guardianeye_action: () => ({}),
  });
  await open('/dashboard/lenses/finance');
  await until(() => button('Reconnect'), 'the reconnect button');
  await click('Disconnect: Example Bank');
  await until(() => text().includes('Synthetic effect'), 'the exact effect');
  assert.deepEqual(called(fake, 'prepare_guardianeye_action')[0].args, {
    action: 'disconnect_bank_connection',
    target: 'synthetic-item',
  });
  assert.equal(called(fake, 'confirm_guardianeye_action').length, 0);
  await click('Approve');
  await until(() => text().includes('Last approval'), 'the outcome');
});

test('a credit report upload link makes no claim that anything was saved', async () => {
  gatewayFor({
    list_finance_accounts: () => ({ accounts: [] }),
    start_credit_report_import: () => ({ uploadUrl: `${site}/finance/credit-report/import#state=synthetic`, expiresAt: soon() }),
  });
  await open('/dashboard/lenses/finance');
  await click('Import a credit report');
  await click('Create link');
  await until(link, 'the link');
  assert.match(text(), /cannot confirm the import/);
  assert.equal(button('Check connection status'), undefined);
});

test('portal sign-in looks up the one matching provider and validates the sign-in address', async () => {
  const fhirBase = 'https://fhir.example/r4';
  const signIn = `https://portal.example/authorize?response_type=code&code_challenge_method=S256&code_challenge=${'c'.repeat(43)}&state=${'s'.repeat(20)}&aud=${encodeURIComponent(fhirBase)}&redirect_uri=${encodeURIComponent(`${site}/health-systems/callback`)}`;
  const fake = gatewayFor({
    search_health_records: () => ({ records: [] }),
    list_health_providers: () => ({ providers: [{ id: id(5), name: 'Example Health' }], connections: [] }),
    list_connectable_health_systems: () => [{ name: 'Example Health', slug: 'example-health', fhirBase }],
    start_health_connection: () => ({ signInLink: signIn, expires: soon() }),
  });
  await open('/dashboard/lenses/health');
  await click('Sign in to Example Health');
  await click('Create link');
  await until(link, 'the link');
  assert.deepEqual(called(fake, 'start_health_connection')[0].args, { person: 'me', provider: id(5), systemSlug: 'example-health' });
});

test('a member without the action tools is offered no action', async () => {
  const fake = gatewayFor({ list_finance_accounts: () => ({ accounts: [] }) });
  await open('/dashboard/lenses/finance');
  await until(() => text().includes('No records are available'), 'the accounts');
  for (const name of ['Connect a bank', 'Import a credit report']) assert.equal(button(name), undefined);
  assert.deepEqual([...new Set(fake.calls.map((call) => call.tool))], ['list_finance_accounts']);
});

test('Home shows the "Needs you first" item once, not again in the list below', async () => {
  gatewayFor({
    get_health_reminders: () => [
      { item: 'Synthetic later booster', dueOn: '2027-01-05', status: 'upcoming' },
      { item: 'Synthetic first booster', dueOn: '2027-01-02', status: 'upcoming' },
    ],
  });
  await open('/dashboard');
  await until(() => text().includes('Synthetic later booster'), 'the reminders');
  assert.equal(text().split('Synthetic first booster').length - 1, 1);
  assert.match(window.document.querySelector('.feature')!.textContent!, /Synthetic first booster/);
});

test('Home does not repeat the only reminder, and says there are no others', async () => {
  gatewayFor({ get_health_reminders: () => [{ item: 'Synthetic only booster', dueOn: '2027-01-02' }] });
  await open('/dashboard');
  await until(() => text().includes('No other reminders in the next 30 days.'), 'the emptied list');
  assert.equal(text().split('Synthetic only booster').length - 1, 1);
});

test('a notification link shows the reminder only if the Gateway still lists it for this member', async () => {
  const fake = gatewayFor({
    list_activity_events: () => ({ schemaVersion: 1, events: [event(1, 'health', 'Synthetic check-up', false)] }),
  });
  await open(`/dashboard/activity/health/${id(1)}`);
  const shown = () => window.document.querySelector('[aria-label="Reminder from your notification"]');
  await until(shown, 'the reminder');
  assert.match(shown()!.textContent!, /Synthetic check-up/);
  assert.ok(called(fake, 'list_activity_events').some((call) => call.args.limit === 100));

  await unmount();
  gatewayFor({ list_activity_events: () => ({ schemaVersion: 1, events: [] }) });
  await open(`/dashboard/activity/health/${id(1)}`);
  await until(() => text().includes('is not available to you'), 'the refusal');
  assert.equal(shown(), null);
});

const none = '00000000-0000-0000-0000-000000000000';

/** A synthetic reminder monitor that moves the way the Gateway's does. */
function monitored(state = 'off', more: Record<string, Handler> = {}) {
  let version = state === 'off' ? none : id(20);
  const next: Record<string, string> = {
    daily: 'pending', weekly: 'pending', approve: 'active', deny: 'revoked', revoke: 'revoked', emergency: 'emergency', pause: 'paused',
  };
  return gatewayFor({
    get_mobile_authority: () => ({
      scope: 'Synthetic scope.',
      trigger: 'Synthetic trigger.',
      version,
      state,
      intervalDays: state === 'off' ? null : 1,
      expiresAt: state === 'pending' ? new Date(Date.now() + 600_000).toISOString() : null,
      history: [],
    }),
    change_mobile_monitor: (args) => {
      state = next[args.operation as string];
      version = id(version === id(21) ? 22 : 21);
      return { version, state };
    },
    ...more,
  });
}

test('a web member proposes a schedule, approves it, and can emergency pause', async () => {
  const fake = monitored();
  await open('/dashboard/activity');
  await click('Propose daily reminder checks');
  await until(() => text().includes('Schedule awaiting approval'), 'the proposal');
  assert.equal(called(fake, 'change_mobile_monitor').length, 1, 'proposing does not approve');

  await click('Approve this schedule');
  await until(() => text().includes('Reminder checks are active'), 'the approval');
  await click('Emergency pause all my reminder checks');
  await until(() => text().includes('Emergency pause is active'), 'the emergency pause');
  assert.deepEqual(
    called(fake, 'change_mobile_monitor').map((call) => call.args),
    [
      { operation: 'daily', version: none },
      { operation: 'approve', version: id(21) },
      { operation: 'emergency', version: none },
    ],
  );
});

test('pausing on the web shows the effect and waits for approval', async () => {
  const fake = monitored('active', {
    prepare_guardianeye_action: () => ({
      proposalId: id(1),
      idempotencyKey: id(2),
      hash: 'b'.repeat(64),
      action: 'pause_personal_reminder_monitor',
      effect: 'Synthetic effect: checks pause on every device.',
      expiresAt: new Date(Date.now() + 300_000).toISOString(),
    }),
    confirm_guardianeye_action: () => ({
      id: id(1), action: 'pause_personal_reminder_monitor', outcome: 'applied', receiptId: id(3),
    }),
    deny_guardianeye_action: () => ({ outcome: 'denied' }),
  });
  await open('/dashboard/activity');
  await click('Pause reminder checks: my reminder checks');
  await until(() => text().includes('Synthetic effect'), 'the effect to review');
  assert.equal(called(fake, 'confirm_guardianeye_action').length, 0);

  await click('Approve');
  await until(() => text().includes('Reminder checks are paused.'), 'the receipt');
  assert.equal(called(fake, 'change_mobile_monitor').length, 0);
});

test('Home runs an approved check and keeps the count while the app is open', async () => {
  let runs = 0;
  const fake = gatewayFor({ run_mobile_monitor: () => (runs++ === 0 ? [{ state: 'active', due: 2, reference: null }] : []) });
  await open('/dashboard');
  const count = '2 opted-in Health reminders due today or overdue.';
  await until(() => text().includes(count), 'the count');

  await react.act(async () => window.document.dispatchEvent(new window.Event('visibilitychange')));
  await until(() => called(fake, 'run_mobile_monitor').length === 2, 'the check on coming back');
  assert.ok(text().includes(count));
});
