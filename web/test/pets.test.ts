import assert from 'node:assert/strict';
import { test } from 'node:test';
import { byUrgency, care, levelOf, switcherSplit, type Pet } from '../src/lenses/petsModel.ts';
import { button, click, load, open, text, until, window } from './dom.ts';
import { gatewayFor } from './fakeGateway.ts';

const now = new Date(2026, 11, 29, 9);
const pet = (name: string): Pet => ({ id: name.toLowerCase(), name, detail: '' });
const due = (name: string, dueOn: string) => ({ petId: name.toLowerCase(), item: 'Synthetic dose', dueOn });

test('pets are ordered by how urgent they are, then by name', () => {
  const reminders = care(
    [due('Olive', '2027-01-11'), due('Basil', '2026-12-29'), due('Maple', '2026-12-26'), due('Biscuit', '2026-12-29'), due('Fig', '2027-03-01')],
    now,
  );
  const all = ['Pickle', 'Olive', 'Biscuit', 'Fig', 'Basil', 'Maple'].map(pet);
  assert.deepEqual(byUrgency(all, reminders).map((item) => item.name), ['Maple', 'Basil', 'Biscuit', 'Olive', 'Fig', 'Pickle']);
  assert.deepEqual(
    ['Maple', 'Basil', 'Olive', 'Fig'].map((name) => levelOf(reminders.find((item) => item.petId === name.toLowerCase()))),
    ['overdue', 'today', 'soon', 'none'],
  );
  assert.deepEqual(care([{ ...due('Olive', '2027-01-11'), status: 'completed' }], now), []);
});

test('past seven pets the switcher keeps six in the row, always with the one on the page', () => {
  const all = Array.from({ length: 9 }, (_, n) => pet(`Pet ${n + 1}`));
  assert.equal(switcherSplit(all.slice(0, 7), 'pet 1').hidden.length, 0);
  const { shown, hidden } = switcherSplit(all, 'pet 9');
  assert.deepEqual(shown.map((item) => item.name), ['Pet 1', 'Pet 2', 'Pet 3', 'Pet 4', 'Pet 5', 'Pet 9']);
  assert.deepEqual(hidden.map((item) => item.name), ['Pet 6', 'Pet 7', 'Pet 8']);
});

test('a reminder is marked done only after it is confirmed', async () => {
  const id = '00000000-0000-4000-8000-000000000001';
  const fake = gatewayFor({
    list_pets: () => [{ id, name: 'Synthetic Maple', species: 'Cat' }],
    get_upcoming_due: () => [{ id: 'synthetic-reminder', petId: id, item: 'Synthetic dose', dueOn: '2020-01-02' }],
    complete_pet_care_reminder: () => ({}),
  });
  await open('/dashboard/lenses/pets');
  await until(() => text().includes('1 needs you'), 'what needs the member');
  await click('Mark done: Synthetic dose for Synthetic Maple');
  const calls = () => fake.calls.filter((call) => call.tool === 'complete_pet_care_reminder');
  assert.equal(calls().length, 0);
  await click('Confirm');
  await until(() => text().includes('is marked done'), 'the result');
  assert.deepEqual(calls()[0].args, { id: 'synthetic-reminder' });
  assert.ok(window.document.querySelector('.subject-overdue'));
});

test('stored dates are written as words, and a timestamp is left alone', async () => {
  const { dated } = (await load('/src/lenses/dates.ts')) as { dated: (text: string) => string };
  assert.equal(dated('due · 2027-01-05 · vaccine'), 'due · January 5, 2027 · vaccine');
  assert.equal(dated('2026-12-01T10:00:00Z and ref 1234-99-99'), '2026-12-01T10:00:00Z and ref 1234-99-99');
});

test('choosing a person asks for that person’s records, and their name stays out of the address', async () => {
  const fake = gatewayFor({
    list_health_people: () => ({ people: [{ id: 'a', name: 'Synthetic Self', relationship: 'you' }, { id: 'b', name: 'Synthetic Child', relationship: 'child' }] }),
    search_health_records: () => ({ records: [] }),
  });
  await open('/dashboard/lenses/health');
  await until(() => button('SSynthetic Child'), 'the switcher');
  await click('SSynthetic Child');
  await until(() => fake.calls.some((call) => call.tool === 'search_health_records' && call.args.person === 'Synthetic Child'), 'their records');
  assert.equal(window.location.pathname, '/dashboard/lenses/health');
  assert.match(text(), /Records for Synthetic Child/);
});

