// Drives an installed Chromium browser (Edge or Chrome) over the DevTools protocol, so layout is measured, not
// guessed. No browser is downloaded and no extra driver package is needed.
import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as sleep } from 'node:timers/promises';

const candidates = [
  process.env.CHROME_PATH,
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  '/usr/bin/google-chrome',
  '/usr/bin/chromium',
  '/usr/bin/chromium-browser',
];

/** The browser to use, or undefined when this computer has none. */
export const browserPath = candidates.find((path) => path && existsSync(path));

export type Page = Awaited<ReturnType<typeof launch>>;

/**
 * Starts a headless browser with an empty profile and returns its one page. A start that fails leaves no browser
 * running: a child left behind keeps the test process alive until the CI job times out.
 */
export async function launch(path: string, { args = [] as string[], portWaitMs = 30_000 } = {}) {
  const profile = await mkdtemp(join(tmpdir(), 'sailfold-layout-'));
  const child = spawn(
    path,
    [...args, '--headless=new', '--remote-debugging-port=0', `--user-data-dir=${profile}`, '--no-first-run', '--disable-gpu', '--hide-scrollbars', 'about:blank'],
    { stdio: 'ignore' },
  );
  const exited = new Promise<void>((resolve) => {
    child.once('exit', () => resolve());
    child.once('error', () => resolve()); // It never started, so there is no exit to wait for.
  });
  try {
    return await connect(path, profile, child, exited, portWaitMs);
  } catch (cause) {
    child.kill('SIGKILL');
    await exited;
    await removeProfile(profile);
    throw cause;
  }
}

// The browser can hold a file of its profile for a moment after it exits.
const removeProfile = (profile: string) => rm(profile, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }).catch(() => {});

async function connect(path: string, profile: string, child: ReturnType<typeof spawn>, exited: Promise<void>, portWaitMs: number) {

  let port = '';
  for (const deadline = Date.now() + portWaitMs; !port && Date.now() < deadline; ) {
    await sleep(100);
    port = (await readFile(join(profile, 'DevToolsActivePort'), 'utf8').catch(() => '')).split('\n')[0];
  }
  if (!port) throw new Error(`${path} did not open its DevTools port within ${portWaitMs / 1000} seconds. Run it again, or set CHROME_PATH to another browser.`);
  let target: { webSocketDebuggerUrl: string } | undefined;
  for (let attempt = 0; !target && attempt < 100; attempt++) {
    const list = (await (await fetch(`http://127.0.0.1:${port}/json/list`)).json()) as Array<{ type: string; webSocketDebuggerUrl: string }>;
    target = list.find((item) => item.type === 'page');
    if (!target) await sleep(100);
  }
  if (!target) throw new Error(`${path} opened no page to drive.`);

  const socket = new WebSocket(target.webSocketDebuggerUrl);
  await new Promise((resolve, reject) => {
    socket.addEventListener('open', resolve, { once: true });
    socket.addEventListener('error', reject, { once: true });
  });
  let sequence = 0;
  const waiting = new Map<number, { resolve: (value: any) => void; reject: (cause: Error) => void }>();
  socket.addEventListener('message', ({ data }) => {
    const answer = JSON.parse(String(data));
    const asked = waiting.get(answer.id);
    if (!asked) return;
    waiting.delete(answer.id);
    if (answer.error) asked.reject(new Error(answer.error.message));
    else asked.resolve(answer.result);
  });
  const send = (method: string, params: object = {}) =>
    new Promise<any>((resolve, reject) => {
      const id = ++sequence;
      waiting.set(id, { resolve, reject });
      socket.send(JSON.stringify({ id, method, params }));
    });
  await send('Page.enable');
  await send('Network.enable');

  /** Runs an expression in the page and returns its value. */
  async function evaluate<T>(expression: string): Promise<T> {
    const { result, exceptionDetails } = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
    if (exceptionDetails) throw new Error(exceptionDetails.exception?.description ?? exceptionDetails.text);
    return result.value as T;
  }

  async function until(expression: string, what: string) {
    for (let attempt = 0; attempt < 600; attempt++) {
      if (await evaluate(expression).catch(() => false)) return;
      await sleep(50);
    }
    const seen = await evaluate<string>('document.body.innerText.slice(0, 400)').catch(() => '');
    throw new Error(`Timed out waiting for ${what}. The page says: ${seen}`);
  }

  return {
    send,
    evaluate,
    until,
    async size(width: number, height: number) {
      await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });
    },
    async media(theme: 'light' | 'dark', forced = false) {
      await send('Emulation.setEmulatedMedia', {
        features: [
          { name: 'prefers-color-scheme', value: theme },
          { name: 'prefers-reduced-motion', value: 'reduce' },
          { name: 'forced-colors', value: forced ? 'active' : 'none' },
        ],
      });
    },
    async press(key: 'Tab' | 'Enter' | 'Escape' | ' ') {
      const code = { Tab: 9, Enter: 13, Escape: 27, ' ': 32 }[key];
      const text = key === 'Enter' ? '\r' : key === ' ' ? ' ' : undefined;
      await send('Input.dispatchKeyEvent', { type: text ? 'keyDown' : 'rawKeyDown', key, windowsVirtualKeyCode: code, text });
      await send('Input.dispatchKeyEvent', { type: 'keyUp', key, windowsVirtualKeyCode: code });
    },
    async close() {
      await send('Browser.close').catch(() => {});
      socket.close();
      const timer = setTimeout(() => child.kill(), 5000);
      await exited;
      clearTimeout(timer);
      await removeProfile(profile);
    },
  };
}
