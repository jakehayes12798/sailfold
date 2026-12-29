// Drives the admin explorer in a DOM against a synthetic Gateway: paging, and its empty, loading and error states.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { RowsRequest, Table } from '../src/admin/api.ts';
import { button, click, open, react, text, type, until, window } from './dom.ts';

const column = (name: string, primaryKey = false) => ({
  name,
  type: 'text',
  nullable: false,
  primaryKey,
  visible: true,
  queryable: true,
});
const visit: Table = {
  name: 'pets.visit',
  schema: 'pets',
  view: false,
  columns: [column('Id', true), column('Reason')],
  foreignKeys: [],
  referencedBy: [],
  indexes: [],
  constraints: [],
};

type Answer = { status?: number; body: unknown };
type Route = (body: unknown) => Answer | Promise<Answer>;

const noStatus = { migrations: [], freshness: [], failures: [] };

/** A page of `total` synthetic rows, as the Gateway would answer the request. */
function page(request: RowsRequest, total: number): Answer {
  const size = request.limit ?? 25;
  const first = Number(request.cursor?.replace('after-', '') ?? 0);
  const rows = Array.from({ length: Math.max(0, Math.min(size, total - first)) }, (_, i) => ({
    Id: `row-${first + i + 1}`,
    Reason: `Synthetic reason ${first + i + 1}`,
  }));
  const hasMore = first + rows.length < total;
  const nextCursor = hasMore ? `after-${first + size}` : null;
  return { body: { table: request.table, total, items: rows, nextCursor, hasMore, hidden: [] } };
}

/** Signs an administrator in on the admin address and answers the explorer's requests. */
function explorer(routes: Partial<Record<'tables' | 'status' | 'rows' | 'find', Route>> = {}) {
  const calls: { path: string; body: unknown }[] = [];
  const all: Record<string, Route> = {
    tables: () => ({ body: { tables: [visit] } }),
    status: () => ({ body: noStatus }),
    rows: (request) => page(request as RowsRequest, 60),
    find: () => ({ body: { matches: [] } }),
    ...routes,
  };
  globalThis.fetch = (async (url: string, options?: RequestInit) => {
    if (url === '/api/v1/web/session')
      return Response.json({
        configured: true,
        signedIn: true,
        access: 'write',
        name: 'Alex',
        csrfToken: 'synthetic-token',
        adminSite: true,
        admin: { here: true, url: 'https://sailfold.example:8443/dashboard/admin' },
      });
    const path = url.replace('/api/v1/web/admin/', '');
    const body = options?.body === undefined ? undefined : JSON.parse(options.body as string);
    calls.push({ path, body });
    const answer = await all[path](body);
    return Response.json(answer.body, { status: answer.status ?? 200 });
  }) as typeof fetch;
  return { calls, asked: () => calls.filter((c) => c.path === 'rows').map((c) => c.body as RowsRequest) };
}

/** An answer that waits until the test releases it. */
function held(answer: Answer) {
  let release = () => {};
  const promise = new Promise<Answer>((resolve) => (release = () => resolve(answer)));
  return { route: () => promise, release: () => react.act(async () => release()) };
}

const alert = () => window.document.querySelector('[role="alert"] p')?.textContent;
const loading = () => [...window.document.querySelectorAll('[role="status"]')].some((e) => e.textContent?.startsWith('Loading '));
const openTable = async () => {
  await open('/dashboard/admin');
  await click('pets.visit');
};

test('rows are paged by the server, and the ends of the list cannot be passed', async () => {
  const fake = explorer();
  await openTable();
  await until(() => text().includes('Page 1 of 3'), 'the first page');
  assert.ok(button('Previous')!.disabled);
  assert.ok(text().includes('Synthetic reason 25') && !text().includes('Synthetic reason 26'));

  await click('Next');
  await until(() => text().includes('Page 2 of 3'), 'the second page');
  assert.ok(text().includes('Synthetic reason 26'));
  await click('Next');
  await until(() => text().includes('Page 3 of 3'), 'the last page');
  assert.ok(button('Next')!.disabled);
  await click('Previous');
  await until(() => text().includes('Page 2 of 3'), 'the second page again');
  assert.deepEqual(
    fake.asked().map((r) => [r.cursor, r.limit]),
    [[undefined, 25], ['after-25', 25], ['after-50', 25], ['after-25', 25]],
  );
});