test('your own records are asked for as me, and refreshing the reminders updates the header too', async () => {
  let rows: unknown[] = [];
  const fake = gatewayFor({
    list_health_people: () => ({ people: [{ id: 'b', name: 'Synthetic Child', relationship: 'child' }, { id: 'a', name: 'Synthetic Self', relationship: 'you' }] }),
    get_health_reminders: () => rows,
  });
  await open('/dashboard/lenses/health');
  await until(() => text().includes('Nothing needs you today'), 'the header');
  assert.deepEqual([...new Set(fake.calls.filter((call) => call.tool === 'get_health_reminders').map((call) => call.args.person))], ['me']);
  rows = [{ item: 'Synthetic new dose', dueOn: '2020-01-02' }];
  await click('Refresh My reminders · next 30 days');
  await until(() => text().includes('1 needs you'), 'the refreshed header');
});

test('Finance says how many accounts and how old the oldest balance is, with no total', async () => {
  gatewayFor({
    list_finance_accounts: () => ({ accounts: [{ name: 'A', currentBalance: 10, retrievedAt: '2026-12-01T12:00:00Z' }, { name: 'B', currentBalance: 20, retrievedAt: '2026-12-05T12:00:00Z' }] }),
  });
  await open('/dashboard/lenses/finance');
  await until(() => text().includes('2 accounts.'), 'the summary');
  assert.match(text(), /oldest was retrieved December 1, 2026/);
  assert.doesNotMatch(window.document.querySelector('.band')!.textContent!, /30/);
});

test('refreshing the accounts list updates the Finance header too', async () => {
  let accounts = [{ name: 'A', currentBalance: 10, retrievedAt: '2026-12-01T12:00:00Z' }];
  gatewayFor({ list_finance_accounts: () => ({ accounts }) });
  await open('/dashboard/lenses/finance');
  await until(() => text().includes('1 account.'), 'the summary');
  accounts = [...accounts, { name: 'B', currentBalance: 20, retrievedAt: '2026-12-05T12:00:00Z' }];
  await click('Refresh My accounts · cached balances');
  await until(() => text().includes('2 accounts.'), 'the refreshed header');
});

test('a people list that fails says why and can be asked again, while your own records stay', async () => {
  let fails = true;
  gatewayFor({
    list_health_people: () => {
      if (fails) throw new Error('Synthetic people failure.');
      return { people: [{ id: 'a', name: 'Synthetic Self', relationship: 'you' }, { id: 'b', name: 'Synthetic Child', relationship: 'child' }] };
    },
    get_health_reminders: () => [],
  });
  await open('/dashboard/lenses/health');
  await until(() => text().includes('could not list whose records you can see'), 'the failure');
  assert.match(text(), /My reminders/);
  fails = false;
  await click('Try again');
  await until(() => text().includes('Synthetic Child'), 'the person switcher');
  assert.doesNotMatch(text(), /could not list/);
});

test('switching person closes the photos opened for the last one', async () => {
  gatewayFor({
    list_health_people: () => ({ people: [{ id: 'a', name: 'Synthetic Self', relationship: 'you' }, { id: 'b', name: 'Synthetic Child', relationship: 'child' }] }),
    search_health_records: () => ({ records: [{ id: 'record-1', display: 'Synthetic visit' }] }),
    list_attachments: () => ({ attachments: [] }),
  });
  await open('/dashboard/lenses/health');
  await until(() => text().includes('Synthetic visit') && text().includes('Synthetic Child'), 'the records and switcher');
  await click('Photos and videos for Synthetic visit');
  await until(() => text().includes('Close photos and videos'), 'the gallery');
  await click('SSynthetic Child');
  await until(() => text().includes('Records for Synthetic Child'), 'the other person');
  assert.doesNotMatch(text(), /Close photos and videos/);
});
