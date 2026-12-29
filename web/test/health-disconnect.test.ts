// Disconnecting a health system in the Health Lens, driven through the whole app with a synthetic Gateway.
import assert from 'node:assert/strict';
import { test } from 'node:test';
import { button, click, open, text, until } from './dom.ts';
import { called, gatewayFor, json, type Route } from './fakeGateway.ts';

const mine = '12345678-0000-4000-8000-000000000001';
const shared = '12345678-0000-4000-8000-000000000002';
const proposalId = '12345678-0000-4000-8000-000000000003';
const effect = 'Disconnect this one health system connection. Kept: records and documents.';
const action = 'disconnect_health_connection';
const name = 'Disconnect: Alex · Example Health';

/** A Gateway with one connection the member manages and one only shared with them. */
function household(outcome = 'applied', route?: Route) {
  let connected = true;
  const row = { status: 'active', lastSyncedAt: null };
  return gatewayFor({
    list_health_providers: () => ({
      connections: [
        ...(connected ? [{ ...row, person: 'Alex', provider: 'Example Health', connectionId: mine, canDisconnect: true }] : []),
        { ...row, person: 'Sam', provider: 'Other Health', connectionId: shared, canDisconnect: false },
      ],
    }),
    prepare_sailfold_action: () => ({
      proposalId,
      idempotencyKey: proposalId,
      hash: 'a'.repeat(64),
      action,
      effect,
      expiresAt: '2099-01-01T00:00:00Z',
    }),
    confirm_sailfold_action: () => {
      connected = outcome !== 'applied';
      return { action, id: proposalId, receiptId: proposalId, outcome };
    },
    deny_sailfold_action: () => ({}),
  }, route);
}

/** Has the Gateway report a failure from one tool. */
const failing = (tool: string): Route => (_, options) => {
  const request = options?.body ? JSON.parse(options.body as string) : undefined;
  if (request?.params?.name !== tool) return undefined;
  return json({ jsonrpc: '2.0', id: request.id, result: { isError: true, content: [{ type: 'text', text: 'synthetic' }] } });
};

test('only a manageable connection offers Disconnect, and cancelling changes nothing', async () => {
  const gateway = household();
  await open('/dashboard/lenses/health');
  await until(() => button(name), 'the Disconnect button');
  assert.equal(button('Disconnect: Sam · Other Health'), undefined);

  await click(name);
  await until(() => text().includes(effect), 'the effect');
  assert.deepEqual(called(gateway, 'prepare_sailfold_action')[0].args, { action, target: mine });
  assert.equal(called(gateway, 'confirm_sailfold_action').length, 0);

  await click('Deny');
  await until(() => text().includes('Cancelled. Nothing was changed.'), 'the cancellation');
  assert.equal(called(gateway, 'confirm_sailfold_action').length, 0);
  assert.ok(button(name));
});

test('approving disconnects and reads the list again', async () => {
  const gateway = household();
  await open('/dashboard/lenses/health');
  await click(name);
  await click('Approve');
  await until(() => !text().includes('Example Health') && text().includes('Imported records are kept'), 'the refreshed list');
  assert.equal(called(gateway, 'confirm_sailfold_action').length, 1);
});

test('an unfinished disconnection says why, and can be repeated', async () => {
  household('cleanup-pending');
  await open('/dashboard/lenses/health');
  await click(name);
  await click('Approve');
  await until(() => text().includes('the saved sign-in could not be destroyed'), 'the cause');
  assert.match(text(), /Choose Disconnect again to finish/);
  await until(() => button(name), 'the Disconnect button again');
});

test('a running sync is named as the cause, and Disconnect can be chosen again', async () => {
  household('sync-running');
  await open('/dashboard/lenses/health');
  await click(name);
  await click('Approve');
  await until(() => text().includes('a health portal sync is running'), 'the cause');
  assert.match(text(), /Nothing was changed.*Wait a minute, then choose Disconnect again/);
  await until(() => button(name), 'the Disconnect button again');
});

test('a failure to prepare states the cause and next step', async () => {
  const gateway = household('applied', failing('prepare_sailfold_action'));
  await open('/dashboard/lenses/health');
  await click(name);
  await until(() => text().includes('Nothing was changed.'), 'the failure');
  assert.match(text(), /The tool failed.*may already be gone.*Refresh the list/);
  assert.equal(called(gateway, 'confirm_sailfold_action').length, 0);
});

test('a failure to confirm states the cause, and the same approval can be sent again', async () => {
  household('applied', failing('confirm_sailfold_action'));
  await open('/dashboard/lenses/health');
  await click(name);
  await click('Approve');
  await until(() => text().includes('The result is not known.'), 'the failure');
  assert.match(text(), /The tool failed.*Send the approval again\. If it keeps failing/);
  assert.ok(button('Send the approval again'));
});

test('no Disconnect is offered to an account that cannot approve actions', async () => {
  const gateway = household();
  delete gateway.handlers.confirm_sailfold_action;
  await open('/dashboard/lenses/health');
  await until(() => text().includes('Example Health'), 'the connections');
  assert.equal(button(name), undefined);
});

test('settling one connection leaves another’s unanswered approval in place', async () => {
  const other = '12345678-0000-4000-8000-000000000004';
  const gateway = household('applied', failing('confirm_sailfold_action'));
  gateway.handlers.list_health_providers = () => ({
    connections: [
      { person: 'Alex', provider: 'Example Health', status: 'active', connectionId: mine, canDisconnect: true },
      { person: 'Alex', provider: 'Second Health', status: 'active', connectionId: other, canDisconnect: true },
    ],
  });
  await open('/dashboard/lenses/health');
  await click(name);
  await click('Approve');
  await until(() => button('Send the approval again'), 'the unanswered approval');

  await click('Disconnect: Alex · Second Health');
  await click('Deny');
  await until(() => text().includes('Cancelled. Nothing was changed.'), 'the cancellation');
  assert.ok(button('Send the approval again'));
});
