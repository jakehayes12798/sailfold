// A DOM for tests that drive the whole app: the document, the page rendered into it and what a member does there.
import assert from 'node:assert/strict';
import { after, afterEach, before } from 'node:test';
import { JSDOM } from 'jsdom';
import type { ViteDevServer } from 'vite';
import { appServer } from './vite.ts';

const dom = new JSDOM('<!doctype html><div id="root"></div>', { url: 'https://sailfold.example/dashboard' });
export const { window } = dom;
for (const [name, value] of Object.entries({
  window,
  document: window.document,
  location: window.location,
  history: window.history,
  navigator: window.navigator,
  addEventListener: window.addEventListener.bind(window),
  removeEventListener: window.removeEventListener.bind(window),
  getComputedStyle: window.getComputedStyle.bind(window),
  innerHeight: window.innerHeight,
  scrollTo: () => {},
  // jsdom lays nothing out, so nothing ever changes size.
  ResizeObserver: class {
    observe() {}
    disconnect() {}
  },
  IS_REACT_ACT_ENVIRONMENT: true,
}))
  Object.defineProperty(globalThis, name, { value, configurable: true, writable: true });

let vite: ViteDevServer;
export let react: typeof import('react');
let client: typeof import('react-dom/client');
let root: import('react-dom/client').Root | undefined;

before(async () => {
  react = await import('react');
  client = await import('react-dom/client');
  vite = await appServer();
});
after(async () => {
  await vite.close();
  window.close();
});
afterEach(unmount);

/** Removes the page, if one is open. */
export async function unmount() {
  await react.act(async () => root?.unmount());
  root = undefined;
}

export const tick = () => react.act(() => new Promise<void>((resolve) => setTimeout(resolve, 0)));

/** Long enough for the first lazy module load on a loaded CI runner. */
const patienceMs = 10_000;

export async function until(predicate: () => unknown, what: string) {
  const deadline = Date.now() + patienceMs;
  while (!predicate()) {
    if (Date.now() > deadline)
      assert.fail(`Timed out after ${patienceMs} ms waiting for ${what}. The page says: ${text()}`);
    await tick();
  }
}

export const text = () => window.document.body.textContent ?? '';
const buttons = () => [...window.document.querySelectorAll('button')];
export const button = (name: string) =>
  buttons().find((item) => (item.getAttribute('aria-label') ?? item.textContent) === name);

export async function click(name: string) {
  await until(() => button(name) && !button(name)!.disabled, `the "${name}" button`);
  await react.act(async () => button(name)!.click());
}

/** Types into the field with this label, as React hears it. */
export async function type(label: string, value: string) {
  const field = () =>
    [...window.document.querySelectorAll('label')].find((item) => item.firstChild?.textContent === label)?.querySelector('input');
  await until(field, `the "${label}" field`);
  await react.act(async () => {
    Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value')!.set!.call(field(), value);
    field()!.dispatchEvent(new window.Event('input', { bubbles: true }));
  });
}

/** Loads a module as the page does, so an error class in a test is the one the page checks for. */
export const load = (path: string) => vite.ssrLoadModule(path);

/** Renders one component of the app on its own. */
export async function mount(file: string, name: string, props: object) {
  const module = await vite.ssrLoadModule(`/src/${file}`);
  root = client.createRoot(window.document.getElementById('root')!);
  await react.act(async () => root!.render(react.createElement(module[name], props)));
}

export async function open(path: string) {
  window.history.replaceState(null, '', path);
  const { App } = await vite.ssrLoadModule('/src/App.tsx');
  root = client.createRoot(window.document.getElementById('root')!);
  await react.act(async () => root!.render(react.createElement(App)));
}
