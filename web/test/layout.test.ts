// The app in a real browser against a made-up household: reflow at phone, tablet and desktop widths, keyboard use,
// and the automated accessibility rules. Skipped, with the reason shown, where no Chromium browser is installed.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { after, before, describe, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { createServer, type ViteDevServer } from 'vite';
import { browserPath, launch, type Page } from './headless.ts';
import { handle, petId, state } from './syntheticGateway.ts';

const axe = readFileSync(createRequire(import.meta.url).resolve('axe-core/axe.min.js'), 'utf8');

// 320 CSS pixels is what WCAG calls reflow: a 1280 pixel window zoomed to 400%.
const sizes = [
  [320, 568],
  [390, 844],
  // Each side of the layout's own breakpoints.
  [601, 900],
  [768, 1024],
  [901, 900],
  [1440, 900],
] as const;

type Screen = { name: string; path: string; ready: string; then?: string; after?: string };

const clickText = (text: string) =>
  `[...document.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent).startsWith(${JSON.stringify(text)}))?.click()`;
const says = (text: string) => `document.body.textContent.includes(${JSON.stringify(text)})`;

const screens: Screen[] = [
  { name: 'Home', path: '/dashboard', ready: says('Synthetic booster') },
  { name: 'Lenses', path: '/dashboard/lenses', ready: says('Each Lens shows') },
  { name: 'Health Lens', path: '/dashboard/lenses/health', ready: `${says('Synthetic record 2')} && ${says('Synthetic Portal Clinic')}` },
  { name: 'Finance Lens', path: '/dashboard/lenses/finance', ready: `${says('Synthetic Bank')} && ${says('Synthetic Credit Union')}` },
  { name: 'Pets Lens', path: '/dashboard/lenses/pets', ready: `${says('Synthetic booster 2')} && ${says('Synthetic pet')}` },
  { name: 'Pet page', path: `/dashboard/lenses/pets/${petId}`, ready: says('Synthetic vaccine') },
  {
    name: 'Ask with an answer',
    path: '/dashboard/ask',
    ready: says('What care is due for me?'),
    then: clickText('What care is due for me?'),
    after: says('Synthetic booster'),
  },
  {
    name: 'Activity reviewing an approval',
    path: '/dashboard/activity',
    ready: `${says('Stop sharing')} && ${says('Reminder checks are active')}`,
    then: clickText('Stop sharing'),
    after: says('Synthetic effect'),
  },
  { name: 'Household', path: '/dashboard/household', ready: says('Profile photo') },
  {
    name: 'Recordings with the player',
    path: '/dashboard/recordings',
    ready: says('Synthetic caller 2'),
    then: `document.querySelector('.recording button').click()`,
    after: `Boolean(document.querySelector('audio'))`,
  },
  { name: 'Services', path: '/dashboard/services', ready: `${says('Add a service')} && ${says('X-Webhook-Secret')}` },
  {
    name: 'Services menu',
    path: '/dashboard/lenses',
    ready: says('Each Lens shows'),
    then: clickText('Services'),
    after: says('Synthetic books') + ' || ' + says('Synthetic-Unbroken-Value'),
  },
  { name: 'Account menu', path: '/dashboard/lenses', ready: says('Each Lens shows'), then: clickText('Account:'), after: says('Signed in as') },
];

/** Elements that stick out of the window, outside any box that scrolls on its own. */
const overflowing = `(() => {
  const width = document.documentElement.clientWidth;
  const scrolls = (node) => {
    for (let at = node.parentElement; at; at = at.parentElement)
      if (/(auto|scroll)/.test(getComputedStyle(at).overflowX) && at !== document.body && at !== document.documentElement) return true;
    return false;
  };
  const out = [];
  for (const node of document.body.querySelectorAll('*')) {
    const box = node.getBoundingClientRect();
    if (!box.width || !box.height || !node.checkVisibility() || node.closest('.skip, .records thead, .visually-hidden')) continue;
    if ((box.right > width + 1 || box.left < -1) && !scrolls(node)) out.push(node.tagName.toLowerCase() + '.' + node.className + ' ' + Math.round(box.left) + '..' + Math.round(box.right) + ' of ' + width);
  }
  const page = document.documentElement.scrollWidth;
  if (page > width) out.push('the page scrolls sideways: ' + page + ' of ' + width);
  return out.slice(0, 8);
})()`;

