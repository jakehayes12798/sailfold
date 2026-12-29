// The one way tests load the app's modules: Node does not run JSX, so Vite (already a dependency) does.
import { fileURLToPath } from 'node:url';
import { createServer, type ViteDevServer } from 'vite';

/**
 * A Vite server over this web app, for loading its modules in a test. `fileURLToPath`, not the address's `pathname`,
 * so a checkout in a folder with a space or a non-ASCII character still works.
 */
export const appServer = (): Promise<ViteDevServer> =>
  createServer({
    root: fileURLToPath(new URL('..', import.meta.url)),
    logLevel: 'error',
    appType: 'custom',
    server: { middlewareMode: true, ws: false, watch: null },
  });
