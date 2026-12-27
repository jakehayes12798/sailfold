import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { click, load, mount, react, text, tick, type, until, window } from './dom.ts';

type Call = { tool: string; args?: Record<string, unknown> };

const service = (id: string, name: string, url: string | null, enabled = true) => ({
  id,
  name,
  subtitle: null,
  url,
  icon: 'recipes',
  enabled,
});

function fakeGateway(services = [] as ReturnType<typeof service>[], fail?: Error) {
  const calls: Call[] = [];
  return {
    calls,
    has: () => false,
    call: async (tool: string, args?: Record<string, unknown>) => {
      calls.push({ tool, args });
      if (tool === 'list_connected_services') return { services };
      if (fail) throw fail;
      return {};
    },
  };
}

async function openMenu() {
  const event = new window.Event('toggle');
  Object.defineProperty(event, 'newState', { value: 'open' });
  await react.act(async () => void window.document.getElementById('services')!.dispatchEvent(event));
  await tick();
}

test('the menu shows the enabled services, links only web addresses and reads nothing until opened', async () => {
  const gateway = fakeGateway([
    service('1', 'Recipes', 'https://apps.example.test/recipes'),
    service('2', 'Games', null),
    service('3', 'Unsafe', 'javascript:alert(1)'),
    service('4', 'Hidden', 'https://apps.example.test/hidden', false),
  ]);
  await mount('ServicesMenu.tsx', 'ServicesMenu', { gateway, navigate() {} });
  assert.deepEqual(gateway.calls, []);
  await openMenu();

  const menu = window.document.getElementById('services')!;
  assert.deepEqual(
    [...menu.querySelectorAll('strong')].map((e) => e.textContent),
    ['Sailfold', 'Recipes', 'Games', 'Unsafe'],
  );
  assert.deepEqual(
    [...menu.querySelectorAll('a')].map((e) => e.getAttribute('href')),
    ['https://apps.example.test/recipes', '/dashboard/services'],
  );
  await openMenu();
  assert.equal(gateway.calls.length, 2, 'the list is read again on each opening');
});

test('a preset fills the form with a blank address, and saving adds it', async () => {
  const gateway = fakeGateway();
  await mount('services/ServiceSettings.tsx', 'ServiceSettings', { gateway, canWrite: true });
  await until(() => text().includes('No services yet'), 'the empty list');
  const preset = window.document.querySelector('select')!;
  await react.act(async () => {
    preset.value = 'Recipes';
    preset.dispatchEvent(new window.Event('change', { bubbles: true }));
  });
  const address = [...window.document.querySelectorAll('input')].at(-1)!;
  assert.equal(address.value, '');
  await type('Address', 'https://apps.example.test/recipes');
  await click('Add service');
  await until(() => gateway.calls.some((c) => c.tool === 'add_connected_service'), 'the add');
  assert.deepEqual(gateway.calls.find((c) => c.tool === 'add_connected_service')!.args, {
    name: 'Recipes',
    subtitle: 'Recipes and shopping lists',
    url: 'https://apps.example.test/recipes',
    icon: 'recipes',
  });
});

test('moving and disabling send the whole order and only the change, and a refusal is shown', async () => {
  const { GatewayError } = await load('@sailfold/shared/client');
  const gateway = fakeGateway([service('a', 'First', null), service('b', 'Second', null)], new GatewayError('The Gateway refused it.'));
  await mount('services/ServiceSettings.tsx', 'ServiceSettings', { gateway, canWrite: true });
  await click('Move Second up');
  await click('Disable First');
  await until(() => text().includes('The Gateway refused it.'), 'the refusal');
  assert.deepEqual(
    gateway.calls.filter((c) => c.tool !== 'list_connected_services'),
    [
      { tool: 'reorder_connected_services', args: { ids: ['b', 'a'] } },
      { tool: 'update_connected_service', args: { id: 'a', enabled: false } },
    ],
  );
});

test('saving an edit does not undo a visibility change made while the form was open', async () => {
  const gateway = fakeGateway([service('a', 'First', null)]);
  await mount('services/ServiceSettings.tsx', 'ServiceSettings', { gateway, canWrite: true });
  await click('Edit First');
  await click('Disable First');
  await click('Save changes');
  await until(() => gateway.calls.filter((c) => c.tool === 'update_connected_service').length === 2, 'the save');
  assert.equal('enabled' in gateway.calls.filter((c) => c.tool === 'update_connected_service')[1].args!, false);
});

test('a read-only account sees the list without any control to change it', async () => {
  await mount('services/ServiceSettings.tsx', 'ServiceSettings', {
    gateway: fakeGateway([service('a', 'First', null)]),
    canWrite: false,
  });
  await until(() => text().includes('First'), 'the list');
  assert.equal(window.document.querySelectorAll('button, input, select').length, 0);
});

test('the webhook values are shown once after issuing, and replacing them asks first', async () => {
  const issued: boolean[] = [];
  const gateway = {
    ...fakeGateway(),
    has: () => true,
    webhookGuide: async () => ({
      configured: issued.length > 0,
      addressTemplate: 'https://gateway.example.test/api/webhooks/inbound/{token}',
      samples: [],
      eventTypes: [],
      steps: [],
    }),
    issueWebhook: async (replace: boolean) => {
      issued.push(replace);
      return { address: 'https://gateway.example.test/api/webhooks/inbound/synthetic', secretHeader: 'synthetic-secret' };
    },
  };
  await mount('services/ServiceSettings.tsx', 'ServiceSettings', { gateway, canWrite: true });
  await until(() => text().includes('Issue address and secrets'), 'the setup');
  await click('Issue address and secrets');
  await until(() => text().includes('synthetic-secret'), 'the new secret');
  await click('Replace address and secrets');
  assert.deepEqual(issued, [false], 'nothing is replaced before confirming');
  await click('Replace them');
  await until(() => issued.length === 2, 'the replacement');
  assert.deepEqual(issued, [false, true]);
});

test('presets carry no address and use icons the Gateway accepts', async () => {
  const { servicePresets, serviceIcons } = await load('../packages/shared/src/services.ts');
  for (const preset of servicePresets) {
    assert.ok(!('url' in preset), preset.name);
    assert.ok(serviceIcons.includes(preset.icon), preset.name);
  }
  const gatewayIcons = readFileSync(new URL('../../Sailfold.Data/ConnectedServiceStore.cs', import.meta.url), 'utf8')
    .split('Icons =')[1]
    .split('];')[0];
  for (const icon of serviceIcons) if (icon !== 'app') assert.ok(gatewayIcons.includes(`"${icon}"`), icon);
});
