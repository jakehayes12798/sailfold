import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { createElement, type FunctionComponent } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { createServer, type ViteDevServer } from 'vite';
import { privacyNotice } from '@sailfold/shared/privacy';
import { sectionAt, sections } from '../src/routes.ts';
import { followSystemTheme } from '../src/theme.ts';

// Node does not run JSX, so Vite (already a dependency) loads the components.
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

const load = <T>(file: string) => vite.ssrLoadModule(`/src/${file}`) as Promise<T>;

async function render<P>(file: string, name: string, props: P): Promise<string> {
  const module = await load<Record<string, FunctionComponent<any>>>(file);
  return renderToStaticMarkup(createElement(module[name], props as object));
}

test('menu paths map to their section, and only under /dashboard', () => {
  assert.equal(sectionAt('/')?.id, 'home');
  assert.equal(sectionAt('/dashboard/')?.id, 'home');
  for (const section of sections) {
    assert.equal(sectionAt(section.path)?.id, section.id);
    assert.ok(section.path.startsWith('/dashboard'), `${section.path} is not served by the Gateway`);
  }
  assert.equal(sectionAt('/dashboard/lenses/pets')?.id, 'lenses');
  assert.equal(sectionAt('/dashboard/lensesx'), undefined);
  assert.equal(sectionAt('/dashboard/unknown'), undefined);
});

test('the theme follows the device, including a later change', () => {
  const root = { dataset: {} as DOMStringMap };
  let changed = () => {};
  const query = {
    matches: false,
    addEventListener: (_: string, listener: () => void) => {
      changed = listener;
    },
  };
  followSystemTheme(root, query as never);
  assert.equal(root.dataset.theme, 'light');
  query.matches = true;
  changed();
  assert.equal(root.dataset.theme, 'dark');
});

test('the welcome screen offers sign-in and makes no claim the product cannot back', async () => {
  const page = await render('Welcome.tsx', 'Welcome', { signIn: '/web/signin?returnUrl=%2Fdashboard' });
  assert.match(page, /href="\/web\/signin\?returnUrl=%2Fdashboard">Sign in with Google</);
  assert.match(page, /sent to that AI service/);
  assert.match(page, /with another member\. The person who runs this Sailfold can read the records it stores\.</);
  assert.doesNotMatch(page, /never leaves|unhackable|only you can|completely private|guarantee/i);
});

test('without web sign-in set up there is no sign-in button', async () => {
  assert.doesNotMatch(await render('Welcome.tsx', 'Welcome', {}), /Sign in with Google/);
});

test('the feature card names its state in words', async () => {
  const card = { title: 'Synthetic vaccine is due Monday', detail: 'From a synthetic record.' };
  const due = await render('components.tsx', 'FeatureCard', { ...card, state: 'due' });
  assert.match(due, /Needs you first/);
  // The style guide keeps the brand art off results and health figures.
  assert.doesNotMatch(due, /watermark|class="mark"/);
  assert.doesNotMatch(due, /class="actions"/);
  assert.match(await render('components.tsx', 'FeatureCard', { ...card, state: 'overdue', daysOverdue: 1 }), /Overdue by 1 day</);
  assert.match(await render('components.tsx', 'FeatureCard', { ...card, state: 'overdue', daysOverdue: 3 }), /Overdue by 3 days</);
  assert.match(await render('components.tsx', 'FeatureCard', { ...card, state: 'clear' }), /Nothing needs you today/);
});

test('failures are announced at once, other notes politely', async () => {
  assert.match(await render('components.tsx', 'Note', { tone: 'danger', children: 'x' }), /role="alert"/);
  assert.match(await render('components.tsx', 'Note', { tone: 'success', children: 'x' }), /role="status"/);
});

test('the shell labels the menu and marks the current page', async () => {
  const page = await render('Shell.tsx', 'Shell', {
    name: 'Alex',
    access: 'read',
    current: 'ask',
    navigate: () => {},
    onSignOut: () => {},
    children: null,
  });
  for (const { label, path } of sections) assert.ok(page.includes(`href="${path}"`) && page.includes(`>${label}<`), label);
  assert.equal(page.match(/aria-current="page"/g)?.length, 1);
  assert.match(page, /href="\/dashboard\/ask" aria-current="page"/);
  assert.match(page, /href="#main"/);
  assert.match(page, /Read-only access/);
});

test('every page says who can read the stored records, signed in or not', async () => {
  const shell = { name: 'Alex', access: 'read', navigate: () => {}, onSignOut: () => {}, children: null };
  for (const page of [
    await render('Welcome.tsx', 'Welcome', {}),
    await render('Welcome.tsx', 'Welcome', { signIn: '/web/signin' }),
    await render('Shell.tsx', 'Shell', shell),
  ])
    assert.ok(page.includes(`<footer class="privacy muted small"><p>${privacyNotice}</p></footer>`));
});

test('the admin address shows the explorer without the household menu, and keeps the notice', async () => {
  const shell = { name: 'Alex', access: 'read', menu: false, navigate: () => {}, onSignOut: () => {}, children: null };
  const page = await render('Shell.tsx', 'Shell', shell);
  assert.doesNotMatch(page, /<nav/);
  assert.ok(page.includes(privacyNotice));
  assert.match(await render('admin/ExplorerPages.tsx', 'ExplorerSite', { children: null }), /You do not have access/);
});

test('an administrator on the public site is sent to the explorer address', async () => {
  const url = 'https://guardianeye.example.ts.net:8443/dashboard/admin';
  const shell = { name: 'Alex', access: 'read', explorer: url, navigate: () => {}, onSignOut: () => {}, children: null };
  assert.ok((await render('Shell.tsx', 'Shell', shell)).includes(`href="${url}"`));
  assert.ok((await render('admin/ExplorerPages.tsx', 'ExplorerElsewhere', { url })).includes(`href="${url}"`));
});

test('contextual Ask addresses round-trip and ignore anything else', async () => {
  const { askContext, askPath } = await load<typeof import('../src/askRoute.ts')>('askRoute.ts');
  const petId = '00000000-0000-4000-8000-000000000001';
  assert.equal(askContext(askPath('Health')), 'Health');
  assert.equal(askContext(askPath({ petId })), `pet/${petId}`);
  assert.equal(askPath({ petId: 'not-an-id' }), '/dashboard/ask/pets');
  for (const path of ['/dashboard/ask', '/dashboard/ask/unknown', '/dashboard/ask/pet/nope']) assert.equal(askContext(path), undefined);
});
