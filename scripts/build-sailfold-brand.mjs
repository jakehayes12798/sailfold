// Writes the Sailfold SVG masters and app icons to docs/brand/sailfold/.
// The drawing lives here once; edit this file and run `node scripts/build-sailfold-brand.mjs`.
import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const out = join(dirname(fileURLToPath(import.meta.url)), '..', 'docs', 'brand', 'sailfold');

const DARK = '#14142B', CREAM = '#FFE6C4', PINK = '#F19C93', WHITE = '#FFFFFF', PAPER = '#F7F6F2';
const INDIGO = '#3D4475', INDIGO_LIGHT = '#8C96D6';

// Geometry in the drawing's own 100-wide space; FIT places it inside a 100x100 view box with clear edges.
const FIT = 'translate(3.5 1.6) scale(.93)';
const SHEET = 'M10 24C28 36 72 36 90 24C96 21 99 25 95 30C86 45 86 62 92 76C94 82 90 85 85 82C69 74 31 74 15 82C10 85 6 82 8 76C14 62 14 45 5 30C1 25 4 21 10 24Z';
const HEAD = 'M50 9C64 9 74 17 74 27C74 36 62 45 50 45C38 45 26 36 26 27C26 17 36 9 50 9Z';
const EAR = 'M9 17C11 4 22-3 29 1C35 6 31 19 19 25Z';
const EAR_IN = 'M15 15C17 8 23 3.5 26.5 5C29 9 26 16 19 20Z';
const TAIL = 'M50 78C50 97 68 101 78 91';
const TAIL_TIP = 'M73 95.5Q76 94 78 91';
// The stripe stops short of the top of the head: reaching the edge, it read as a cut in the skull on dark backgrounds.
const STRIPE = 'M50 12.6C52 12.6 53 14.2 52.7 16.2C52 21.5 51 25.5 50 29.5C49 25.5 48 21.5 47.3 16.2C47 14.2 48 12.6 50 12.6Z';
const PAWS = [[8, 25.5], [92, 25.5], [12, 80], [88, 80]];

const svg = (title, body, viewBox = '0 0 100 100') =>
  `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${viewBox}" role="img" aria-label="${title}"><title>${title}</title>${body}</svg>\n`;

const ears = (fill, inner) => [1, -1].map(s =>
  `<g transform="translate(50 0) scale(${s} 1)"><path d="${EAR}" fill="${fill}" stroke="${fill}" stroke-width="2.5" stroke-linejoin="round"/><path d="${EAR_IN}" fill="${inner}"/></g>`).join('');

const tail = (fill, tip) =>
  `<path d="${TAIL}" fill="none" stroke="${fill}" stroke-width="10" stroke-linecap="round"/><path d="${TAIL_TIP}" fill="none" stroke="${tip}" stroke-width="10" stroke-linecap="round"/>`;

// The full mark. `body` colors the animal; `symbol` is drawn on its belly.
function mark({ body = INDIGO, symbol = '' } = {}) {
  const eye = x => `<circle cx="${x}" cy="27" r="5.6" fill="${DARK}"/><circle cx="${x - 1.7}" cy="25" r="1.9" fill="${WHITE}"/><circle cx="${x + 2}" cy="29.4" r=".9" fill="${WHITE}"/>`;
  const patch = (x, a) => `<ellipse cx="${x}" cy="26.5" rx="8.4" ry="7.4" transform="rotate(${a} ${x} 26.5)" fill="${DARK}" opacity=".55"/>`;
  return `<g transform="${FIT}">${tail(body, DARK)}<path d="${SHEET}" fill="${body}"/>`
    + PAWS.map(([x, y]) => `<circle cx="${x}" cy="${y}" r="4.6" fill="${PINK}"/>`).join('')
    + ears(body, PINK)
    + `<path d="${HEAD}" fill="${body}" stroke="${WHITE}" stroke-opacity=".4" stroke-width="1.1"/>`
    + `<path d="M50 29C55 35 63 37 70.1 36.07C65.6 41.2 57.8 45 50 45C42.2 45 34.4 41.2 29.9 36.07C37 37 45 35 50 29Z" fill="${CREAM}"/>`
    + patch(39.5, 22) + patch(60.5, -22) + eye(40) + eye(60)
    + `<path d="${STRIPE}" fill="${DARK}" opacity=".7"/><path d="M47.2 36Q50 34.4 52.8 36Q51.8 39 50 39.4Q48.2 39 47.2 36Z" fill="${PINK}"/>`
    + (symbol && `<g transform="translate(50 60)">${symbol}</g>`) + '</g>';
}

