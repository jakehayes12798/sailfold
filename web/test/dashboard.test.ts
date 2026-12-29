import assert from 'node:assert/strict';
import { test } from 'node:test';
import { message } from '@sailfold/shared/client';
import { dashboard } from '@sailfold/shared/dashboard';
import { views } from '@sailfold/shared/lensViews';
import { comingUp, needsYou } from '@sailfold/shared/attention';
import { dayName, mostUrgent, recordPath, scope } from '../src/dashboard/model.ts';
import { loadPin, storePin } from '../src/dashboard/pins.ts';
import type { Answer } from '../src/dashboard/Cards.tsx';
import { load, render } from './ssr.ts';

const view = (tool: string) => [...dashboard({ has: () => true }, true), ...views].find((item) => item.tool === tool)!;
const reminders = view('get_health_reminders');
const petCare = view('get_upcoming_due');
const now = new Date(2026, 11, 23, 9);
const card = { pinned: false, onRefresh: () => {}, navigate: () => {} };

const home = {
  name: 'Alex',
  member: 'synthetic-member',
  onReconnect: () => {},
  navigate: () => {},
  now,
};

test('Home opens on the member’s own dashboard', async () => {
  const page = await render('dashboard/Home.tsx', 'Home', {
    ...home,
    connection: { ready: true, gateway: { has: () => true, call: async () => [] } },
  });
  assert.match(page, /Good morning, Alex/);
  assert.match(page, /aria-pressed="true">Mine</);
  assert.match(page, /aria-pressed="false">Household</);
  assert.match(page, /My reminders/);
  assert.match(page, /My accounts/);
  assert.doesNotMatch(page, /Household pet care|Health access|Finance access/);
  assert.doesNotMatch(page, /Nothing needs you/);
});

test('Home says what is wrong, or that it is still connecting, without inventing data', async () => {
  const broken = await render('dashboard/Home.tsx', 'Home', {
    ...home,
    connection: { ready: false, problem: 'Synthetic connection failure.' },
  });
  assert.match(broken, /role="alert"/);
  assert.match(broken, /Reconnect/);
  assert.match(await render('dashboard/Home.tsx', 'Home', { ...home, connection: { ready: false } }), /Loading your household data/);
  const none = await render('dashboard/Home.tsx', 'Home', { ...home, connection: { ready: true, gateway: { has: () => false } } });
  assert.match(none, /Nothing of yours to show yet/);
  assert.match(none, /href="\/dashboard\/lenses"/);
});

test('a card shows loading, empty, failed and filled states and links to its Lens', async () => {
  const show = (answer?: Answer) => render('dashboard/Cards.tsx', 'DashboardCard', { ...card, view: reminders, answer });
  assert.match(await show(), /aria-busy="true"/);
  assert.match(await show({ items: [[]], error: '' }), /No records are available/);
  const failed = await show({ error: 'Synthetic refusal.' });
  assert.match(failed, /role="alert"/);
  assert.match(failed, /did not load\. Synthetic refusal\./);
  assert.match(failed, /Try again/);
  const filled = await show({
    items: [[1, 2, 3, 4].map((n) => ({ item: `Synthetic item ${n}`, dueOn: `2026-12-2${n}`, person: 'Alex' }))],
    error: '',
    checkedAt: now.getTime(),
  });
  assert.match(filled, /Synthetic item 3/);
  assert.doesNotMatch(filled, /Synthetic item 4/);
  assert.match(filled, /Show all \(4\)/);
  assert.match(filled, /href="\/dashboard\/lenses\/health"/);
  assert.match(filled, />Yours</);
  assert.match(filled, /Checked /);
  assert.match(await show({ items: ['not a list'], error: '' }), /role="alert"/);
});

test('each card says whose information it holds, and a pet row links to that pet', async () => {
  assert.equal(scope(view('list_finance_accounts')).label, 'Yours');
  assert.equal(scope(view('list_health_people')).label, 'Access you have');
  assert.equal(scope(petCare).label, 'Household');
  const id = '00000000-0000-4000-8000-000000000001';
  assert.equal(recordPath(id), `/dashboard/lenses/pets/${id}`);
  assert.equal(recordPath('../admin'), undefined);
  assert.equal(recordPath(undefined), undefined);
  const page = await render('dashboard/Cards.tsx', 'DashboardCard', {
    ...card,
    view: view('list_pets'),
    answer: { items: [[{ id, name: 'Synthetic Biscuit', species: 'Dog' }]], error: '' },
  });
  assert.ok(page.includes(`href="/dashboard/lenses/pets/${id}"`));
  assert.match(page, /aria-label="Open Synthetic Biscuit"/);
});