/** Controls smaller than the 24 by 24 pixels WCAG 2.2 asks for. A link inside a sentence is excepted by the rule. */
const small = `[...document.querySelectorAll('button, input, select, textarea, summary, nav a, a.button, a.service')]
  .filter((node) => node.checkVisibility() && !node.closest('.skip, .check, .switch'))
  .map((node) => [node, node.getBoundingClientRect()])
  .filter(([, box]) => box.width && (box.width < 24 || box.height < 24))
  .map(([node, box]) => node.tagName + ' ' + (node.getAttribute('aria-label') ?? node.textContent) + ' ' + Math.round(box.width) + 'x' + Math.round(box.height))`;

/** What is wrong with where the keyboard is now: nothing to see, or covered by a fixed bar. */
const focusProblem = `(() => {
  const node = document.activeElement;
  if (!node || node === document.body || node.tagName === 'MAIN') return '';
  const name = node.tagName + ' ' + (node.getAttribute('aria-label') ?? node.textContent ?? '').slice(0, 40);
  if (getComputedStyle(node).outlineStyle === 'none' && node.tagName !== 'AUDIO') return name + ' shows no focus outline';
  const box = node.getBoundingClientRect();
  const x = Math.min(Math.max(box.left + box.width / 2, 0), innerWidth - 1);
  const y = box.top + box.height / 2;
  if (y < 0 || y > innerHeight) return name + ' is off the screen';
  const top = document.elementFromPoint(x, y);
  return top && (node.contains(top) || top.contains(node) || top.closest('label')?.contains(node)) ? '' : name + ' is covered by ' + top?.className;
})()`;