// 16 to 32 px: a bigger head, no paws, muzzle or nose, so the eyes survive. A symbol, if any, fills the belly.
const small = (body = INDIGO, symbol = '') =>
  `<path d="M50 82C50 99 72 100 82 88" fill="none" stroke="${body}" stroke-width="13" stroke-linecap="round"/>`
  + `<path d="M6 40C28 52 72 52 94 40C100 37 102 43 97 47C88 58 88 72 95 84C98 90 92 93 87 90C70 80 30 80 13 90C8 93 2 90 5 84C12 72 12 58 3 47C-2 43 0 37 6 40Z" fill="${body}"/>`
  + [1, -1].map(s => `<g transform="translate(50 0) scale(${s} 1)"><path d="M14 20C16 2 32-4 41 3C47 11 41 28 26 34Z" fill="${body}"/></g>`).join('')
  + `<ellipse cx="50" cy="35" rx="34" ry="27" fill="${body}" stroke="${WHITE}" stroke-opacity=".45" stroke-width="2"/>`
  + [35, 65].map(x => `<circle cx="${x}" cy="37" r="11" fill="${DARK}" stroke="${WHITE}" stroke-width="2.5"/><circle cx="${x - 3}" cy="33.5" r="3.8" fill="${WHITE}"/>`).join('')
  + (symbol && `<g transform="translate(50 72) scale(1.15)">${symbol}</g>`);
const smallSvg = (title, body, symbol) => svg(title, small(body, symbol), '-1 -2 102 102');

// Under 24 px: the face alone, drawn on a 16 unit grid. Only ears, head, eyes and stripe survive at that size.
const tinyShape = fill => [1, -1].map(s => `<g transform="translate(8 0) scale(${s} 1)"><path d="M2 7C1.6 3 3.6 .5 5.8 .6C8.2 1 8.4 5 6 8.4Z" fill="${fill}" stroke="${fill}" stroke-width=".8" stroke-linejoin="round"/></g>`).join('')
  + `<path d="M8 3C12.4 3 15.6 5.8 15.6 9.2C15.6 12.6 11 15.8 8 15.8C5 15.8 .4 12.6 .4 9.2C.4 5.8 3.6 3 8 3Z" fill="${fill}"/>`;
const tinyStripe = 'M8 4.1C8.8 4.1 9.2 4.7 9 5.4L8 9L7 5.4C6.8 4.7 7.2 4.1 8 4.1Z';
const tiny = body => tinyShape(body)
  + [4.6, 11.4].map(x => `<circle cx="${x}" cy="9.8" r="2.4" fill="${DARK}" stroke="${WHITE}" stroke-width=".7"/>`).join('')
  + `<path d="${tinyStripe}" fill="${DARK}"/>`;
const tinyMono = `<mask id="cut" maskUnits="userSpaceOnUse" x="0" y="0" width="16" height="16"><rect width="16" height="16" fill="#fff"/>`
  + [4.6, 11.4].map(x => `<circle cx="${x}" cy="9.8" r="2.4" fill="#000"/>`).join('')
  + `<path d="${tinyStripe}" fill="#000"/></mask><g mask="url(#cut)">${tinyShape('currentColor')}</g>`;

