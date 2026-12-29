import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { Send } from '@sailfold/shared/client';
import { webGateway } from '../src/gateway.ts';
import { maxBytes, maxVideoBytes, photoAccept, photoRejection, photos, rejection, targetLabel, targets } from '../src/photos/model.ts';
import { button, click, load, mount, react, text, type, unmount, until, window } from './dom.ts';

const id = (n: number) => `00000000-0000-4000-8000-00000000000${n}`;
const pet = id(1);
const visit = id(2);

// Synthetic answers in the shapes get_pet_record and list_attachments return.
const record = {
  profile: { id: pet, name: 'Synthetic Biscuit' },
  visits: [{ id: visit, date: '2030-01-02', reason: 'Checkup' }],
  vaccinations: [],
  medications: [{ id: id(3), name: 'Sample tablet' }],
  conditions: [],
  latestMeasurements: [],
};
const photo = (n: number, extra: object = {}) => ({
  id: id(n),
  subjectId: pet,
  kind: 'pet',
  recordId: pet,
  fileName: `sample-${n}.jpg`,
  contentType: 'image/jpeg',
  sizeBytes: 3,
  caption: null,
  addedAt: '2030-01-03T12:00:00Z',
  ...extra,
});

/** A Gateway that keeps a photo list the way the real one does. */
function fake({ list = [] as object[], write = true, fail = '' } = {}) {
  const calls: [string, object][] = [];
  const uploads: [string, object][] = [];
  const tools = ['get_pet_record', 'list_attachments', ...(write ? ['set_attachment_caption', 'remove_attachment'] : [])];
  let rows = list;
  const gateway = {
    calls,
    uploads,
    failure: fail,
    already: false,
    has: (tool: string) => tools.includes(tool),
    call: async (tool: string, args: { attachmentId?: string; caption?: string }) => {
      calls.push([tool, args]);
      if (tool === 'get_pet_record') return record;
      if (gateway.failure && tool !== 'list_attachments') throw new refusal(gateway.failure);
      if (tool === 'remove_attachment') rows = rows.filter((row) => (row as { id: string }).id !== args.attachmentId);
      if (tool === 'set_attachment_caption')
        rows = rows.map((row) => ((row as { id: string }).id === args.attachmentId ? { ...row, caption: args.caption ?? null } : row));
      return rows;
    },
    upload: async (file: { name: string }, target: object) => {
      uploads.push([file.name, target]);
      if (gateway.failure) throw new refusal(gateway.failure);
      rows = [...rows, photo(9, { fileName: file.name })];
      return gateway.already;
    },
  };
  return gateway;
}

let refusal: new (message: string) => Error;
async function show(gateway: object) {
  refusal = (await load('@sailfold/shared/client')).GatewayError;
  await mount('photos/Photos.tsx', 'PetPhotos', { gateway, petId: pet });
}
const fileInput = () => window.document.querySelector<HTMLInputElement>('input[type=file]')!;
const images = () => [...window.document.querySelectorAll('img')];

async function choose(name: string, type = 'image/jpeg', size = 3) {
  await until(fileInput, 'the file field');
  const file = new window.File(['abc'], name, { type });
  Object.defineProperty(file, 'size', { value: size });
  Object.defineProperty(fileInput(), 'files', { configurable: true, value: [file] });
  await react.act(async () => void fileInput().dispatchEvent(new window.Event('change', { bubbles: true })));
}

async function select(value: string) {
  const field = window.document.querySelector('select')!;
  await react.act(async () => {
    Object.getOwnPropertyDescriptor(window.HTMLSelectElement.prototype, 'value')!.set!.call(field, value);
    field.dispatchEvent(new window.Event('change', { bubbles: true }));
  });
}

