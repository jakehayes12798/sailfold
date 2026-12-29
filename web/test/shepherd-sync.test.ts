import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { JSDOM } from 'jsdom';

// The portal userscript (scripts/shepherd) run against synthetic page copies. Nothing here comes from a real portal.
const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
const code = read('../../scripts/shepherd/shepherd-sync.user.js');
const expected = JSON.parse(read('../../Sailfold.Tests/Fixtures/shepherd-portal.synthetic.json'));
const base = 'https://petportal.example.test/synthetic-clinic';
const quick = { timeout: 200, interval: 5 };

function page(html: string) {
  const dom = new JSDOM(`<body>${html}</body>`, { url: base, runScripts: 'outside-only' });
  (dom.window as unknown as Record<string, unknown>).__SAILFOLD_TEST__ = true;
  dom.window.eval(code);
  return { document: dom.window.document, sync: (dom.window as unknown as { ShepherdSync: any }).ShepherdSync };
}

const row = (cells: string[]) => `<tr>${cells.map((c) => `<td>${c}</td>`).join('')}</tr>`;
const section = (title: string, headers: string[], rows: string[][], extra = '') =>
  `<section><h2>${title}</h2><table><tr>${headers.map((h) => `<th>${h}</th>`).join('')}</tr>${rows.map(row).join('')}</table>${extra}</section>`;
const loadMore = '<button type="button">Load more</button>';

const biscuit = (weights = [['02/03/2026', '55 lbs']], weightExtra = loadMore) =>
  '<h1>Synthetic Biscuit</h1>' +
  section('Vaccines', ['Vaccine', 'Date given', 'Next due', 'Lot'], [['Rabies', 'Feb 3, 2026', 'Feb 3, 2027', '—']]) +
  section('Weight history', ['Date', 'Weight'], weights, weightExtra) +
  section('Visits', ['Date', 'Description', 'Clinic', 'Price'], [
    ['2026-02-03', 'Exam', 'Synthetic Clinic', '$1.00'],
    ['2026-02-03', 'Nail trim', 'Synthetic Clinic', '$1.00'],
    ['1/15/2025', 'Exam', 'Synthetic Clinic', '$1.00'],
  ]);

const waffle =
  '<h1>Synthetic Waffle</h1>' +
  ['Vaccines', 'Weight', 'Visits'].map((t) => `<section><h2>${t}</h2><p>No records yet.</p></section>`).join('');

/** Makes "Load more" add one row and then disappear, as the portal is expected to. */
function paging(document: Document) {
  for (const button of document.querySelectorAll('button'))
    button.addEventListener('click', () => {
      button.parentElement!.querySelector('table')!.insertAdjacentHTML('beforeend', row(['01/15/2025', '52.5 lbs']));
      button.remove();
    });
  return document;
}

const petList =
  '<nav><a href="/synthetic-clinic/pets">My pets</a><a href="/synthetic-clinic/pets/new">Add</a></nav><ul><li><a href="/synthetic-clinic/pets/a1">One</a></li></ul><button type="button">Load more</button>';

function portal(second = waffle) {
  const list = page(petList);
  const button = list.document.querySelector('button')!;
  button.addEventListener('click', () => {
    list.document.querySelector('ul')!.insertAdjacentHTML('beforeend', '<li><a href="/synthetic-clinic/pets/b2">Two</a></li>');
    button.remove();
  });
  const opened: string[] = [];
  const openPet = async (url: string) => {
    opened.push(url);
    return paging(page(url.endsWith('/a1') ? biscuit() : second).document);
  };
  return { ...list, opened, openPet };
}

const plain = (value: unknown) => JSON.parse(JSON.stringify(value));

test('one run reads every pet and everything behind Load more, in the shape the import command takes', async () => {
  const { document, sync, openPet, opened } = portal();
  const data = await sync.collect(document, base, openPet, quick);
  assert.deepEqual(opened, [`${base}/pets/a1`, `${base}/pets/b2`]);
  assert.deepEqual(plain(data), expected);
  // A rerun on unchanged pages produces the same file, which the import command then finds nothing new in.
  const again = portal();
  assert.deepEqual(plain(await again.sync.collect(again.document, base, again.openPet, quick)), expected);
});