// The same face with full detail, for avatars, stickers, loading screens and anywhere the whole animal is too much.
// It is the 16 unit silhouette scaled up, so the small and large faces match.
function face(body = INDIGO, asleep = false) {
  const inner = [1, -1].map(s => `<g transform="translate(8 0) scale(${s} 1)"><path d="M3.4 5.9C3.2 3.6 4.5 1.9 5.8 1.8C7.1 2.2 7.1 4.6 5.7 6.4Z" fill="${PINK}"/></g>`).join('');
  const patch = [[4.7, 24], [11.3, -24]].map(([x, a]) => `<ellipse cx="${x}" cy="9.3" rx="3.1" ry="2.7" transform="rotate(${a} ${x} 9.3)" fill="${DARK}" opacity=".6"/>`).join('');
  const closed = [4.9, 11.1].map(x => `<path d="M${x - 1.7} 9.5q1.7 1.7 3.4 0" fill="none" stroke="${CREAM}" stroke-width=".55" stroke-linecap="round"/>`).join('');
  const eyes = asleep ? closed : [4.9, 11.1].map(x => `<circle cx="${x}" cy="9.6" r="2.15" fill="${DARK}"/><circle cx="${x - .65}" cy="8.85" r=".72" fill="${WHITE}"/><circle cx="${x + .75}" cy="10.5" r=".32" fill="${WHITE}"/>`).join('');
  return tinyShape(body) + inner
    + `<path d="M8 10.4C9.8 12.5 12.2 13 14.18 12.57C12.58 14.45 9.95 15.8 8 15.8C6.05 15.8 3.42 14.45 1.82 12.57C3.8 13 6.2 12.5 8 10.4Z" fill="${CREAM}" stroke="${CREAM}" stroke-width=".12" stroke-linejoin="round"/>`
    + patch + eyes + `<path d="M8 4.1C8.65 4.1 8.95 4.6 8.85 5.25C8.65 6.9 8.35 8.2 8 9.6C7.65 8.2 7.35 6.9 7.15 5.25C7.05 4.6 7.35 4.1 8 4.1Z" fill="${DARK}" opacity=".7"/>`
    + `<path d="M7.35 12.5Q8 12 8.65 12.5Q8.45 13.25 8 13.35Q7.55 13.25 7.35 12.5Z" fill="${PINK}"/>`
    + `<path d="M6.7 13.75Q8 15.15 9.3 13.75" fill="none" stroke="${DARK}" stroke-width=".36" stroke-linecap="round"/>`;
}

// Curled asleep with the tail wrapped round: for "nothing needs you" and other quiet empty screens.
const sleeping = (body = INDIGO) =>
  `<ellipse cx="54" cy="46" rx="43" ry="36" fill="${body}"/>`
  + `<path d="M42 13C66 8 90 24 94 46" fill="none" stroke="${DARK}" stroke-width="6" stroke-linecap="round"/>`
  + `<g transform="translate(8 14) rotate(-12 32 34) scale(3.9)">${face(body, true)}</g>`
  + `<path d="M93 50C97 80 62 92 30 80C14 74 8 66 12 60" fill="none" stroke="${body}" stroke-width="17" stroke-linecap="round"/>`
  + `<path d="M93 50C97 80 62 92 30 80C14 74 8 66 12 60" fill="none" stroke="${WHITE}" stroke-opacity=".16" stroke-width="17" stroke-linecap="round"/>`
  + `<path d="M30 80C14 74 8 66 12 60" fill="none" stroke="${DARK}" stroke-width="17" stroke-linecap="round"/>`;

// One color, in currentColor: face details are cut out of the silhouette.
const mono = `<mask id="cut" maskUnits="userSpaceOnUse" x="-5" y="-5" width="110" height="115"><rect x="-5" y="-5" width="110" height="115" fill="#fff"/>`
  + `<path d="${HEAD}" fill="none" stroke="#000" stroke-width="2.4"/>`
  + [40, 60].map(x => `<circle cx="${x}" cy="27" r="6" fill="#000"/><circle cx="${x - 1.7}" cy="25" r="2" fill="#fff"/>`).join('')
  + `<path d="${STRIPE}" fill="#000"/><path d="M47 36Q50 34 53 36Q52 39.6 50 40Q48 39.6 47 36Z" fill="#000"/></mask>`
  + `<g transform="${FIT}"><g mask="url(#cut)">${tail('currentColor', 'currentColor')}<path d="${SHEET}" fill="currentColor"/>`
  + PAWS.map(([x, y]) => `<circle cx="${x}" cy="${y}" r="4.6" fill="currentColor"/>`).join('')
  + ears('currentColor', 'currentColor') + `<path d="${HEAD}" fill="currentColor"/></g></g>`;

// One entry per app: name, color on light, lighter color for dark backgrounds, belly symbol.
// Belly symbols are centred on 0,0 in a box about 26 wide. The style guide says how to add an app.
const line = `fill="none" stroke="${WHITE}" stroke-width="4.6" stroke-linecap="round" stroke-linejoin="round"`;
const apps = {
  watch: ['Watch', '#3A4A8C', '#96A6EC', `<path d="M-7-10L11 0L-7 10Z" fill="${WHITE}" stroke="${WHITE}" stroke-width="3.5" stroke-linejoin="round"/>`],
  read: ['Read', '#6A4C93', '#BBA0E6', `<path d="M0-6Q-6-11-13-8V8Q-6 5 0 10Q6 5 13 8V-8Q6-11 0-6V10" ${line}/>`],
  find: ['Find', '#2F6FAE', '#84BDF0', `<circle cx="-2.5" cy="-2.5" r="8.5" ${line}/><path d="M4 4L11 11" ${line}/>`],
  cook: ['Cook', '#557A33', '#A3CF7A', `<path d="M-12-1H12Q11 11 0 11Q-11 11-12-1ZM-5-6q-3-3 0-6M5-6q-3-3 0-6" ${line}/>`],
  play: ['Play', '#A83E6E', '#F094BC', `<path d="M-7-6H7Q17 10 10 10L5 5H-5L-10 10Q-17 10-7-6Z" ${line}/>`],
};

