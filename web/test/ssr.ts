// Renders one component of the app to static markup, for tests that need no DOM. Importing this starts and stops Vite.
import { after, before } from 'node:test';
import { createElement, type FunctionComponent } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import type { ViteDevServer } from 'vite';
import { appServer } from './vite.ts';

let vite: ViteDevServer;
before(async () => {
  vite = await appServer();
});
after(() => vite.close());

/** Loads a module as the page does. The path is relative to `src`. */
export const load = <T>(file: string) => vite.ssrLoadModule(`/src/${file}`) as Promise<T>;

export async function render(file: string, name: string, props: object): Promise<string> {
  const module = await load<Record<string, FunctionComponent<any>>>(file);
  return renderToStaticMarkup(createElement(module[name], props));
}
