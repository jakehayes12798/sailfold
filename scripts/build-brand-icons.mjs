// Writes the icons the Gateway serves (Sailfold.Gateway/Brand/) and the mobile app's art (mobile/assets/ and
// mobile/src/brandArt.ts) from the Sailfold masters in docs/brand/sailfold/.
// The SVGs are copied; the PNGs and favicon.ico are rendered by a headless Chrome or Edge, so no package is needed.
// Run `node scripts/build-brand-icons.mjs` after scripts/build-sailfold-brand.mjs. Set BROWSER_PATH if no browser is found.
import { execFileSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const masters = join(root, 'docs', 'brand', 'sailfold');
const out = join(root, 'Sailfold.Gateway', 'Brand');

// Served name -> master. The style guide gives the face alone under 24 px and the small mark from 24 to 32 px.
const copies = {
  'icon.svg': 'icon.svg',
  'favicon.svg': 'mark-tiny.svg',
  'lockup.svg': 'lockup.svg',
  'lockup-dark.svg': 'lockup-dark.svg',
};
const renders = [
  ['icon-16.png', 'mark-tiny.svg', 16],
  ['icon-32.png', 'mark-small.svg', 32],
  ['icon-48.png', 'icon.svg', 48],
  ['apple-touch-icon.png', 'icon.svg', 180],
  ['icon-256.png', 'icon.svg', 256],
  ['icon-512.png', 'icon.svg', 512],
];

// Mobile app images: [name under mobile/assets, master, size, share of the canvas the art fills, color for currentColor].
// Android masks the adaptive icon to a circle or squircle, so the whole animal sits inside 60% of that canvas.
const mobileRenders = [
  ['icon.png', 'icon.svg', 1024],
  ['adaptive-icon.png', 'mark.svg', 1024, 0.6],
  ['adaptive-icon-mono.png', 'mark-mono.svg', 1024, 0.6, '#000000'],
  ['splash.png', 'mark-dark.svg', 1024],
  ['notification-icon.png', 'mark-tiny-mono.svg', 96, 1, '#FFFFFF'],
];

// The SVGs the mobile app draws itself, by the name mobile/src/brandArt.ts exports.
const mobileArt = {
  lockup: 'lockup.svg',
  lockupDark: 'lockup-dark.svg',
  markSmall: 'mark-small.svg',
  markSmallDark: 'mark-small-dark.svg',
};

const browser = [
  process.env.BROWSER_PATH,
  'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe',
  'C:/Program Files/Google/Chrome/Application/chrome.exe',
  '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome',
  '/usr/bin/chromium',
  '/usr/bin/google-chrome',
].find(path => path && existsSync(path));
if (!browser) throw new Error('No Chrome or Edge found to render the PNG icons. Install one, or set BROWSER_PATH to its executable.');

for (const [name, master] of Object.entries(copies)) copyFileSync(join(masters, master), join(out, name));

// One page draws every PNG on a canvas of its exact size and prints the results into the DOM.
const all = [
  ...renders.map(([name, master, size]) => [join(out, name), master, size]),
  ...mobileRenders.map(([name, ...job]) => [join(root, 'mobile', 'assets', name), ...job]),
];
const jobs = all.map(([, master, size, fill = 1, color], id) => {
  const source = readFileSync(join(masters, master), 'utf8');
  const art = color ? source.replaceAll('currentColor', color) : source;
  return [id, `data:image/svg+xml;base64,${Buffer.from(art).toString('base64')}`, size, fill];
});
const work = mkdtempSync(join(tmpdir(), 'brand-icons-'));
try {
  const page = join(work, 'render.html');
  writeFileSync(page, `<!doctype html><pre id="out"></pre><script>
const jobs = ${JSON.stringify(jobs)};
Promise.all(jobs.map(async ([id, source, size, fill]) => {
  const image = new Image(size, size); image.src = source; await image.decode();
  const canvas = document.createElement('canvas'); canvas.width = canvas.height = size;
  const drawn = size * fill, edge = (size - drawn) / 2;
  canvas.getContext('2d').drawImage(image, edge, edge, drawn, drawn);
  return 'png' + id + ' ' + canvas.toDataURL('image/png').split(',')[1];
})).then(lines => { document.getElementById('out').textContent = lines.join('\\n'); });
</script>`);
  const dom = execFileSync(browser,
    ['--headless', '--disable-gpu', `--user-data-dir=${join(work, 'profile')}`, '--virtual-time-budget=10000', '--dump-dom', pathToFileURL(page).href],
    { encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  for (const [id, [path]] of all.entries()) {
    const data = dom.match(new RegExp(`png${id} ([A-Za-z0-9+/=]+)`))?.[1];
    if (!data) throw new Error(`${browser} did not render ${path}. Run it again, or set BROWSER_PATH to another Chrome or Edge.`);
    writeFileSync(path, Buffer.from(data, 'base64'));
  }
} finally {
  rmSync(work, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
}

// favicon.ico: the 16, 32 and 48 px PNGs as PNG-compressed frames.
const sizes = [16, 32, 48];
const frames = sizes.map(size => readFileSync(join(out, `icon-${size}.png`)));
const header = Buffer.alloc(6 + 16 * sizes.length);
header.writeUInt16LE(1, 2);
header.writeUInt16LE(sizes.length, 4);
let offset = header.length;
sizes.forEach((size, i) => {
  const at = 6 + 16 * i;
  header.writeUInt8(size, at);
  header.writeUInt8(size, at + 1);
  header.writeUInt16LE(1, at + 4);
  header.writeUInt16LE(32, at + 6);
  header.writeUInt32LE(frames[i].length, at + 8);
  header.writeUInt32LE(offset, at + 12);
  offset += frames[i].length;
});
writeFileSync(join(out, 'favicon.ico'), Buffer.concat([header, ...frames]));

const art = Object.entries(mobileArt).map(([name, master]) =>
  `export const ${name} =\n  ${JSON.stringify(readFileSync(join(masters, master), 'utf8').trim())};\n`);
writeFileSync(join(root, 'mobile', 'src', 'brandArt.ts'),
  `// Written by scripts/build-brand-icons.mjs from docs/brand/sailfold/. Do not edit; a test keeps it equal to them.\n${art.join('')}`);
console.log(`Wrote the Gateway brand icons to ${out} and the mobile app art to ${join(root, 'mobile')}`);