// App icon: a full-bleed square; platforms round their own corners.
const icon = (title, body, symbol) => svg(title,
  `<rect width="100" height="100" fill="${PAPER}"/><g transform="translate(8 8) scale(.84)">${mark({ body, symbol })}</g>`);

// Lettering drawn for the wordmark and app names: one stroke weight, round ends. x-height 40 to 80,
// ascenders from 14, descenders to 100.
const LETTERS = {
  c: [32, 'M30 46C26 42 22 40 18 40C8 40 2 49 2 60C2 71 8 80 18 80C23 80 27 78 30 74'],
  e: [34, 'M3 60H31C31 48 26 40 17 40C8 40 2 49 2 60C2 71 8 80 18 80C24 80 28 78 31 75'],
  h: [32, 'M3 14V80M3 55C6 45 11 40 18 40C26 40 29 46 29 55V80'],
  k: [30, 'M3 14V80M26 41L4 63M12 56L28 80'],
  n: [32, 'M3 41V80M3 55C6 45 11 40 18 40C26 40 29 46 29 55V80'],
  p: [32, 'M3 41V100M3 60C3 48 9 40 17 40C25 40 30 48 30 60C30 72 25 80 17 80C9 80 3 72 3 60'],
  r: [21, 'M3 41V80M3 56C6 45 12 39 21 41'],
  t: [24, 'M8 23V69C8 79 15 82 23 78M1 42H20'],
  w: [46, 'M2 41L13 80L23 49L33 80L44 41'],
  y: [32, 'M3 41L16 77M29 41L15 91C12 99 8 102 3 99'],
  b: [32, 'M3 14V80M3 60C3 47 9 40 17 40C25 40 30 48 30 60C30 72 25 80 17 80C9 80 3 73 3 60'],
  g: [32, 'M29 40V86C29 96 22 101 14 100C10 99.5 7 98 5 96M29 60C29 47 23 40 15 40C7 40 2 48 2 60C2 72 7 80 15 80C23 80 29 72 29 60'],
  j: [14, 'M11 41V87C11 96 6 101 0 99'],
  m: [52, 'M3 41V80M3 55C6 45 10 40 16 40C23 40 26 46 26 55V80M26 55C29 45 33 40 39 40C46 40 49 46 49 55V80'],
  q: [32, 'M29 40V100M29 60C29 47 23 40 15 40C7 40 2 48 2 60C2 72 7 80 15 80C23 80 29 72 29 60'],
  u: [32, 'M3 41V65C3 74 7 80 14 80C21 80 26 75 29 65M29 41V80'],
  v: [32, 'M2 41L16 80L30 41'],
  x: [30, 'M3 41L27 80M27 41L3 80'],
  z: [30, 'M3 41H27L3 80H27'],
  s: [30, 'M27 45C23 39 6 38 5 49C5 59 28 58 28 70C28 83 8 83 3 74'],
  a: [32, 'M29 40V80M29 60C29 47 23 40 15 40C7 40 2 48 2 60C2 72 7 80 15 80C23 80 29 72 29 60'],
  i: [6, 'M3 41V80'],
  l: [6, 'M3 14V80'],
  f: [24, 'M9 80V27C9 17 15 12 24 15M1 42H21'],
  o: [38, 'M19 40C8 40 2 49 2 60C2 71 8 80 19 80C30 80 36 71 36 60C36 49 30 40 19 40Z'],
  d: [32, 'M29 14V80M29 60C29 47 23 40 15 40C7 40 2 48 2 60C2 72 7 80 15 80C23 80 29 72 29 60'],
};
function wordmark(ink, x0, text = 'sailfold') {
  let x = x0, body = '';
  for (const c of text) {
    if (!LETTERS[c]) throw new Error(`No drawn letter for "${c}" in "${text}". App names use lowercase a to z only: rename the app, or add the glyph to LETTERS in this script.`);
    const [w, d] = LETTERS[c];
    body += `<path transform="translate(${x} 0)" d="${d}" fill="none" stroke="${ink}" stroke-width="8" stroke-linecap="round" stroke-linejoin="round"/>`;
    if (c === 'i' || c === 'j') body += `<circle cx="${x + (c === 'i' ? 3 : 11)}" cy="28" r="5" fill="${ink}"/>`;
    x += w + 13;
  }
  return { body, end: x - 13 };
}
const word = ink => { const w = wordmark(ink, 6); return svg('Sailfold', w.body, `0 4 ${w.end + 6} 86`); };
const lockup = (ink, body) => { const w = wordmark(ink, 116); return svg('Sailfold', mark({ body }) + w.body, `0 0 ${w.end + 6} 100`); };