test('searching, sorting and filtering start again at the first page', async () => {
  const fake = explorer();
  await openTable();
  const secondPage = async () => {
    await click('Next');
    await until(() => text().includes('Page 2 of 3'), 'the second page');
  };

  await secondPage();
  await type('Search rows', 'synthetic');
  await click('Search');
  await until(() => text().includes('Page 1 of 3'), 'the search');

  await secondPage();
  await click('Reason');
  await until(() => text().includes('Page 1 of 3'), 'the sorted rows');

  await secondPage();
  await type('Value', 'synthetic');
  await click('Add filter');
  await until(() => text().includes('Page 1 of 3'), 'the filtered rows');

  const last = fake.asked().at(-1)!;
  assert.deepEqual(
    [last.cursor, last.search, last.sort, last.filters],
    [undefined, 'synthetic', 'Reason', [{ column: 'Id', op: 'contains', value: 'synthetic' }]],
  );
});

test('a table with no rows says so, with nowhere to page to', async () => {
  explorer({ rows: (request) => page(request as RowsRequest, 0) });
  await openTable();
  await until(() => text().includes('No rows match.'), 'the empty state');
  assert.ok(text().includes('Page 1 of 1'));
  assert.ok(button('Previous')!.disabled && button('Next')!.disabled);
});

test('empty searches and an empty status each say what is missing', async () => {
  explorer();
  await open('/dashboard/admin');
  await until(() => text().includes('No record holds an error.'), 'the empty failures');

  await type('Find a record by id', 'synthetic-id');
  await click('Find');
  await until(() => text().includes('No record has this id.'), 'the empty result');

  await type('Find a table or column', 'no-such-name');
  assert.ok(text().includes('No table or column matches.'));
});

test('a record that has gone since it was found says so', async () => {
  explorer({
    find: () => ({ body: { matches: [{ table: 'pets.visit', column: 'Id' }] } }),
    rows: (request) => page(request as RowsRequest, 0),
  });
  await open('/dashboard/admin');
  await type('Find a record by id', 'synthetic-id');
  await click('Find');
  // The match is a button in the results; the table list has one of the same name.
  await until(() => window.document.querySelector('section ul button'), 'the match');
  await react.act(async () => window.document.querySelector<HTMLButtonElement>('section ul button')!.click());
  await until(() => text().includes('This record no longer exists.'), 'the gone record');
});

test('the table list, a page of rows and the status each show loading until answered', async () => {
  const tables = held({ body: { tables: [visit] } });
  const status = held({ body: noStatus });
  const second = held(page({ table: 'pets.visit', cursor: 'after-25' }, 60));
  explorer({
    tables: tables.route,
    status: status.route,
    rows: (request) => ((request as RowsRequest).cursor ? second.route() : page(request as RowsRequest, 60)),
  });

  await open('/dashboard/admin');
  await until(loading, 'the table list to be loading');
  assert.equal(button('pets.visit'), undefined);
  await tables.release();
  await until(() => button('pets.visit'), 'the tables');
  assert.ok(loading(), 'the status is still loading');
  await status.release();
  await until(() => text().includes('No record holds an error.'), 'the status');

  await click('pets.visit');
  await click('Next');
  await until(loading, 'the next page to be loading');
  assert.ok(!text().includes('Synthetic reason 1'), 'the earlier page is not shown as the new one');
  await second.release();
  await until(() => text().includes('Synthetic reason 26'), 'the second page');
  assert.ok(!loading());
});

/** Refuses the first request with the Gateway's explanation, then answers. */
function failsOnce(then: Route): Route {
  let failed = false;
  return (body) => {
    if (failed) return then(body);
    failed = true;
    return { status: 500, body: { error: 'Synthetic failure, reference 123.' } };
  };
}

