// The browser driver must not leave a browser running when it cannot start: the test process would never exit.
import assert from 'node:assert/strict';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { launch } from './headless.ts';

test('a browser that never opens its port is stopped and reported', async () => {
  const folder = await mkdtemp(join(tmpdir(), 'sailfold-headless-'));
  const script = join(folder, 'silent-browser.mjs');
  const pidFile = join(folder, 'pid');
  await writeFile(
    script,
    `import { writeFileSync } from 'node:fs';
writeFileSync(${JSON.stringify(pidFile)}, String(process.pid));
setInterval(() => {}, 1000);`,
  );
  let pid = 0;
  try {
    await assert.rejects(launch(process.execPath, { args: [script], portWaitMs: 3000 }), /did not open its DevTools port within 3 seconds/);
    pid = Number(await readFile(pidFile, 'utf8'));
    assert.throws(() => process.kill(pid, 0), 'the browser is still running');
  } finally {
    if (pid) try { process.kill(pid); } catch {}
    await rm(folder, { recursive: true, force: true });
  }
});
