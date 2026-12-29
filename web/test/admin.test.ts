import assert from 'node:assert/strict';
import { test } from 'node:test';
import { adminClient, columnGroup, followKey, matchingTables, recordRequest, type Table } from '../src/admin/api.ts';
import { formatJson } from '../src/json.ts';

const column = (name: string, type = 'text', extra: Partial<Table['columns'][number]> = {}) => ({
  name,
  type,
  nullable: false,
  primaryKey: false,
  visible: true,
  queryable: true,
  ...extra,
});
const toPet = { name: 'fk_pet', table: 'pets.visit', columns: ['PetId'], target: 'pets.pet', targetColumns: ['SubjectId'] };
const visit: Table = {
  name: 'pets.visit',
  schema: 'pets',
  view: false,
  columns: [column('Id', 'uuid', { primaryKey: true }), column('PetId', 'uuid'), column('Reason')],
  foreignKeys: [toPet],
  referencedBy: [],
  indexes: [],
  constraints: [],
};

test('tables are found by table or column name', () => {
  assert.deepEqual(matchingTables([visit], 'VISIT'), [visit]);
  assert.deepEqual(matchingTables([visit], 'reason'), [visit]);
  assert.deepEqual(matchingTables([visit], 'liability'), []);
});

test('keys are followed both ways, and an empty value is not followed', () => {
  assert.deepEqual(followKey(toPet, { PetId: 'p1' }, 'to'), {
    table: 'pets.pet',
    filters: [{ column: 'SubjectId', op: 'eq', value: 'p1' }],
  });
  assert.deepEqual(followKey(toPet, { SubjectId: 'p1' }, 'from'), {
    table: 'pets.visit',
    filters: [{ column: 'PetId', op: 'eq', value: 'p1' }],
  });
  assert.equal(followKey(toPet, { PetId: null }, 'to'), null);
});

test('a record is asked for by its whole key', () => {
  assert.deepEqual(recordRequest(visit, { Id: 'v1' }), {
    table: 'pets.visit',
    limit: 1,
    full: true,
    filters: [{ column: 'Id', op: 'eq', value: 'v1' }],
  });
  assert.equal(recordRequest(visit, { Id: null }), null);
});

test('record columns are grouped and JSON is indented only when whole', () => {
  assert.equal(columnGroup(visit, column('ProposedJson', 'jsonb')), 'Raw payloads');
  assert.equal(columnGroup(visit, column('created_at')), 'Provenance and timestamps');
  assert.equal(columnGroup(visit, visit.columns[1]), 'Identifiers and links');
  assert.equal(columnGroup(visit, visit.columns[2]), 'Values');
  assert.equal(formatJson('{"a":1}'), '{\n  "a": 1\n}');
  assert.equal(formatJson('{"a":…'), '{"a":…');
});

test('requests carry the CSRF token and keep values out of the address', async () => {
  const seen: [string, RequestInit][] = [];
  const client = adminClient('token', (async (url: string, init: RequestInit) => {
    seen.push([url, init]);
    return Response.json({ matches: [] });
  }) as typeof fetch);
  await client.find(' 0000 ');
  assert.equal(seen[0][0], '/api/v1/web/admin/find');
  assert.equal(seen[0][1].method, 'POST');
  assert.equal((seen[0][1].headers as Record<string, string>)['Sailfold-CSRF'], 'token');
  assert.equal(seen[0][1].body, '{"id":"0000"}');
});

test('a refusal shows the reason the Gateway gave', async () => {
  const refusing = (status: number, body: unknown) =>
    adminClient('token', (async () => Response.json(body, { status })) as typeof fetch).tables();
  await assert.rejects(refusing(403, { error: 'Not an administrator.' }), /Not an administrator/);
  await assert.rejects(refusing(401, {}), /sign-in has ended/);
  await assert.rejects(refusing(429, {}), /rate limit/);
});
