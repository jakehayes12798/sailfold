import assert from 'node:assert/strict';
import { test } from 'node:test';
import { length, matching, neighbors, recordings } from '../src/recordings/model.ts';
import { recordingsPath, sectionAt } from '../src/routes.ts';
import { button, click, mount, react, text, tick, type, until, window } from './dom.ts';

const id = (n: number) => `00000000-0000-4000-8000-00000000000${n}`;

// Synthetic rows in the shape list_call_recordings returns.
const row = (n: number, extra: object = {}) => ({
  Id: id(n),
  Subject: 'Sample Person',
  FileName: `sample-${n}.wav`,
  ContentType: 'audio/wav',
  DurationSeconds: 65,
  Counterparty: `Example Clinic ${n}`,
  CalledAt: '2030-01-02T12:00:00Z',
  ImportedAt: '2030-01-03T12:00:00Z',
  Direction: 'incoming',
  CapturedHow: 'phone-app',
  ConsentNote: 'announced',
  Notes: null,
  ExpiresOn: null,
  Expired: false,
  ...extra,
});

function fake(answers: () => object[], tools = ['list_call_recordings']) {
  const calls: unknown[] = [];
  return {
    calls,
    has: (tool: string) => tools.includes(tool),
    call: async (tool: string, args: object) => {
      calls.push([tool, args]);
      return { count: answers().length, recordings: answers() };
    },
  };
}

const show = (gateway: object) => mount('recordings/Recordings.tsx', 'Recordings', { gateway });
const audio = () => window.document.querySelector('audio');
const rowButton = (name: string) =>
  [...window.document.querySelectorAll<HTMLButtonElement>('.recording button')].find((item) => item.textContent!.startsWith(name));
const choose = (name: string) => react.act(async () => rowButton(name)!.click());
const fire = (event: string) => react.act(async () => void audio()!.dispatchEvent(new window.Event(event)));

function canPlay(answer: string) {
  window.HTMLMediaElement.prototype.canPlayType = () => answer as CanPlayTypeResult;
}

test('the recordings page sits under the Lenses menu entry', () => {
  assert.equal(sectionAt(recordingsPath)?.id, 'lenses');
});

test('rows are read, filtered and queued without inventing anything', () => {
  assert.equal(length(65), '1:05');
  assert.equal(length(3723), '1:02:03');
  assert.equal(length(null), '');
  const all = recordings({
    recordings: [row(1), row(2, { Subject: 'Sample Pet', Counterparty: null, DurationSeconds: null, Notes: 'booster' })],
  });
  assert.equal(all[1].title, 'sample-2.wav');
  assert.deepEqual(all[1].facts.find(([label]) => label === 'Length'), ['Length', 'Not stated by the file']);
  assert.deepEqual(matching(all, 'BOOSTER', ''), [all[1]]);
  assert.deepEqual(matching(all, '', 'Sample Person'), [all[0]]);
  assert.equal(neighbors(all, id(1)).next, all[1]);
  assert.equal(neighbors(all, id(1)).previous, undefined);
  assert.deepEqual(neighbors(all, 'gone'), {});
  assert.throws(() => recordings({ recordings: [{}] }), /without an id/);
});

test('choosing a recording plays it from the checked route and the queue steps through the list', async () => {
  const gateway = fake(() => [row(1), row(2)]);
  await show(gateway);
  await until(() => rowButton('Example Clinic 1'), 'the list');
  assert.deepEqual(gateway.calls[0], ['list_call_recordings', { limit: 100 }]);
  assert.equal(audio(), null);

  await choose('Example Clinic 1');
  assert.equal(audio()!.getAttribute('src'), `/api/v1/web/recordings/${id(1)}/audio`);
  assert.match(audio()!.getAttribute('controlslist')!, /nodownload/);
  assert.match(text(), /Consent note/);
  assert.equal(button('Previous recording')!.disabled, true);

  await click('Next recording');
  assert.equal(audio()!.getAttribute('src'), `/api/v1/web/recordings/${id(2)}/audio`);
  await click('Previous recording');
  await fire('ended');
  assert.equal(audio()!.getAttribute('src'), `/api/v1/web/recordings/${id(2)}/audio`);
});

test('a filter narrows the list and the queue', async () => {
  await show(fake(() => [row(1), row(2)]));
  await until(() => rowButton('Example Clinic 1'), 'the list');
  await choose('Example Clinic 1');
  await type('Filter recordings', 'clinic 1');
  assert.equal(rowButton('Example Clinic 2'), undefined);
  assert.equal(button('Next recording')!.disabled, true);
  await type('Filter recordings', 'nothing like this');
  assert.match(text(), /Nothing matches those filters/);
});

test('a refused recording that left the list stops being shown', async () => {
  canPlay('maybe');
  let held = [row(1), row(2)];
  await show(fake(() => held));
  await until(() => rowButton('Example Clinic 1'), 'the list');
  await choose('Example Clinic 1');
  held = [row(2)];
  await fire('error');
  await until(() => !audio() && !rowButton('Example Clinic 1'), 'the revoked recording to leave');
});

test('a failure names a next step, and an unplayable format says so without storage details', async () => {
  canPlay('maybe');
  await show(fake(() => [row(1)]));
  await until(() => rowButton('Example Clinic 1'), 'the list');
  await choose('Example Clinic 1');
  await fire('error');
  assert.match(text(), /could not be played.*Try again/);
  await click('Try again');
  assert.doesNotMatch(text(), /could not be played/);

  canPlay('');
  await fire('error');
  await tick();
  assert.match(text(), /This browser cannot play this audio format/);
  assert.doesNotMatch(text(), /sample-1\.wav|recordings\//);
});

test('a member without the tool, or with no recordings, is told what that means', async () => {
  await show(fake(() => [], []));
  assert.match(text(), /You do not have access to this/);
});

test('an empty list explains how recordings arrive', async () => {
  await show(fake(() => []));
  await until(() => /No call recordings yet/.test(text()), 'the empty state');
  assert.match(text(), /Android app/);
});