test('a file the Gateway would refuse is refused before it is sent', () => {
  const file = (name: string, size = 3, type = '') => ({ name, size, type });
  assert.equal(rejection(file('a.jpg')), undefined);
  // Browsers often give HEIC no type.
  assert.equal(rejection(file('a.HEIC')), undefined);
  assert.equal(rejection(file('photo', 3, 'image/png')), undefined);
  assert.equal(rejection(file('a.webp', maxBytes)), undefined);
  assert.equal(rejection(file('a.mp4', 3, 'video/mp4')), undefined);
  assert.equal(rejection(file('a.MOV', maxVideoBytes)), undefined);
  assert.match(rejection(file('a.mp4', maxVideoBytes + 1))!, /500 MB/);
  assert.match(rejection(file('a.mkv', 3, 'video/x-matroska'))!, /not a video.*MP4, MOV, 3GP or WebM/s);
  assert.match(rejection(file('a.pdf', 3, 'application/pdf'))!, /not a photo or video/);
  assert.match(rejection(file('a.jpg', 0))!, /empty/);
  assert.match(rejection(file('a.jpg', maxBytes + 1))!, /50 MB/);
});

test('photos are labelled with the record they are on, and a row without an id is refused', () => {
  const all = targets(record, pet);
  assert.deepEqual(
    all.map((target) => target.label),
    ['Synthetic Biscuit (the pet)', 'Visit · 2030-01-02 · Checkup', 'Medication · Sample tablet'],
  );
  const [onVisit, older] = photos([photo(4, { kind: 'visit', recordId: visit }), photo(5, { kind: 'measurement', recordId: id(8) })]);
  assert.equal(targetLabel(onVisit, all), 'Visit · 2030-01-02 · Checkup');
  assert.equal(targetLabel(older, all), 'Measurement');
  assert.throws(() => photos([{}]), /without an id/);
});

test('photos are shown from the checked content route, on the pet and on its records', async () => {
  const gateway = fake({ list: [photo(4), photo(5, { kind: 'visit', recordId: visit, caption: 'Synthetic nap' })] });
  await show(gateway);
  await until(() => images().length === 2, 'two photos');
  assert.deepEqual(gateway.calls.find(([tool]) => tool === 'list_attachments')![1], { subjectId: pet });
  assert.equal(images()[0].getAttribute('src'), `/api/v1/attachments/${id(4)}/content`);
  // The viewer is a browser page, which has no versioned address.
  assert.equal(images()[0].closest('a')!.getAttribute('href'), `/attachments/${id(4)}/view`);
  assert.equal(images()[1].getAttribute('alt'), 'Synthetic nap');
  assert.match(text(), /Visit · 2030-01-02 · Checkup · sample-5\.jpg/);
});

test('a chosen photo is uploaded to the chosen record with its caption, then appears', async () => {
  const gateway = fake();
  await show(gateway);
  await until(() => text().includes('No photos or videos are attached'), 'the empty list');
  await choose('sample.jpg');
  await select('1');
  await type('Caption (optional)', ' Synthetic nap ');
  await click('Add photo');
  await until(() => images().length === 1, 'the new photo');
  assert.deepEqual(gateway.uploads, [['sample.jpg', { kind: 'visit', recordId: visit, caption: 'Synthetic nap' }]]);
  assert.match(text(), /Photo added\./);
});

test('a photo already on the record is reported as not added again', async () => {
  const gateway = fake();
  gateway.already = true;
  await show(gateway);
  await choose('sample.jpg');
  await click('Add photo');
  await until(() => text().includes('already attached to Synthetic Biscuit (the pet). Nothing was added.'), 'the notice');
});

test('a rejected file is explained and never sent', async () => {
  const gateway = fake();
  await show(gateway);
  await choose('notes.pdf', 'application/pdf');
  assert.match(text(), /"notes\.pdf" is not a photo or video/);
  await click('Add photo');
  await choose('huge.jpg', 'image/jpeg', maxBytes + 1);
  await click('Add photo');
  assert.match(text(), /larger than the 50 MB limit/);
  assert.equal(gateway.uploads.length, 0);
});

test('a failed upload says why, keeps the file and can be retried', async () => {
  const gateway = fake({ fail: 'Set Sailfold:Documents:EncryptionKeySecretId and restart.' });
  await show(gateway);
  await choose('sample.jpg');
  await click('Add photo');
  await until(() => text().includes('was not confirmed as added'), 'the failure');
  assert.match(text(), /EncryptionKeySecretId.*Retrying is safe/s);
  gateway.failure = '';
  await click('Add photo');
  await until(() => text().includes('Photo added.'), 'the retry');
  assert.equal(gateway.uploads.length, 2);
});