// An app's lockup: its detailed face, then its name in the same lettering as the Sailfold wordmark.
const appLockup = (title, face_, ink) => {
  const w = wordmark(ink, 102, title.toLowerCase());
  return svg(title, `<g transform="translate(2 8) scale(5)">${face_}</g>${w.body}`, `0 0 ${w.end + 6} 106`);
};

mkdirSync(join(out, 'apps'), { recursive: true });
const write = (name, text) => writeFileSync(join(out, name), text);
write('mark.svg', svg('Sailfold', mark()));
write('mark-dark.svg', svg('Sailfold', mark({ body: INDIGO_LIGHT })));
write('mark-small.svg', smallSvg('Sailfold'));
write('mark-small-dark.svg', smallSvg('Sailfold', INDIGO_LIGHT));
write('mark-mono.svg', svg('Sailfold', mono));
write('sleeping.svg', svg('Sailfold glider asleep', sleeping(), '0 0 104 96'));
write('sleeping-dark.svg', svg('Sailfold glider asleep', sleeping(INDIGO_LIGHT), '0 0 104 96'));
write('face.svg', svg('Sailfold', face(), '0 0 16 16'));
write('face-dark.svg', svg('Sailfold', face(INDIGO_LIGHT), '0 0 16 16'));
write('mark-tiny.svg', svg('Sailfold', tiny(INDIGO), '0 0 16 16'));
write('mark-tiny-dark.svg', svg('Sailfold', tiny(INDIGO_LIGHT), '0 0 16 16'));
write('mark-tiny-mono.svg', svg('Sailfold', tinyMono, '0 0 16 16'));
write('wordmark.svg', word('#161A33'));
write('wordmark-dark.svg', word('#F1F0EA'));
write('lockup.svg', lockup('#161A33', INDIGO));
write('lockup-dark.svg', lockup('#F1F0EA', INDIGO_LIGHT));
write('icon.svg', icon('Sailfold', INDIGO, ''));
// Fail before writing anything wrong: an app color must stand out (3:1, WCAG non-text) from the page behind it.
const luminance = hex => [1, 3, 5].map(i => parseInt(hex.slice(i, i + 2), 16) / 255)
  .map(v => v <= .04045 ? v / 12.92 : ((v + .055) / 1.055) ** 2.4)
  .reduce((sum, v, i) => sum + v * [.2126, .7152, .0722][i], 0);
const contrast = (a, b) => { const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x); return (hi + .05) / (lo + .05); };

for (const [key, [title, color, onDark, symbol]] of Object.entries(apps)) {
  for (const [value, page] of [[color, PAPER], [onDark, '#0F1022']]) {
    if (contrast(value, page) < 3) throw new Error(`App "${key}": ${value} is only ${contrast(value, page).toFixed(2)}:1 against ${page}; it needs 3:1. Pick a ${page === PAPER ? 'darker' : 'lighter'} color in the apps list.`);
  }
  write(`apps/${key}.svg`, icon(title, color, symbol));
  write(`apps/${key}-small.svg`, smallSvg(title, color, symbol));
  write(`apps/${key}-lockup.svg`, appLockup(title, face(color), '#161A33'));
  write(`apps/${key}-lockup-dark.svg`, appLockup(title, face(onDark), '#F1F0EA'));
  write(`apps/${key}-face.svg`, svg(title, face(color), '0 0 16 16'));
  write(`apps/${key}-face-dark.svg`, svg(title, face(onDark), '0 0 16 16'));
  write(`apps/${key}-tiny.svg`, svg(title, tinyMono.replaceAll('currentColor', color), '0 0 16 16'));
  write(`apps/${key}-tiny-dark.svg`, svg(title, tinyMono.replaceAll('currentColor', onDark), '0 0 16 16'));
}
