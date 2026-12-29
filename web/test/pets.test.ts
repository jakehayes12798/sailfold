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
    list_health_people: () => ({ people: [{ id: 'a', name: 'Synthetic Self', relationship: 'self' }, { id: 'b', name: 'Synthetic Child', relationship: 'child' }] }),
    search_health_records: () => ({ records: [] }),
  });
  await open('/dashboard/lenses/health');
  await until(() => button('SSynthetic Child'), 'the switcher');
  await click('SSynthetic Child');
  await until(() => fake.calls.some((call) => call.tool === 'search_health_records' && call.args.person === 'Synthetic Child'), 'their records');
  assert.equal(window.location.pathname, '/dashboard/lenses/health');
  assert.match(text(), /Records for Synthetic Child/);
});