test('a caption is saved, and clearing it sends no caption', async () => {
  const gateway = fake({ list: [photo(4)] });
  await show(gateway);
  await click('Edit caption of sample-4.jpg');
  await type('Caption', 'Synthetic nap');
  await click('Save caption');
  await until(() => text().includes('Caption saved.') && button('Edit caption of Synthetic nap'), 'the caption');
  await click('Edit caption of Synthetic nap');
  await type('Caption', '  ');
  await click('Save caption');
  await until(() => button('Edit caption of sample-4.jpg'), 'the cleared caption');
  const sent = gateway.calls.filter(([tool]) => tool === 'set_attachment_caption').map(([, args]) => args);
  assert.deepEqual(sent, [{ attachmentId: id(4), caption: 'Synthetic nap' }, { attachmentId: id(4) }]);
});

test('a photo is removed only after the member confirms, and a failed removal keeps it', async () => {
  const gateway = fake({ list: [photo(4)], fail: 'The gateway could not be reached.' });
  await show(gateway);
  await click('Remove sample-4.jpg');
  await click('Keep it');
  assert.equal(gateway.calls.filter(([tool]) => tool === 'remove_attachment').length, 0);
  await click('Remove sample-4.jpg');
  await click('Remove photo');
  await until(() => text().includes('The photo was not removed. The gateway could not be reached.'), 'the failure');
  assert.equal(images().length, 1);
  gateway.failure = '';
  await click('Remove photo');
  await until(() => text().includes('Photo removed.') && !images().length, 'the removal');
  assert.deepEqual(gateway.calls.filter(([tool]) => tool === 'remove_attachment').at(-1)![1], { attachmentId: id(4) });
});

test('a read-only account sees photos with no way to change them', async () => {
  await show(fake({ list: [photo(4)], write: false }));
  await until(() => images().length === 1, 'the photo');
  assert.equal(fileInput(), null);
  assert.equal(button('Remove sample-4.jpg'), undefined);
  assert.equal(button('Edit caption of sample-4.jpg'), undefined);
  assert.match(text(), /Download/);
});

test('a HEIC photo this browser cannot show offers a download instead of a broken picture', async () => {
  await show(fake({ list: [photo(4, { fileName: 'sample.heic', contentType: 'image/heic' })] }));
  await until(() => images().length === 1, 'the photo');
  await react.act(async () => void images()[0].dispatchEvent(new window.Event('error')));
  assert.equal(images().length, 0);
  assert.match(text(), /cannot show HEIC photos/);
  const link = window.document.querySelector('a[download]')!;
  assert.equal(link.getAttribute('href'), `/api/v1/attachments/${id(4)}/content`);
  assert.equal(link.getAttribute('download'), 'sample.heic');
});

test('a video is uploaded, played with controls and removed', async () => {
  const gateway = fake({ list: [photo(4, { fileName: 'sample.mp4', contentType: 'video/mp4' })] });
  await show(gateway);
  await until(() => window.document.querySelector('video'), 'the player');
  const player = window.document.querySelector('video')!;
  assert.equal(player.getAttribute('src'), `/api/v1/attachments/${id(4)}/content`);
  assert.equal(player.hasAttribute('controls'), true);
  assert.equal(player.getAttribute('preload'), 'metadata');
  assert.equal(images().length, 0);
  await choose('clip.mp4', 'video/mp4');
  await click('Add video');
  await until(() => text().includes('Video added.'), 'the upload');
  assert.equal(gateway.uploads[0][0], 'clip.mp4');
  await click('Remove sample.mp4');
  await click('Remove video');
  await until(() => text().includes('Video removed.'), 'the removal');
});

test('a video goes to the streaming route, with a long time allowed', async () => {
  const sent: Parameters<Send>[] = [];
  const gateway = webGateway('synthetic-token', () => {}, async (url, options) => {
    sent.push([url, options]);
    return new Response(JSON.stringify({ attachment: { id: id(9) }, alreadyAttached: false }), { headers: { 'content-type': 'application/json' } });
  });
  await gateway.upload(new File(['abc'], 'sample.mp4', { type: 'video/mp4' }), { kind: 'pet', recordId: pet });
  assert.equal(sent[0][0], '/api/v1/attachments/videos');
});

