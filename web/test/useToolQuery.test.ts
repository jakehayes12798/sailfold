import assert from 'node:assert/strict';
import { test } from 'node:test';
import { AccessError, GatewayError } from '@sailfold/shared/client';
import { createQueries, onVisible, type Caller, type Request } from '../src/useToolQuery.ts';

/** A Gateway whose answers the test releases by hand. */
function slow() {
  const asked: { tool: string; args: unknown; answer: (data: unknown) => void; fail: (error: unknown) => void }[] = [];
  const gateway: Caller = {
    call: (tool, args) =>
      new Promise((answer, fail) => {
        asked.push({ tool, args, answer, fail });
      }),
  };
  return { gateway, asked };
}
const turn = () => new Promise((resolve) => setImmediate(resolve));
const pets: Request = { tool: 'list_pets', project: (data) => data as string[] };
const mine: Request = { tool: 'list_finance_accounts', args: { person: 'me' } };

function start() {
  const queries = createQueries(() => {});
  const { gateway, asked } = slow();
  const read = (requests: Request[] = [pets], from: Caller = gateway) => queries.answers(from, requests);
  return { queries, gateway, asked, read };
}

test('answers come back in the order asked, with the whole answer as the row when there is no projection', async () => {
  const { queries, gateway, asked, read } = start();
  queries.sync(gateway, [pets, mine], '0');
  assert.deepEqual(read([pets, mine]), [{ error: '' }, { error: '' }]);
  asked[1].answer({ accounts: [] });
  asked[0].answer(['Synthetic Biscuit']);
  await turn();
  const [first, second] = read([pets, mine]);
  assert.deepEqual(first.items, ['Synthetic Biscuit']);
  assert.deepEqual(second.items, [{ accounts: [] }]);
  assert.ok(first.checkedAt && second.checkedAt);
});

test('rows never show under another question or another Gateway session', async () => {
  const { queries, gateway, asked, read } = start();
  queries.sync(gateway, [mine], '0');
  asked[0].answer({});
  await turn();
  const other: Request = { ...mine, args: { person: 'synthetic-child' } };
  assert.equal(read([other])[0].items, undefined);
  assert.equal(read([mine], slow().gateway)[0].items, undefined);
  const next = slow();
  queries.sync(next.gateway, [mine], '0');
  assert.equal(read([mine], next.gateway)[0].items, undefined);
  assert.equal(next.asked.length, 1);
});

test('an unchanged list is not asked twice, and the newest projection reads the answer', async () => {
  const { queries, gateway, asked, read } = start();
  queries.sync(gateway, [{ tool: 'list_pets', project: () => ['old'] }], '0');
  queries.sync(gateway, [{ tool: 'list_pets', project: () => ['new'] }], '0');
  assert.equal(asked.length, 1);
  asked[0].answer([]);
  await turn();
  assert.deepEqual(read()[0].items, ['new']);
});

test('a refresh keeps the rows until the new answer, and a refusal or failure drops them', async () => {
  for (const [failure, denied] of [
    [new AccessError('Synthetic refusal.'), true],
    [new GatewayError('Synthetic failure.'), undefined],
  ] as const) {
    const { queries, gateway, asked, read } = start();
    queries.sync(gateway, [pets], '0');
    asked[0].answer(['Synthetic Biscuit']);
    await turn();
    queries.sync(gateway, [pets], '1');
    assert.deepEqual(read()[0].items, ['Synthetic Biscuit']);
    assert.equal(read()[0].loading, true);
    asked[1].fail(failure);
    await turn();
    assert.equal(read()[0].items, undefined);
    assert.equal(read()[0].error, failure.message);
    assert.equal(read()[0].denied, denied);
  }
});

test('an answer of an unexpected shape is an error, not rows', async () => {
  const { queries, gateway, asked, read } = start();
  const strict: Request = {
    tool: 'list_pets',
    project: () => {
      throw new GatewayError('Synthetic bad shape.');
    },
  };
  queries.sync(gateway, [strict], '0');
  asked[0].answer({});
  await turn();
  assert.equal(read([strict])[0].error, 'Synthetic bad shape.');
});

test('a retry asks only the chosen question again', async () => {
  const { queries, gateway, asked } = start();
  queries.sync(gateway, [pets, mine], '0');
  queries.retry(1);
  queries.sync(gateway, [pets, mine], '0');
  assert.deepEqual(asked.map((call) => call.tool), ['list_pets', 'list_finance_accounts', 'list_finance_accounts']);
  queries.retry();
  queries.sync(gateway, [pets, mine], '0');
  assert.equal(asked.length, 5);
});

test('an answer that arrives after cancel, or for a removed question, is ignored', async () => {
  const { queries, gateway, asked, read } = start();
  queries.sync(gateway, [pets], '0');
  queries.sync(gateway, [], '0');
  asked[0].answer(['late']);
  await turn();
  assert.equal(read()[0].items, undefined);
  queries.sync(gateway, [pets], '0');
  queries.cancel();
  asked[1].answer(['late']);
  await turn();
  assert.equal(read()[0].items, undefined);
});

test('coming back into view asks again, and leaving the view does not', () => {
  let listener = () => {};
  let removed = false;
  const page = {
    visibilityState: 'hidden' as DocumentVisibilityState,
    addEventListener: (_: string, next: () => void) => {
      listener = next;
    },
    removeEventListener: () => {
      removed = true;
    },
  };
  let runs = 0;
  const stop = onVisible(page as never, () => runs++);
  listener();
  page.visibilityState = 'visible';
  listener();
  assert.equal(runs, 1);
  stop();
  assert.ok(removed);
});
