# Sailfold brand style guide

**Status:** Draft. The web and mobile apps follow this guide. Web layout, components and type sizes are in the [web design system](../../design/web-design-system.md).

## Idea

A gliding sugar glider, seen whole, is nearly a rounded square, so the animal is the app icon. The skin it sails on carries what the app does.

## Voice

Plain and warm. Say what happened and what to do next. Never invent urgency, promise safety, or imply that information sent to an AI service stays at home.

## The face rule

The glider's face appears on app icons, the logo, welcome, empty and help screens. It never appears on results, balances, errors, sharing or deletion screens, and never beside a health or money figure as decoration.

## Drawing rules

- The forehead stripe is a short, round-topped marking with fur all round it, in a darker shade of the fur. It never reaches the edge of the head.
- The mouth is one upward curve, separate from the nose.

A **lockup** is a mark and a name arranged together as one fixed unit.

## Files

The SVG files here are written by [`scripts/build-sailfold-brand.mjs`](../../../scripts/build-sailfold-brand.mjs). Edit the script, not the files.

| File | Use |
|---|---|
| `mark.svg`, `mark-dark.svg` | The mark on light and on dark backgrounds |
| `mark-small.svg`, `mark-small-dark.svg`, `apps/*-small.svg` | 24 to 32 px |
| `mark-tiny.svg`, `mark-tiny-dark.svg`, `mark-tiny-mono.svg`, `apps/*-tiny.svg`, `apps/*-tiny-dark.svg` | Under 24 px: the face alone. App versions are one color, the app's own |
| `face.svg`, `face-dark.svg` | The face alone, detailed: avatars, loading screens, stickers |
| `sleeping.svg`, `sleeping-dark.svg` | Quiet empty screens, such as "Nothing needs you today". Not where data failed to load or was never connected |
| `mark-mono.svg` | One color, in `currentColor` |
| `wordmark.svg`, `wordmark-dark.svg` | The drawn lettering; do not reset it in a font |
| `lockup.svg`, `lockup-dark.svg` | Mark and wordmark together |
| `icon.svg` | The Sailfold app icon |
| `apps/` | Watch, Read, Find, Cook and Play |

Keep clear space of a quarter of the mark's width on every side. Do not stretch, rotate, recolor, outline or add shadows. Icons are square; let the platform round them.

## Names

| Thing | What people see | What we call it in code, issues and with AI agents |
|---|---|---|
| The product | Sailfold | `sailfold` |
| A separate app | Watch, Read, Find, Cook, Play | `sf-watch`, `sf-read`, `sf-find`, `sf-cook`, `sf-play` |
| A record area inside Sailfold | Health Lens, Pets Lens, ... | the Lens name |

"The `sf-` apps" means the five together. The prefix never appears on screen.

## App name lockup

For the header, loading screen and sign-in page of an app, use `apps/<name>-lockup.svg` or `-lockup-dark.svg`: the app's detailed face, then its name, lowercase, in the same drawn lettering as the wordmark.

- The lettering is for these lockups only. It is not a font; do not use it for page headings or body text.
- The name takes the text color, never the app color.
- Everywhere else, write the name in sentence case: "Watch", not "watch" or "sf-watch".
- Give the image the app name as its text alternative.

## Adding an app

Everything for a new app is generated; do not draw or edit its files by hand.

1. Pick a name: one plain verb, lowercase a to z. Ask the owner before settling it, and check it does not read like an existing app.
2. In [`scripts/build-sailfold-brand.mjs`](../../../scripts/build-sailfold-brand.mjs), add one line to `apps`: key, name, color, lighter color for dark backgrounds, and belly symbol.
   - Colors must differ clearly from the other apps and reach 3:1 against the light and dark page. The script stops if they do not.
   - The symbol is white, centred on 0,0, about 26 wide and 22 tall, with round 4.6 strokes. Use one object a person would recognize without a label.
3. Run `node scripts/build-sailfold-brand.mjs`. It writes the icon, small icon, 16 px marks, face and name lockups under `apps/`.
4. Look at the results at full size and at their real size, on light and dark, and show the owner before using them.
5. Add the app to the Names table and the color list in this guide.

The glider itself never changes between apps: only the color, the symbol and the name.

## Color

Values are in [`tokens.json`](tokens.json), by role, for light and dark. `Sailfold.Tests` checks the allowed pairs against WCAG 2.2 AA.

- `accent` is the only action color. On the feature surface the primary button is filled with `onFeature` and lettered in `feature`, because `accent` does not stand out there.
- `highlight` (persimmon) is decoration only, in illustrations. Never put it in the logo, use it for text or make it a signal: a lone colored dot reads as an alert or a status light.
- `attention` is for due and overdue items, always with words.
- Never use color as the only indicator of state.

The app colors are for app icons, faces and 16 px marks only: Watch `#3A4A8C`, Read `#6A4C93`, Find `#2F6FAE`, Cook `#557A33`, Play `#A83E6E`.

## "Needs you first" card

This is the mobile Home, and the web Home until [Issue #124](https://github.com/jakehayes12798/sailfold/issues/124) replaces it with the list in the [web design system](../../design/web-design-system.md#urgency).

Home shows at most one feature card above the list: the single most urgent item, never repeated in the list below. It has a state chip with icon and words, a title that says what and when, one line saying where it came from and who can see it, and at most two actions. The states are due ("Needs you first"), overdue ("Overdue by 3 days") and all clear ("Nothing needs you today", with what is next). Never invent urgency to fill it.

## Accessibility and trust

- Meet WCAG 2.2 AA for text, controls, focus indicators and status messages, with a visible keyboard focus ring.
- Make clear whose records a screen shows, and separate what stays at home from what is sent to an AI service or other provider.
- Never claim that data is current when that was not checked, or that nothing exists when a source was never connected.

## Type

- **Headings and key figures:** Bricolage Grotesque, 700 for page titles and 500 elsewhere.
- **Everything else:** Instrument Sans, 400 and 600, with tabular figures for money, dates and measurements.

Both are offered on Google Fonts under the SIL Open Font License. Bundle them with their license files; do not load them from another site in the apps.
