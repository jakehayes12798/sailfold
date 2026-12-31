import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test, type TestContext } from 'node:test';
import { click, load, mount, react, text, tick, type, unmount, until, window } from './dom.ts';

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

async function openMenu(newState = 'open') {
  const event = new window.Event('toggle');
  Object.defineProperty(event, 'newState', { value: newState });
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

// The reverse proxy: its app list, and a health answer per name. A name with no answer is unreachable.
function fakeProxy(t: TestContext, answers: Record<string, number | Promise<never>>, listStatus = 200) {
  const asked: string[] = [];
  const apps = [
    { path: '/watch', health: 'watch' },
    { path: '/read', health: 'read' },
    { path: '/find', health: 'find' },
    { port: 10000, health: 'cook' },
    { path: '/play' },
  ];
  const real = globalThis.fetch;
  t.after(() => void (globalThis.fetch = real));
  globalThis.fetch = (async (url: string) => {
    asked.push(url);
    if (url === '/_ge/services.json') return { ok: listStatus === 200, status: listStatus, json: async () => apps };
    const answer = answers[url.split('/').pop()!];
    if (answer === undefined) throw new TypeError('unreachable');
    return { status: await answer };
  }) as unknown as typeof fetch;
  return asked;
}

const origin = 'https://sailfold.example';
const checked = () => [
  service('1', 'Watch', `${origin}/watch/`),
  service('2', 'Read', `${origin}/read`),
  service('3', 'Find', `${origin}/find`),
  service('4', 'Cook', `${origin}:10000/g/home`),
  service('5', 'Play', `${origin}/play`),
  service('6', 'Elsewhere', 'https://other.example.test/watch'),
  service('7', 'Below Find', `${origin}/find/to-read/`),
];
test('consumes the Home Stack services contract by path or port and ignores uncheckable entries', async () => {
  const { checkServices } = await load('/src/services/health.ts');
  const apps = [
    { name: 'Watch', does: 'Films and shows', logo: 'apps/watch.svg', path: '/watch', health: 'watch' },
    { name: 'Read', does: 'Books', logo: 'apps/read.svg', path: '/read', health: 'read' },
    { name: 'Find', does: 'Requests', logo: 'apps/find.svg', path: '/find', health: 'find' },
    { name: 'Cook', does: 'Recipes', logo: 'apps/cook.svg', port: 10000, health: 'cook' },
    { name: 'Play', does: 'Games', logo: 'apps/play.svg' },
  ];
  const asked: string[] = [];
  const reported: [string, boolean][] = [];
  const addresses = [
    `${origin}/watch/`,
    `${origin}/read`,
    `${origin}/find`,
    `${origin}:10000/`,
    `${origin}/play`,
    'https://elsewhere.example/watch',
  ];
  await checkServices(
    addresses,
    { hostname: 'sailfold.example', port: '', origin },
    async (url: string) => {
      asked.push(url);
      return url === '/_ge/services.json'
        ? { ok: true, status: 200, json: async () => apps }
        : { ok: true, status: 204, json: async () => null };
    },
    (address: string, down: boolean) => reported.push([address, down]),
  );
  assert.deepEqual(asked, [
    '/_ge/services.json',
    '/_ge/health/watch',
    '/_ge/health/read',
    '/_ge/health/find',
    '/_ge/health/cook',
  ]);
  assert.deepEqual(reported, addresses.slice(0, 4).map((address) => [address, false]));
});

const marked = () =>
  [...window.document.querySelectorAll('.service-down')].map((e) => {
    assert.equal(e.textContent, 'Not responding');
    return e.parentElement!.querySelector('strong')!.textContent;
  });

test('a service that errors or cannot be reached is marked, stays a link and is checked only while open', async (t) => {
  const answers: Record<string, number> = { watch: 204, read: 503, find: 404 };
  const asked = fakeProxy(t, answers);
  await mount('ServicesMenu.tsx', 'ServicesMenu', { gateway: fakeGateway(checked()), navigate() {} });
  assert.deepEqual(asked, []);
  await openMenu();
  await until(() => marked().length === 2, 'the marks');
  assert.deepEqual(marked(), ['Read', 'Cook']);
  assert.ok(window.document.querySelector('.service-down')!.closest('a[href]'));
  assert.deepEqual(asked, ['/_ge/services.json', ...['watch', 'read', 'find', 'cook'].map((n) => `/_ge/health/${n}`)]);

  await openMenu('closed');
  asked.length = 0;
  answers.read = 204;
  await react.act(async () => void window.document.dispatchEvent(new window.Event('visibilitychange')));
  await tick();
  assert.deepEqual(asked, [], 'nothing is checked while the menu is closed');
  await openMenu();
  await until(() => marked().join() === 'Cook', 'the mark to clear');
});

test('a slow check never delays the list or the other marks', async (t) => {
  fakeProxy(t, { watch: new Promise<never>(() => {}), read: 502, find: 204, cook: 204 });
  await mount('ServicesMenu.tsx', 'ServicesMenu', { gateway: fakeGateway(checked()), navigate() {} });
  await openMenu();
  await until(() => marked().length === 1, 'the mark');
  assert.deepEqual(marked(), ['Read']);
  assert.ok(text().includes('Watch'));
});

test('a check with no answer in six seconds counts as not responding', async (t) => {
  const { checkServices } = await load('/src/services/health.ts');
  const limit = new AbortController();
  const timeout = t.mock.method(AbortSignal, 'timeout', () => limit.signal);
  const reported: [string, boolean][] = [];
  const done = checkServices(
    [`${origin}/watch`],
    new URL(origin),
    async (url: string, { signal }: RequestInit) => {
      if (url === '/_ge/services.json') return { ok: true, status: 200, json: async () => [{ path: '/watch', health: 'watch' }] };
      return new Promise((_, reject) => signal!.addEventListener('abort', () => reject(signal!.reason)));
    },
    (address: string, down: boolean) => reported.push([address, down]),
  );
  await tick();
  assert.deepEqual(reported, []);
  limit.abort();
  await done;
  assert.deepEqual(reported, [[`${origin}/watch`, true]]);
  assert.deepEqual(timeout.mock.calls[0].arguments, [6000]);
});

test('without a proxy nothing is checked, and a broken app list is explained', async (t) => {
  const warned = t.mock.method(console, 'warn', () => {});
  for (const status of [404, 500]) {
    const asked = fakeProxy(t, {}, status);
    await mount('ServicesMenu.tsx', 'ServicesMenu', { gateway: fakeGateway(checked()), navigate() {} });
    await openMenu();
    await until(() => asked.length > 0, 'the app list');
    await tick();
    assert.deepEqual(asked, ['/_ge/services.json']);
    assert.deepEqual(marked(), []);
    await unmount();
  }
  assert.equal(warned.mock.callCount(), 1);
  assert.match(String(warned.mock.calls[0].arguments[0]), /answered 500.*Check that the reverse proxy/);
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
  // Both lists hold the same icons; the Gateway writes the default, 'app', as a constant.
  assert.deepEqual(
    ['app', ...Array.from(gatewayIcons.matchAll(/"([a-z]+)"/g), ([, icon]) => icon)].sort(),
    [...serviceIcons].sort(),
  );
});
