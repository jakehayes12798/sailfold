import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import { tools } from './syntheticGateway.ts';

test('every tool the synthetic Gateway stubs is one the app names, so a renamed tool cannot leave a stale stub', () => {
  const source = ['../src', '../../packages/shared/src']
    .flatMap((folder) => {
      const root = fileURLToPath(new URL(folder, import.meta.url));
      return readdirSync(root, { recursive: true, encoding: 'utf8' })
        .filter((file) => /\.tsx?$/.test(file))
        .map((file) => readFileSync(`${root}/${file}`, 'utf8'));
    })
    .join('\n');
  assert.deepEqual(
    Object.keys(tools).filter((tool) => !new RegExp(`['"\`]${tool}['"\`]`).test(source)),
    [],
  );
});