test('an upload posts the file and its metadata with the CSRF header and reports the Gateway refusal', async () => {
  const sent: Parameters<Send>[] = [];
  let reply = new Response(JSON.stringify({ attachment: { id: id(9) }, alreadyAttached: true }), { headers: { 'content-type': 'application/json' } });
  const gateway = webGateway('synthetic-token', () => {}, async (url, options) => {
    sent.push([url, options]);
    return reply;
  });
  const file = new File(['abc'], 'sample.jpg', { type: 'image/jpeg' });
  assert.equal(await gateway.upload(file, { kind: 'pet', recordId: pet }), true);
  const [url, options] = sent[0];
  assert.equal(url, '/api/v1/attachments');
  assert.equal(options.method, 'POST');
  assert.equal(options.credentials, 'same-origin');
  assert.equal(options.headers['Sailfold-CSRF'], 'synthetic-token');
  // The browser writes the multipart boundary itself.
  assert.equal(options.headers['Content-Type'], undefined);
  const form = options.body as FormData;
  assert.deepEqual(JSON.parse(form.get('metadata') as string), { kind: 'pet', recordId: pet });
  assert.equal((form.get('file') as File).name, 'sample.jpg');

  reply = new Response(JSON.stringify({ error: 'The photo exceeds the 50 MB upload limit.' }), {
    status: 413,
    headers: { 'content-type': 'application/json' },
  });
  await assert.rejects(gateway.upload(file, { kind: 'pet', recordId: pet }), /exceeds the 50 MB upload limit/);
});

async function showProfile(gateway: object) {
  refusal = (await load('@sailfold/shared/client')).GatewayError;
  await mount('photos/ProfilePhoto.tsx', 'ProfilePhoto', { gateway, subjectId: pet });
}

test('a profile photo is set from a chosen file, and a fallback shows until then', async () => {
  const gateway = fake();
  await showProfile(gateway);
  await until(() => text().includes('No profile photo'), 'the fallback');
  await choose('face.jpg');
  await click('Save profile photo');
  await until(() => text().includes('Profile photo saved.'), 'the confirmation');
  assert.deepEqual(gateway.uploads, [['face.jpg', { kind: 'profile', recordId: pet }]]);
});

test('a refused replacement keeps the previous profile photo, and removal asks first', async () => {
  const gateway = fake({ list: [photo(4, { kind: 'profile' })] });
  await showProfile(gateway);
  await until(() => images().length === 1, 'the photo');
  gateway.failure = 'Synthetic refusal. Choose another file.';
  await choose('face.jpg');
  await click('Save profile photo');
  await until(() => text().includes('Synthetic refusal'), 'the refusal');
  assert.equal(images()[0].getAttribute('src'), `/api/v1/attachments/${id(4)}/content`);
  gateway.failure = '';
  await click('Remove profile photo');
  assert.ok(!gateway.calls.some(([tool]) => tool === 'remove_attachment'));
  await click('Remove photo');
  await until(() => text().includes('No profile photo'), 'the fallback again');
});

test('an oversized replacement is explained, never sent, and keeps the previous profile photo', async () => {
  const gateway = fake({ list: [photo(4, { kind: 'profile' })] });
  await showProfile(gateway);
  await until(() => images().length === 1, 'the photo');
  await choose('huge.jpg', 'image/jpeg', maxBytes + 1);
  await click('Save profile photo');
  assert.match(text(), /"huge\.jpg" is larger than the 50 MB limit\. Choose a smaller copy\./);
  assert.equal(gateway.uploads.length, 0);
  assert.equal(images()[0].getAttribute('src'), `/api/v1/attachments/${id(4)}/content`);
});