test('a table list that cannot be read shows why and loads again on request', async () => {
  explorer({ tables: failsOnce(() => ({ body: { tables: [visit] } })) });
  await open('/dashboard/admin');
  await until(() => alert() === 'The explorer request failed with status 500. Synthetic failure, reference 123.', 'the reason');
  assert.equal(button('pets.visit'), undefined);
  await click('Try again');
  await until(() => button('pets.visit'), 'the tables');
  assert.equal(alert(), undefined);
});

test('rows that cannot be read show why, keep no stale rows and load again on request', async () => {
  let second = 0;
  const fake = explorer({
    rows: (request) =>
      (request as RowsRequest).cursor && second++ === 0
        ? { status: 503, body: { error: 'Synthetic timeout.' } }
        : page(request as RowsRequest, 60),
  });
  await openTable();
  await click('Next');
  await until(() => alert() === 'The explorer request failed with status 503. Synthetic timeout.', 'the reason');
  assert.ok(!text().includes('Synthetic reason'));
  await click('Try again');
  await until(() => text().includes('Synthetic reason 26'), 'the second page');
  assert.equal(fake.asked().length, 3);
});

test('a status or search that cannot be read shows why beside the rest of the page', async () => {
  explorer({ status: failsOnce(() => ({ body: noStatus })), find: () => ({ status: 429, body: {} }) });
  await open('/dashboard/admin');
  await until(() => alert() === 'The explorer request failed with status 500. Synthetic failure, reference 123.', 'the reason');
  assert.ok(button('pets.visit'), 'the table list still works');
  await click('Try again');
  await until(() => text().includes('No record holds an error.'), 'the status');

  await type('Find a record by id', 'synthetic-id');
  await click('Find');
  await until(() => alert()?.includes('rate limit'), 'the rate limit');
});

const key = { name: 'fk_visit_pet', table: 'pets.visit', columns: ['PetId'], target: 'pets.pet', targetColumns: ['Id'] };
const linkedVisit: Table = { ...visit, columns: [...visit.columns, column('PetId')], foreignKeys: [key] };
const pet: Table = { ...visit, name: 'pets.pet', columns: [column('Id', true), column('Name')], referencedBy: [key] };

/** A button inside the page's content, where the table list beside it has ones of the same name. */
async function follow(name: string) {
  const link = () => [...window.document.querySelectorAll<HTMLButtonElement>('section button')].find((b) => b.textContent === name);
  await until(link, `the "${name}" link`);
  await react.act(async () => link()!.click());
}

const heading = () => window.document.querySelector('section h2')?.textContent;

test('a record and a schema show their relationships, and each foreign key can be followed', async () => {
  const rows: Record<string, Record<string, string>> = {
    'pets.visit': { Id: 'visit-1', Reason: 'Synthetic checkup', PetId: 'pet-1' },
    'pets.pet': { Id: 'pet-1', Name: 'Synthetic Pet' },
  };
  const fake = explorer({
    tables: () => ({ body: { tables: [linkedVisit, pet] } }),
    rows: (body) => {
      const { table } = body as RowsRequest;
      return { body: { table, total: 1, items: [rows[table]], nextCursor: null, hasMore: false, hidden: [] } };
    },
  });
  await openTable();
  await click('Open');
  await until(() => text().includes('Related records'), 'the record');

  await follow('PetId → pets.pet');
  await until(() => text().includes('Synthetic Pet'), 'the related pet');
  assert.equal(heading(), 'pets.pet');
  assert.deepEqual(fake.asked().at(-1)!.filters, [{ column: 'Id', op: 'eq', value: 'pet-1' }]);

  await click('Open');
  await follow('pets.visit rows that point here');
  await until(() => heading() === 'pets.visit', 'the rows that point to the pet');
  assert.deepEqual(fake.asked().at(-1)!.filters, [{ column: 'PetId', op: 'eq', value: 'pet-1' }]);

  await click('Schema');
  assert.equal(heading(), 'Schema of pets.visit');
  assert.ok(text().includes('Relationships') && text().includes('PetId → pets.pet'));
  await follow('pets.pet');
  assert.equal(heading(), 'Schema of pets.pet');
  assert.ok(text().includes('Referenced by pets.visit (PetId)'));
  await follow('pets.visit');
  assert.equal(heading(), 'Schema of pets.visit');
});
