import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { after, before, test } from 'node:test';
import { createElement, type FunctionComponent } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { createServer, type ViteDevServer } from 'vite';
import type { Send } from '@sailfold/shared/client';
import { views } from '@sailfold/shared/lensViews';
import { petDetails } from '@sailfold/shared/petDetails';
import { webGateway } from '../src/gateway.ts';
import type { Snapshot } from '@sailfold/shared/query';
import { createQueries, type Caller, type Request } from '../src/useToolQuery.ts';
import { lensPath, lensRoute, lenses } from '../src/lenses/routes.ts';
import { sectionAt } from '../src/routes.ts';

const pet = '0f8fad5b-d9cb-469f-a165-70867728950e';
const everything = { has: () => true };

let vite: ViteDevServer;
before(async () => {
  vite = await createServer({
    root: new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'),
    logLevel: 'error',
    appType: 'custom',
    server: { middlewareMode: true, ws: false, watch: null },
  });
});
after(() => vite.close());

async function render(file: string, name: string, props: object): Promise<string> {
  const module = (await vite.ssrLoadModule(`/src/${file}`)) as Record<string, FunctionComponent<any>>;
  return renderToStaticMarkup(createElement(module[name], props));
}

const page = (path: string, gateway: object = everything) =>
  render('lenses/LensPages.tsx', 'Lenses', {
    path,
    connection: { ready: true, gateway },
    onReconnect: () => {},
    navigate: () => {},
  });

test('every Lens and pet has an address that reads back the same, under the Lenses menu entry', () => {
  assert.deepEqual(lensRoute(lensPath()), {});
  for (const lens of lenses) {
    assert.equal(lensRoute(`${lensPath(lens.id)}/`)?.lens?.id, lens.id);
    assert.equal(sectionAt(lensPath(lens.id))?.id, 'lenses');
  }
  assert.equal(lensPath('pets', pet.toUpperCase()), `/dashboard/lenses/pets/${pet}`);
  assert.equal(lensRoute(lensPath('pets', pet))?.petId, pet);
  assert.equal(lensPath('pets', 'not-a-pet'), '/dashboard/lenses/pets');
});

test('an address with no page is refused rather than guessed', () => {
  for (const path of [
    '/dashboard/lenses/vehicles',
    '/dashboard/lenses/pets/not-a-pet',
    `/dashboard/lenses/health/${pet}`,
    `/dashboard/lenses/pets/${pet}/more`,
  ])
    assert.equal(lensRoute(path), undefined, path);
});

test('the catalog links only the Lenses the Gateway offers, and says which are not available', async () => {
  const html = await page('/dashboard/lenses', { has: (tool: string) => tool === 'list_pets' });
  assert.match(html, /href="\/dashboard\/lenses\/pets"/);
  assert.doesNotMatch(html, /href="\/dashboard\/lenses\/(health|finance)"/);
  assert.equal(html.match(/Not available to your account/g)?.length, 2);
});

test('a deep link to a Lens without access shows no records', async () => {
  const html = await page('/dashboard/lenses/finance', { has: () => false });
  assert.match(html, /You do not have access to this/);
  assert.doesNotMatch(html, /records-section/);
});

test('a Lens explains what only other Sailfold apps do', async () => {
  const health = await page('/dashboard/lenses/health');
  assert.match(health, /Not in the web app/);
  assert.match(health, /Health Connect is an Android service/);
  // Everything in Finance is built, so there is nothing to list.
  assert.doesNotMatch(await page('/dashboard/lenses/finance'), /Not in the web app/);
});

test('a pet address opens the pet beside the list, and only with access to the record', async () => {
  const open = await page(lensPath('pets', pet));
  assert.match(open, /lens-split lens-split-open/);
  assert.match(open, /aria-label="Household pets"/);
  assert.match(open, /aria-label="Profile and care"/);
  const denied = await page(lensPath('pets', pet), { has: (tool: string) => tool === 'list_pets' });
  assert.match(denied, /You do not have access to this/);
  assert.doesNotMatch(denied, /Profile and care/);
});

test('a pet page shows the profile photo control only with access to the record and its photos', async () => {
  assert.match(await page(lensPath('pets', pet)), /aria-label="Profile photo"/);
  for (const missing of ['list_attachments', 'get_pet_record'])
    assert.doesNotMatch(await page(lensPath('pets', pet), { has: (tool: string) => tool !== missing }), /aria-label="Profile photo"/);
});

test('the filter is restored from the history entry and narrows the rows', async () => {
  const items = [
    { title: 'Synthetic Biscuit', detail: 'Cat', petId: pet },
    { title: 'Synthetic Pickle', detail: 'Dog' },
  ];
  const props = {
    title: 'Household pets',
    items,
    columns: { title: 'Pet', detail: 'Species' },
    filterable: true,
    filterKey: 'list_pets',
    link: (item: { petId?: string }) => (item.petId ? lensPath('pets', item.petId) : undefined),
    open: () => {},
  };
  Object.assign(globalThis, { history: { state: { filters: { list_pets: 'dog' } } } });
  try {
    const html = await render('lenses/Records.tsx', 'RecordList', props);
    assert.match(html, /value="dog"/);
    assert.match(html, /1 of 2 loaded match/);
    assert.match(html, /Synthetic Pickle/);
    assert.doesNotMatch(html, /Synthetic Biscuit/);
  } finally {
    Reflect.deleteProperty(globalThis, 'history');
  }
  const all = await render('lenses/Records.tsx', 'RecordList', props);
  assert.ok(all.includes(`href="${lensPath('pets', pet)}"`));
});

