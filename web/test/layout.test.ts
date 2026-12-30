// The app in a real browser against a made-up household: reflow at phone, tablet and desktop widths, keyboard use,
// and the automated accessibility rules. Skipped, with the reason shown, where no Chromium browser is installed.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { after, before, describe, test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { createServer, type ViteDevServer } from 'vite';
import { browserPath, launch, type Page } from './headless.ts';
import { handle, petId, release, state } from './syntheticGateway.ts';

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

type Screen = {
  name: string;
  path: string;
  ready: string;
  then?: string;
  after?: string;
  /** Changes what the synthetic Gateway answers before the screen loads. */
  given?: () => void;
  /** The button that opened what is on top, where a keyboard user would be. */
  from?: string;
  /** The screen stays loading. */
  busy?: boolean;
};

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
    // The synthetic Gateway has no audio, so the player ends in its failure and retry. Wait for that before Tab.
    after: `Boolean(document.querySelector('audio')) && ${says('could not be played')}`,
  },
  { name: 'Services', path: '/dashboard/services', ready: `${says('Add a service')} && ${says('X-Webhook-Secret')}` },
  {
    name: 'Services menu',
    path: '/dashboard/lenses',
    ready: says('Each Lens shows'),
    then: clickText('Services'),
    from: '.services-button',
    after: says('Synthetic books') + ' || ' + says('Synthetic-Unbroken-Value'),
  },
  { name: 'Account menu', path: '/dashboard/lenses', ready: says('Each Lens shows'), then: clickText('Account:'), from: '.account-button', after: says('Signed in as') },
];

const subjects = 10;

/** The screens the household menu does not lead to: the explorer's views, the signed-out page and the state screens. */
const otherScreens: Screen[] = [
  { name: 'More subjects', from: '.switcher [popovertarget]', path: `/dashboard/lenses/pets/${petId}`, ready: says('more'), given: () => void (state.pets = subjects), then: `document.querySelector('.switcher [popovertarget]').click()`, after: `Boolean(document.querySelector('#more-subjects:popover-open'))` },
  { name: 'Explorer status', path: '/dashboard/admin', ready: says('Schema versions'), given: () => void (state.adminSite = true) },
  { name: 'Explorer rows', path: '/dashboard/admin', ready: says('Schema versions'), given: () => void (state.adminSite = true), then: `document.querySelector('.explorer nav li button').click()`, after: says('Synthetic value 2') },
  { name: 'Explorer record', path: '/dashboard/admin', ready: says('Schema versions'), given: () => void (state.adminSite = true), then: `document.querySelector('.explorer section li button').click()`, after: says('Related records') },
  { name: 'Signed out', path: '/', ready: says('Sign in with Google'), given: () => void (state.signedIn = false) },
  // Ready once only the stalled list is still loading: an answer arriving during a walk would move what has focus.
  {
    name: 'Loading',
    path: '/dashboard/activity',
    ready: `${says('Loading Care activity')} && document.querySelectorAll('[aria-busy="true"]').length === 1 && !${says('Loading approvals')} && !${says('Loading notification')}`,
    given: () => void state.stalled.add('list_activity_events'),
    busy: true,
  },
  { name: 'Failed', path: '/dashboard/services', ready: says('The tool failed'), given: () => void state.failing.add('list_connected_services') },
  { name: 'Explorer failed', path: '/dashboard/admin', ready: says('Synthetic failure'), given: () => void ((state.adminSite = true), state.failing.add('tables')) },
  { name: 'No access', path: '/dashboard/admin', ready: says('You do not have access'), given: () => void ((state.adminSite = true), (state.adminHere = false)) },
  { name: 'Explorer elsewhere', path: '/dashboard/admin', ready: says('Not served on this address'), given: () => void (state.adminElsewhere = true) },
  { name: 'Page not found', path: '/dashboard/nowhere', ready: says('Page not found') },
];

/** Puts the synthetic Gateway back to the household every test starts with. */
function reset() {
  release();
  Object.assign(state, { signedIn: true, adminSite: false, adminHere: true, adminElsewhere: false, pets: 1 });
  state.failing.clear();
  state.stalled.clear();
}