test('the preview lists every record that would be saved', () => {
  const lines: string[] = page('').sync.preview(expected);
  assert.ok(lines.includes('Synthetic Biscuit: 2 visits, 2 weights, 1 vaccinations'));
  assert.ok(lines.includes('  weight 2025-01-15, 52.5 lbs'));
  assert.ok(lines.includes('  vaccination 2026-02-03, Rabies, next due 2027-02-03'));
});

test('an unrecognized layout names what was not found and returns nothing', async () => {
  const cases: [string, RegExp][] = [
    ['<p>Please sign in</p>', /vaccinations heading \(found 0\) was not found on pet page 2.*Nothing was saved/],
    [waffle.replace('<h2>Weight</h2>', '<h2>Growth</h2>'), /weights heading \(found 0\)/],
    [waffle.replace('No records yet.', 'Loading'), /vaccinations rows or a "no records" message/],
    [biscuit([['02/03/2026', '55']]), /weight with a unit \(saw '55'\)/],
    [biscuit([['3 Feb', '55 lbs']]), /readable date \(saw '3 Feb'\)/],
    [biscuit().replace('<th>Weight</th>', '<th>Mass</th>'), /weights column 'weight'/],
    [biscuit().replace('<h1>Synthetic Biscuit</h1>', ''), /pet's name/],
    [waffle + loadMore, /known section for every "Load more"/],
  ];
  for (const [html, message] of cases) {
    const { document, sync, openPet } = portal(html);
    await assert.rejects(sync.collect(document, base, openPet, quick), message);
  }
});

test('a section without a table is empty only when all it says is that there are no records', async () => {
  const cards = (body: string) => waffle.replace('<h2>Visits</h2><p>No records yet.</p>', `<h2>Visits</h2>${body}`);
  for (const body of [
    '<div><p>Exam, no concerns. Next visit in 6 months</p></div>',
    '<div><p>No visit records</p></div><div><p>2025-01-15 Exam</p></div>',
  ]) {
    const { document, sync, openPet } = portal(cards(body));
    await assert.rejects(sync.collect(document, base, openPet, quick), /visits rows or a "no records" message/);
  }
  for (const message of ['No visit records yet.', 'There are no visits on file', 'No service history']) {
    const { document, sync, openPet } = portal(cards(`<p>${message}</p>`));
    const data = await sync.collect(document, base, openPet, quick);
    assert.equal(data.pets[1].visits.length, 0, message);
  }
});

test('every table in a section is read, each by its own headers', () => {
  const earlier = `<table><tr><th>Weight</th><th>Date</th></tr>${row(['50 lbs', '01/15/2024'])}</table>`;
  const { document, sync } = page(biscuit([['02/03/2026', '55 lbs']], earlier));
  assert.deepEqual(
    plain(sync.parsePet(document).weights).map((w: { date: string }) => w.date),
    ['2026-02-03', '2024-01-15'],
  );
});

test('a Load more that adds nothing fails instead of saving part of the history', async () => {
  const { document, sync } = portal();
  const stuck = async () => page(biscuit()).document;
  await assert.rejects(sync.collect(document, base, stuck, quick), /More entries after "Load more" was not found/);
});

test('a page with no pets is refused', async () => {
  const { document, sync } = page('<h1>Sign in</h1>');
  await assert.rejects(sync.collect(document, base, async () => document, quick), /A link to any pet was not found/);
});

test('the page outline shows structure and none of the records', () => {
  const { document, sync } = page(biscuit());
  const outline: string = sync.outline(document.body).join('\n');
  assert.match(outline, /section/);
  assert.doesNotMatch(outline, /Biscuit|Rabies|55|Exam/);
});

test('the page outline leaves out class names and attribute values built from records', () => {
  const { document, sync } = page(
    '<div class="pet-biscuit visit-4821" data-testid="pet-biscuit" id="pet-4821" role="biscuit"><h2 role="heading" aria-label="Biscuit">Weight</h2></div>',
  );
  const outline: string = sync.outline(document.body).join('\n');
  assert.match(outline, /div\[data-testid\]/);
  assert.match(outline, /h2\[role=heading\]/);
  assert.doesNotMatch(outline, /biscuit|4821/i);
});