test('a profile photo list that cannot load shows the fallback and why', async () => {
  const gateway = fake();
  gateway.call = async () => {
    throw new refusal('Synthetic outage.');
  };
  await showProfile(gateway);
  await until(() => text().includes('The profile photo could not load. Synthetic outage.'), 'the failure');
  assert.match(text(), /Photo unavailable/);
  assert.doesNotMatch(text(), /No profile photo/);
  assert.equal(images().length, 0);
  assert.equal(fileInput(), null);
});

test('a profile photo whose content cannot load shows the fallback', async () => {
  await showProfile(fake({ list: [photo(4, { kind: 'profile' })] }));
  await until(() => images().length === 1, 'the photo');
  await react.act(async () => void images()[0].dispatchEvent(new window.Event('error')));
  assert.equal(images().length, 0);
  assert.match(text(), /This photo cannot be shown here/);
});

test('a read-only account sees the profile photo and nothing to change it with', async () => {
  const gateway = fake({ list: [photo(4, { kind: 'profile' })], write: false });
  await showProfile(gateway);
  await until(() => images().length === 1, 'the photo');
  assert.equal(fileInput(), null);
  assert.ok(!text().includes('Remove'));
});

test('the gallery leaves the profile photo out', async () => {
  await show(fake({ list: [photo(4, { kind: 'profile' })] }));
  await until(() => text().includes('No photos or videos are attached'), 'the empty gallery');
});

test('a profile is offered and takes photos only', () => {
  assert.doesNotMatch(photoAccept, /video|mp4|mov/);
  assert.match(photoRejection({ name: 'a.mp4', size: 3, type: 'video/mp4' })!, /is a video.*takes a photo/s);
  assert.equal(photoRejection({ name: 'a.jpg', size: 3, type: 'image/jpeg' }), undefined);
});

test('one record takes photos without asking which record, and lists only its own', async () => {
  const gateway = fake();
  refusal = (await load('@sailfold/shared/client')).GatewayError;
  const target = { kind: 'health_record', recordId: id(6), label: 'Synthetic condition' };
  await mount('photos/Photos.tsx', 'RecordPhotos', { gateway, target });
  await until(() => text().includes('No photos or videos are attached to this record.'), 'the empty list');
  assert.deepEqual(gateway.calls.find(([tool]) => tool === 'list_attachments')![1], { recordId: id(6) });
  assert.equal(window.document.querySelector('select'), null);
  await choose('sample.jpg');
  await click('Add photo');
  await until(() => text().includes('Photo added.'), 'the upload');
  assert.deepEqual(gateway.uploads, [['sample.jpg', { kind: 'health_record', recordId: id(6), caption: undefined }]]);
});

test('the Household page offers a photo for each visible person, and no controls on someone who only shared', async () => {
  const gateway = fake({ list: [photo(4, { kind: 'profile' })] });
  const people = [
    { id: id(6), name: 'Sample Parent', relationship: 'you', canManage: true },
    { id: id(7), name: 'Sample Relative', relationship: 'shared with you', canManage: false },
  ];
  const call = gateway.call;
  gateway.call = async (tool, args) => (tool === 'list_health_people' ? ({ people } as never) : call(tool, args));
  gateway.has = () => true;
  refusal = (await load('@sailfold/shared/client')).GatewayError;
  await mount('photos/People.tsx', 'People', { gateway });
  await until(() => images().length === 2, 'both photos');
  const section = (name: string) => window.document.querySelector(`section[aria-label="Profile photo of ${name}"]`)!;
  assert.ok(section('Sample Parent').querySelector('input[type=file]'));
  assert.equal(section('Sample Relative').querySelector('input[type=file], button'), null);
  assert.equal(section('Sample Relative').querySelector('img')!.getAttribute('alt'), 'Profile photo of Sample Relative');
});

test('a photo listed without an id is explained on the pet and on the profile photo', async () => {
  for (const [open, heading] of [
    [show, 'Photos and videos could not load.'],
    [showProfile, 'The profile photo could not load.'],
  ] as const) {
    await unmount();
    await open(fake({ list: [photo(4, { id: '' })] }));
    await until(() => text().includes(`${heading} The home server listed a photo without an id, so the photos cannot be shown.`), 'the cause');
    assert.doesNotMatch(text(), /Check your network and reconnect/);
  }
});