test('the most urgent open reminder wins; finished ones never need attention', () => {
  const data = [
    { item: 'Done', dueOn: '2026-12-01', status: 'completed', person: 'Alex' },
    { item: 'Dismissed', dueOn: '2026-12-02', status: 'dismissed' },
    { item: 'Later', dueOn: '2026-12-30', status: 'upcoming' },
    { item: 'First', dueOn: '2026-12-20', status: 'overdue', pet: 'Biscuit' },
    { item: 'Undated', status: 'upcoming' },
  ];
  assert.deepEqual(mostUrgent(data, now), { item: 'First', who: 'Biscuit', dueOn: '2026-12-20', daysOverdue: 3 });
  assert.equal(mostUrgent([{ item: 'Today', dueOn: '2026-12-23' }], now)?.daysOverdue, 0);
  assert.equal(mostUrgent(data.slice(0, 2), now), undefined);
  assert.equal(dayName('2026-12-28'), 'Monday, December 28');
});

test('nothing is called urgent or clear until the reminders are known', async () => {
  const show = (answer?: Answer) =>
    render('dashboard/Cards.tsx', 'Attention', { view: reminders, answer, navigate: () => {}, now });
  assert.equal(await show(), '');
  assert.equal(await show({ error: 'Synthetic failure.' }), '');
  assert.match(await show({ items: [[]], error: '' }), /Nothing needs you today/);
  const later = await show({ items: [[{ item: 'Synthetic refill', dueOn: '2026-12-28' }]], error: '' });
  assert.match(later, /Nothing needs you today/);
  assert.match(later, /Next: Synthetic refill, Monday, December 28\./);
  const many = [1, 2, 3, 4].map((n) => ({ item: `Synthetic vaccine ${n}`, dueOn: `2026-12-${18 + n}` }));
  const overdue = await show({ items: [[...many, { item: 'Synthetic check', dueOn: '2026-12-23' }]], error: '' });
  assert.match(overdue, /5 need you/);
  assert.match(overdue, /Overdue by 4 days/);
  assert.match(overdue, /and (<!-- -->)?2(<!-- -->)? more/);
  assert.doesNotMatch(overdue, /Synthetic vaccine 4/);
});

test('what needs you and what is coming up never share a reminder', () => {
  const data = [
    { item: 'Ahead', dueOn: '2026-12-24' },
    { item: 'Today', dueOn: '2026-12-23' },
    { item: 'Late', dueOn: '2026-12-01', pet: 'Biscuit' },
    { item: 'Done', dueOn: '2026-12-01', status: 'completed' },
  ];
  assert.deepEqual(needsYou(data, now).map((row) => [row.item, row.daysOverdue]), [['Late', 22], ['Today', 0]]);
  assert.deepEqual(comingUp(reminders, now).project(data), [{ title: 'Ahead', value: 'Due Thursday, December 24', detail: '' }]);
});

test('a pin is kept per member and perspective, and only the tool name is stored', () => {
  const stored = new Map<string, string>();
  const store = () => ({
    getItem: (key: string) => stored.get(key) ?? null,
    setItem: (key: string, value: string) => void stored.set(key, value),
    removeItem: (key: string) => void stored.delete(key),
  });
  storePin('one', 'personal', 'list_finance_accounts', store);
  assert.equal(loadPin('one', 'personal', store), 'list_finance_accounts');
  assert.equal(loadPin('one', 'household', store), '');
  assert.equal(loadPin('two', 'personal', store), '');
  assert.deepEqual([...stored.values()], ['list_finance_accounts']);
  storePin('one', 'personal', '', store);
  assert.equal(stored.size, 0);
  const blocked = () => {
    throw new DOMException('synthetic', 'SecurityError');
  };
  assert.throws(() => loadPin('one', 'personal', blocked), /could not read your pinned card \(SecurityError\)/);
  assert.throws(
    () => loadPin('one', 'personal', blocked),
    (cause) => /Allow site storage for Sailfold/.test(message(cause)),
  );
  assert.throws(() => storePin('one', 'personal', 'x', blocked), /could not save/);
});

test('a refused card says there is no access and shows nothing from before', async () => {
  const page = await render('dashboard/Cards.tsx', 'DashboardCard', {
    ...card,
    view: reminders,
    answer: { error: 'Synthetic refusal.', denied: true },
  });
  assert.match(page, /You do not have access to this/);
  assert.match(page, /Try again/);
  assert.doesNotMatch(page, /<h3>/);
});

test('an in-app link navigates without reloading, but a modified click is left to the browser', async () => {
  const { followLink } = await load<typeof import('../src/components.tsx')>('components.tsx');
  const visited: string[] = [];
  let prevented = 0;
  const click = (extra: object) =>
    followLink({ button: 0, preventDefault: () => prevented++, ...extra } as never, '/dashboard/lenses', (path) => visited.push(path));
  click({});
  click({ ctrlKey: true });
  click({ button: 1 });
  assert.deepEqual(visited, ['/dashboard/lenses']);
  assert.equal(prevented, 1);
});

test('a card shows its checked time the way this device writes times', async (context) => {
  const calls: unknown[][] = [];
  context.mock.method(Date.prototype, 'toLocaleTimeString', (...args: unknown[]) => (calls.push(args), 'device time'));
  const page = await render('dashboard/Cards.tsx', 'DashboardCard', {
    ...card,
    view: reminders,
    answer: { items: [[]], error: '', checkedAt: now.getTime() },
  });
  assert.match(page, /Checked device time/);
  assert.deepEqual(calls, [[]]);
});