test('a long list shows ten rows until asked for all', async () => {
  const items = Array.from({ length: 11 }, (_, index) => ({ title: `Synthetic row ${index}`, detail: '' }));
  const html = await render('lenses/Records.tsx', 'RecordList', { title: 'Rows', items, filterKey: 'x', open: () => {} });
  assert.match(html, /Show all \(11\)/);
  assert.doesNotMatch(html, /Synthetic row 10</);
});

test('a record that is not a fact is shown as a warning, in a table and in a list', async () => {
  const items = views
    .find((view) => view.tool === 'search_health_records')!
    .project({
      records: [
        { display: 'Synthetic procedure', status: 'current', didNotHappen: true, fhirStatus: 'not-done' },
        { display: 'Synthetic visit', status: 'current', didNotHappen: false },
      ],
    });
  const props = { title: 'Rows', items, filterKey: 'x', open: () => {} };
  const table = await render('lenses/Records.tsx', 'RecordList', { ...props, columns: { title: 'Record', detail: 'Date', value: 'Status' } });
  assert.match(table, /<td class="flagged">Not done<\/td>/);
  assert.match(table, /<td>current<\/td>/);
  const list = await render('lenses/Records.tsx', 'RecordList', props);
  assert.match(list, /<p class="flagged">Not done<\/p>/);
  assert.match(list, /<p>current<\/p>/);
});

/** A Gateway that answers every tool call with the given result. */
async function gatewayAnswering(result: object) {
  const calls: { name: string; arguments: object }[] = [];
  const send: Send = async (_url, options) => {
    const { id, method, params } = JSON.parse(options.body as string);
    if (method === 'tools/call') calls.push(params);
    const answer =
      method === 'initialize'
        ? { protocolVersion: '2025-11-25' }
        : method === 'tools/list'
          ? { tools: [...views.map((view) => ({ name: view.tool })), { name: 'get_pet_record' }] }
          : result;
    return new Response(JSON.stringify({ jsonrpc: '2.0', id, result: answer }), {
      headers: { 'content-type': 'application/json' },
    });
  };
  const gateway = webGateway('synthetic-token', () => {}, send);
  await gateway.connect();
  return { gateway, calls };
}

const answer = (data: unknown) => ({ content: [{ type: 'text', text: JSON.stringify(data) }] });

/** Asks one question and resolves when it has an answer or an error. */
function settled(gateway: Caller, request: Request) {
  return new Promise<Snapshot<unknown>>((resolve) => {
    const queries = createQueries(() => {
      const [next] = queries.answers(gateway, [request]);
      if (next.items || next.error) resolve(next);
    });
    queries.sync(gateway, [request], '0');
  });
}

test('the Health, Finance and Pets views ask only for the signed-in member’s own or household data', async () => {
  const { gateway, calls } = await gatewayAnswering(answer([]));
  for (const view of views) await settled(gateway, view);
  assert.deepEqual(
    calls.map((call) => call.arguments).filter((args) => 'person' in args).map((args) => (args as { person: string }).person),
    ['me', 'me', 'me'],
  );
});

test('a refusal from the Gateway is shown as denied, with its cause and no rows', async () => {
  const { gateway } = await gatewayAnswering({ isError: true, content: [{ type: 'text', text: 'access' }] });
  const state = await settled(gateway, petDetails(pet));
  assert.equal(state.denied, true);
  assert.equal(state.items, undefined);
  assert.match(state.error, /get pet record\. Access denied/);
});

test('a failed tool is not reported as denied, and an unexpected answer shows no rows', async () => {
  const failed = await settled((await gatewayAnswering({ isError: true, content: [] })).gateway, views[0]);
  assert.equal(failed.denied, undefined);
  assert.match(failed.error, /The tool failed/);
  const other = await gatewayAnswering(answer({ profile: { id: 'another' } }));
  const wrongPet = await settled(other.gateway, petDetails(pet));
  assert.equal(wrongPet.items, undefined);
  assert.match(wrongPet.error, /different pet/);
});

test('the Lens styles use no class name that the app-wide styles also define', () => {
  const names = (file: string) =>
    new Set(
      [...readFileSync(new URL(`../src/${file}`, import.meta.url), 'utf8').matchAll(/^\s*\.([a-z][a-z0-9-]*)/gm)].map((match) => match[1]),
    );
  const shared = names('styles.css');
  // `.actions`, `.page` and `.review` are shared on purpose.
  const reused = new Set(['actions', 'page', 'review']);
  assert.deepEqual([...names('lenses/lenses.css')].filter((name) => shared.has(name) && !reused.has(name)), []);
});

test('every "Not in the web app" entry can render', async () => {
  const { elsewhere } = (await vite.ssrLoadModule('/src/lenses/LensPages.tsx')) as { elsewhere: Record<string, string[]> };
  const { capability } = await import('@sailfold/shared/capabilities');
  for (const id of Object.values(elsewhere).flat()) assert.notEqual(capability(id).support.web.status, 'available', id);
});