describe('the web app in a real browser', { skip: !browserPath && 'no Edge or Chrome found; set CHROME_PATH' }, () => {
  let vite: ViteDevServer;
  let page: Page;
  let origin = '';

  before(async () => {
    vite = await createServer({
      root: fileURLToPath(new URL('..', import.meta.url)),
      logLevel: 'error',
      server: { host: '127.0.0.1', port: 0, hmr: false, watch: null },
      plugins: [{ name: 'synthetic-gateway', configureServer: (server) => void server.middlewares.use(handle) }],
    });
    await vite.listen();
    origin = vite.resolvedUrls!.local[0].replace(/\/$/, '');
    page = await launch(browserPath!);
    // The first load makes Vite compile the whole app, which can outlast a screen's wait on a slow runner or leave the
    // page blank. Load Home once first; the tests below load it again and report any real failure.
    await page.send('Page.navigate', { url: origin + '/dashboard' });
    await page.until(screens[0].ready, 'the first load').catch(() => {});
  });
  after(async () => {
    await page?.close();
    await vite?.close();
  });

  async function show(screen: Screen) {
    await page.send('Page.navigate', { url: 'about:blank' });
    await page.send('Page.navigate', { url: origin + screen.path });
    await page.until(`location.pathname !== 'blank' && (${screen.ready})`, screen.name);
    if (screen.then) {
      await page.evaluate(screen.then);
      await page.until(screen.after!, `${screen.name}, after the first step`);
    }
    await page.until(`!document.querySelector('[aria-busy="true"]')`, `${screen.name} to finish loading`);
    await page.evaluate(`document.fonts.ready.then(() => true)`);
  }

  async function violations() {
    await page.evaluate(`${axe}; true`);
    return page.evaluate<string[]>(`axe.run(document, { runOnly: ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa', 'best-practice'] })
      .then((result) => result.violations.map((v) => v.id + ': ' + v.nodes.slice(0, 3).map((n) => n.target.join(' ')).join(', ')))`);
  }

  for (const screen of screens)
    test(`${screen.name} reflows at every width and passes the accessibility rules`, async () => {
      const problems: string[] = [];
      for (const [width, height] of sizes) {
        await page.size(width, height);
        await page.media('light');
        await show(screen);
        for (const found of await page.evaluate<string[]>(overflowing)) problems.push(`${width}px overflow: ${found}`);
        for (const found of await page.evaluate<string[]>(small)) problems.push(`${width}px small target: ${found}`);
        if (width !== 320 && width !== 1440) continue;
        for (const found of await violations()) problems.push(`${width}px light ${found}`);
        await page.media('dark');
        for (const found of await violations()) problems.push(`${width}px dark ${found}`);
      }
      assert.deepEqual(problems, []);
    });

  test('on a narrow window the explorer shows the table list or a table, never both', async () => {
    state.adminSite = true;
    try {
      await page.size(390, 844);
      await page.media('light');
      await show({ name: 'data explorer', path: '/dashboard/admin', ready: says('Schema versions') });
      await page.evaluate(`document.querySelector('.explorer nav li button').click()`);
      await page.until(says('Synthetic value 1'), 'the rows');
      const list = `document.querySelector('.explorer nav').checkVisibility()`;
      assert.equal(await page.evaluate<boolean>(list), false);
      assert.equal(await page.evaluate<boolean>(`document.activeElement === document.querySelector('.explorer section')`), true);
      assert.deepEqual(await page.evaluate<string[]>(overflowing), []);
      assert.deepEqual(await violations(), []);
      await page.size(1440, 900);
      assert.equal(await page.evaluate<boolean>(list), true);
    } finally {
      state.adminSite = false;
    }
  });

  test('the signed-out page and the data explorer reflow and pass the accessibility rules', async () => {
    const problems: string[] = [];
    try {
      for (const [name, adminSite, signedIn, ready] of [
        ['signed out', false, false, `Boolean(document.querySelector('.welcome-action, .welcome .note'))`],
        ['data explorer', true, true, says('Schema versions')],
      ] as const) {
        state.adminSite = adminSite;
        state.signedIn = signedIn;
        for (const [width, height] of sizes) {
          await page.size(width, height);
          await page.media('light');
          await show({ name, path: signedIn ? '/dashboard/admin' : '/', ready });
          for (const found of await page.evaluate<string[]>(overflowing)) problems.push(`${name} ${width}px overflow: ${found}`);
          for (const found of await violations()) problems.push(`${name} ${width}px ${found}`);
        }
      }
    } finally {
      state.adminSite = false;
      state.signedIn = true;
    }
    assert.deepEqual(problems, []);
  });

  // The narrow sizes have the fixed bottom menu, and the short one is a phone held sideways.
  for (const [width, height] of [[320, 568], [390, 844], [844, 390], [1440, 900]] as const)
    test(`Tab reaches every control with a visible, uncovered focus at ${width} by ${height}`, async () => {
      await page.size(width, height);
      await page.media('light');
      const problems: string[] = [];
      for (const screen of screens.filter((item) => !item.name.endsWith('menu'))) {
        await show(screen);
        await page.evaluate(`document.activeElement?.blur(); scrollTo(0, 0); window.first = null`);
        for (let presses = 0; presses < 150; presses++) {
          await page.press('Tab');
          const problem = await page.evaluate<string>(focusProblem);
          if (problem) problems.push(`${screen.name}: ${problem}`);
          // Back at the first control: the whole page has been visited.
          if (await page.evaluate(`window.first ? document.activeElement === window.first : void (window.first = document.activeElement)`)) break;
        }
      }
      assert.deepEqual([...new Set(problems)], []);
    });

  test('the keyboard opens a place from the menu and lands on the new page', async () => {
    await page.size(1440, 900);
    await show(screens[0]);
    await page.evaluate(`document.querySelector('nav[aria-label="Main"] a[href="/dashboard/ask"]').focus()`);
    await page.press('Enter');
    await page.until(`location.pathname === '/dashboard/ask'`, 'Ask to open');
    assert.equal(await page.evaluate('document.activeElement.id'), 'main');
    await page.evaluate(`document.querySelector('nav[aria-label="Main"] a').focus(); history.back()`);
    await page.until(`location.pathname === '/dashboard'`, 'Home to come back');
    await page.until(`document.activeElement.id === 'main'`, 'focus to follow Back to the page');
  });

  test('a lost connection is said, and cleared when it returns', async () => {
    await page.size(390, 844);
    await show(screens[0]);
    const offline = (value: boolean) =>
      page.send('Network.emulateNetworkConditions', { offline: value, latency: 0, downloadThroughput: -1, uploadThroughput: -1 });
    try {
      await offline(true);
      await page.until(says('You are offline'), 'the offline note');
    } finally {
      await offline(false);
    }
    await page.until(`!(${says('You are offline')})`, 'the offline note to go');
  });

  test('a pressed choice stays distinct in forced colors', async () => {
    await page.size(1440, 900);
    await page.media('light', true);
    await show(screens[0]);
    const fill = (pressed: boolean) =>
      page.evaluate(`getComputedStyle(document.querySelector('[aria-pressed="${pressed}"]')).backgroundColor`);
    assert.notEqual(await fill(true), await fill(false));
    await page.media('light');
  });
});
