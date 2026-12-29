import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
const css = read('../src/design/tokens.css');
const tokens: Record<'light' | 'dark', Record<string, string>> = JSON.parse(read('../../docs/brand/sailfold/tokens.json'));

/** The --sf-* declarations of one CSS block. */
function block(source: string, selector: string): Record<string, string> {
  const start = source.indexOf(`${selector} {`);
  assert.ok(start >= 0, `No ${selector} block`);
  const body = source.slice(start, source.indexOf('}', start));
  return Object.fromEntries([...body.matchAll(/(--sf-[\w-]+):\s*([^;]+);/g)].map((match) => [match[1], match[2].trim()]));
}

const light = block(css, ':root');
const dark = block(css, "[data-theme='dark']");

test('the color tokens are the Sailfold ones', () => {
  for (const [theme, declared] of [['light', light], ['dark', dark]] as const) {
    const colors = Object.entries(declared).filter(([, value]) => value.startsWith('#'));
    const expected = Object.entries(tokens[theme]).map(([role, value]) => [
      `--sf-${role.replace(/[A-Z]/g, (letter) => `-${letter.toLowerCase()}`)}`,
      value,
    ]);
    assert.deepEqual(Object.fromEntries(colors), Object.fromEntries(expected), `${theme} colors in tokens.css`);
  }
});

test('the brand art in the web app is the approved art, unchanged', () => {
  for (const name of ['lockup', 'lockup-dark', 'mark-small', 'mark-small-dark', 'mark-tiny', 'mark-tiny-dark'])
    assert.equal(
      read(`../src/brand/${name}.svg`),
      read(`../../docs/brand/sailfold/${name}.svg`),
      `web/src/brand/${name}.svg is out of date. Copy it again from docs/brand/sailfold/.`,
    );
});

test('the page, the manifest and notifications use Sailfold icons of the stated size', () => {
  const page = read('../index.html');
  const worker = read('../public/sw.js');
  const manifest = JSON.parse(read('../public/manifest.webmanifest'));
  assert.equal(manifest.name, 'Sailfold');
  assert.equal(manifest.short_name, 'Sailfold');
  assert.match(page, /<title>Sailfold<\/title>/);
  for (const [, icon] of page.matchAll(/rel="icon" href="\/([^"]+)"/g))
    assert.ok(existsSync(new URL(`../${icon}`, import.meta.url)), `${icon} is missing`);
  assert.match(page, /rel="apple-touch-icon" href="\/assets\/brand\/sailfold-180\.png"/);
  assert.match(worker, /icon: '\/assets\/brand\/sailfold-180\.png'/);
  for (const size of [180, 512]) {
    const png = readFileSync(new URL(`../public/assets/brand/sailfold-${size}.png`, import.meta.url));
    // Width and height are the first two fields of the PNG header chunk.
    assert.deepEqual([png.readUInt32BE(16), png.readUInt32BE(20)], [size, size]);
  }
  assert.deepEqual(
    manifest.icons.map((icon: { src: string }) => icon.src),
    ['/assets/brand/sailfold-180.png', '/assets/brand/sailfold-512.png'],
  );
});

/** WCAG 2.2 contrast ratio of two #rrggbb colors. */
function contrast(a: string, b: string): number {
  const luminance = (hex: string) => {
    assert.match(hex, /^#[0-9a-f]{6}$/i);
    const [r, g, blue] = [1, 3, 5].map((at) => {
      const channel = parseInt(hex.slice(at, at + 2), 16) / 255;
      return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
    });
    return 0.2126 * r + 0.7152 * g + 0.0722 * blue;
  };
  const [high, low] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (high + 0.05) / (low + 0.05);
}

// [text or graphic, background, minimum]. Success chips sit on the accent-soft color.
const pairs: Array<[string, string, number]> = [
  ...['canvas', 'surface', 'sunk', 'accent-soft'].map((on): [string, string, number] => ['ink', on, 4.5]),
  ...['canvas', 'surface', 'sunk'].map((on): [string, string, number] => ['muted', on, 4.5]),
  ['accent', 'canvas', 4.5],
  ['accent', 'surface', 4.5],
  ['on-accent', 'accent', 4.5],
  ['attention', 'attention-soft', 4.5],
  ['attention', 'canvas', 4.5],
  ['success', 'success-soft', 4.5],
  ['danger', 'danger-soft', 4.5],
  ['danger', 'surface', 4.5],
  ['info', 'info-soft', 4.5],
  ['on-feature', 'feature', 4.5],
  ['on-feature-muted', 'feature', 4.5],
  // Focus ring and control borders.
  ['accent', 'canvas', 3],
  ['accent', 'surface', 3],
  ['on-feature', 'feature', 3],
  ['control', 'canvas', 3],
  ['control', 'surface', 3],
];

for (const [name, theme] of [['light', light], ['dark', { ...light, ...dark }]] as const)
  test(`${name} theme text, controls and focus rings meet WCAG AA`, () => {
    for (const [fore, back, minimum] of pairs) {
      const ratio = contrast(theme[`--sf-${fore}`], theme[`--sf-${back}`]);
      assert.ok(ratio >= minimum, `${fore} on ${back} is ${ratio.toFixed(2)}:1, needs ${minimum}:1`);
    }
  });

test('fonts are served from this origin and ship with their licenses', () => {
  const fonts = read('../src/design/fonts.css');
  const sources = [...fonts.matchAll(/url\('([^']+)'\)/g)].map((match) => match[1]);
  assert.equal(sources.length, 2);
  for (const source of sources) {
    assert.match(source, /^\.\.\/fonts\/[\w-]+\.woff2$/);
    assert.ok(existsSync(new URL(source, new URL('../src/design/', import.meta.url))), `${source} is missing`);
  }
  for (const font of ['instrument-sans', 'bricolage-grotesque'])
    assert.match(read(`../public/assets/licenses/${font}.LICENSE.txt`), /SIL OPEN FONT LICENSE/i);
  assert.match(read('../public/assets/licenses/lucide.LICENSE.txt'), /ISC License/);
});

test('the Gateway policy for the app lets it load its own fonts', () => {
  const policy = read('../../Sailfold.Gateway/WebHosting.cs');
  assert.match(policy, /style-src 'self'; font-src 'self';/);
});

test('reduced motion also stops what pseudo-elements draw, such as the busy spinner', () => {
  const rule = read('../src/styles.css').match(/@media \(prefers-reduced-motion: reduce\) \{\s*([^{]+)\{/);
  assert.ok(rule, 'styles.css has no prefers-reduced-motion rule');
  assert.deepEqual(rule[1].split(',').map((selector) => selector.trim()), ['*', '*::before', '*::after']);
});