/** Everything a member can see and should be able to reach with Tab, that Tab has not landed on. */
const unreached = `[...document.querySelectorAll('a[href], button, input, select, textarea, summary, audio[controls], [tabindex="0"]')]
  .filter((node) => node.checkVisibility() && !node.disabled && !node.closest('[inert]') && !(node.type === 'radio' && !node.checked))
  .filter((node) => !window.seen.has(node))
  .map((node) => node.tagName + ' ' + (node.getAttribute('aria-label') ?? node.textContent ?? '').slice(0, 40))`;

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
    screen.given?.();
    await page.send('Page.navigate', { url: 'about:blank' });
    await page.send('Page.navigate', { url: origin + screen.path });
    await page.until(`location.pathname !== 'blank' && (${screen.ready})`, screen.name);
    if (screen.then) {
      await page.evaluate(screen.then);
      await page.until(screen.after!, `${screen.name}, after the first step`);
    }
    if (!screen.busy) await page.until(`!document.querySelector('[aria-busy="true"]')`, `${screen.name} to finish loading`);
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
      try {
        for (const screen of [...screens, ...otherScreens]) {
          reset();
          await show(screen);
          await page.evaluate(`document.activeElement?.blur(); scrollTo(0, 0); window.first = null; window.seen = new Set()`);
          if (screen.from)
            await page.evaluate(`window.first = document.querySelector(${JSON.stringify(screen.from)}); window.first.focus(); window.seen.add(window.first)`);
          let laps = 0;
          for (let presses = 0; presses < 250; presses++) {
            await page.press('Tab');
            const problem = await page.evaluate<string>(focusProblem);
            if (problem) problems.push(`${screen.name}: ${problem}`);
            await page.evaluate(`void window.seen.add(document.activeElement)`);
            // Back at the first control: the whole page has been visited. A control that appeared behind the keyboard, such
            // as a player's retry once its audio has failed, gets one more lap.
            if (await page.evaluate(`window.first ? document.activeElement === window.first : void (window.first = document.activeElement)`))
              if (++laps === 2 || (await page.evaluate<string[]>(unreached)).length === 0) break;
          }
          for (const missed of await page.evaluate<string[]>(unreached)) problems.push(`${screen.name}: Tab never reaches ${missed}`);
        }
      } finally {
        reset();
      }
      assert.deepEqual([...new Set(problems)], []);
    });

  test('content arriving above the focused control does not push it under the bottom menu', async () => {
    await page.size(320, 568);
    await page.media('light');
    const active = `document.activeElement.textContent === 'All events'`;
    try {
      reset();
      state.held.add('list_webhook_events');
      // Everything but the app events has arrived, so the only thing left to move the page is the held answer.
      await show({
        name: 'Activity still reading app events',
        path: '/dashboard/activity',
        ready: `${says('Loading Events from your apps')} && document.querySelectorAll('[aria-busy="true"]').length === 1 && !${says('Loading approvals')} && !${says('Loading notification')}`,
        busy: true,
      });
      for (let presses = 0; presses < 60 && !(await page.evaluate<boolean>(active)); presses++) await page.press('Tab');
      assert.ok(await page.evaluate<boolean>(active), 'Tab reaches All events');
      assert.equal(await page.evaluate<string>(focusProblem), '');
      const top = `document.activeElement.getBoundingClientRect().top + scrollY`;
      const before = await page.evaluate<number>(top);
      release();
      await page.until(`!(${says('Loading Events from your apps')})`, 'the app events');
      await page.evaluate(`new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)))`);
      assert.ok((await page.evaluate<number>(top)) > before, 'the new content is above the control');
      assert.equal(await page.evaluate<string>(focusProblem), '');
    } finally {
      reset();
    }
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

  test('a page opened from the menu by keyboard stays at its top while its content arrives', async () => {
    const problems: string[] = [];
    try {
      for (const [width, height, path] of [[1440, 900, '/dashboard/activity'], [320, 568, '/dashboard/household']] as const) {
        reset();
        await page.size(width, height);
        await page.media('light');
        await show(screens[0]);
        await page.evaluate(`scrollTo(0, 0); document.querySelector('nav[aria-label="Main"] a[href="${path}"]').focus()`);
        await page.press('Enter');
        await page.until(`location.pathname === '${path}' && !document.querySelector('[aria-busy="true"]')`, `${path} to load`);
        await page.evaluate(`new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done)))`);
        const scrolled = await page.evaluate<number>('scrollY');
        if (scrolled) problems.push(`${path} at ${width}px scrolled down ${scrolled}px`);
      }
    } finally {
      reset();
    }
    assert.deepEqual(problems, []);
  });

  const focus = (selector: string) => page.evaluate(`document.querySelector(${JSON.stringify(selector)}).focus()`);
  const focused = (selector: string) => page.evaluate<boolean>(`document.activeElement === document.querySelector(${JSON.stringify(selector)})`);
  const focusButton = (name: string) =>
    page.evaluate(`[...document.querySelectorAll('button')].find((b) => (b.getAttribute('aria-label') ?? b.textContent).startsWith(${JSON.stringify(name)})).focus()`);

  for (const [key, label] of [['Enter', 'Enter'], [' ', 'Space']] as const)
    test(`${label} presses the shared button, the retry after a failure included`, async () => {
      await page.size(1440, 900);
      try {
        for (const screen of otherScreens.filter((item) => item.name === 'Failed' || item.name === 'Explorer failed')) {
          reset();
          await show(screen);
          await focusButton('Try again');
          state.failing.clear();
          await page.press(key);
          await page.until(`!document.querySelector('[role="alert"]') && !document.querySelector('[aria-busy="true"]')`, `${screen.name} to load again`);
        }
        reset();
        await show(screens.find((item) => item.name.startsWith('Activity'))!);
        await focusButton('Deny');
        await page.press(key);
        await page.until(says('Denied, nothing changed'), 'the approval to be denied');
      } finally {
        reset();
      }
    });

  for (const [name, path, invoker, popover, pets] of [
    ['Services', '/dashboard/lenses', '.services-button', '#services', 1],
    ['Account', '/dashboard/lenses', '.account-button', '#account', 1],
    ['"+N more"', `/dashboard/lenses/pets/${petId}`, '.switcher [popovertarget]', '#more-subjects', subjects],
  ] as const)
    test(`the keyboard opens and closes the ${name} popover`, async () => {
      await page.size(1440, 900);
      const open = `document.querySelector('${popover}').matches(':popover-open')`;
      try {
        await show({ name, path, ready: `Boolean(document.querySelector('${invoker}'))`, given: () => void (state.pets = pets) });
        for (const key of ['Enter', ' '] as const) {
          await focus(invoker);
          await page.press(key);
          await page.until(open, `${name} to open`);
          await page.press('Tab');
          assert.ok(await page.evaluate<boolean>(`document.querySelector('${popover}').contains(document.activeElement)`), 'Tab goes into the popover');
          await page.press('Escape');
          await page.until(`!${open}`, `Escape to close ${name}`);
          assert.ok(await focused(invoker), 'focus returns to the button that opened it');
          await page.press(key);
          await page.until(open, `${name} to open again`);
          await page.press(key);
          await page.until(`!${open}`, `the same button to close ${name}`);
        }
      } finally {
        reset();
      }
    });

  test('Escape on the approval review refuses it, and nothing runs', async () => {
    await page.size(1440, 900);
    await show({ name: 'Activity', path: '/dashboard/activity', ready: says('Stop sharing') });
    await focusButton('Stop sharing');
    await page.press('Enter');
    await page.until(`document.activeElement.classList.contains('review')`, 'focus to move to the review');
    await page.press('Escape');
    await page.until(says('Denied, nothing changed'), 'the refusal');
    await page.press('Tab');
    assert.ok(await page.evaluate<boolean>(`Boolean(document.activeElement.closest('main'))`), 'Tab carries on within the page');
  });

  test('the explorer keeps its buttons at 44 pixels and its keyboard place when going back', async () => {
    await page.size(1440, 900);
    try {
      await show(otherScreens.find((item) => item.name === 'Explorer rows')!);
      assert.deepEqual(
        await page.evaluate<string[]>(`[...document.querySelectorAll('.explorer button')]
          .filter((b) => b.checkVisibility() && (b.getBoundingClientRect().height < 44 || !b.classList.contains('button'))).map((b) => b.textContent)`),
        [],
      );
      await focusButton('Back');
      await page.press('Enter');
      await page.until(says('Schema versions'), 'the status');
      assert.ok(await focused('.explorer section'), 'focus stays with what Back showed');
    } finally {
      reset();
    }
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
