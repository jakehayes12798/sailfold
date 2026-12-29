# Branding

| Folder or file | What is in it |
|---|---|
| [sailfold/](sailfold/STYLE-GUIDE.md) | The current brand: colors, type, voice, logo rules and masters |
| [Web design system](../design/web-design-system.md) | How web screens look and behave |

## Copies outside this folder

These have to sit where their app builds from.

| Location | Made from |
|---|---|
| `web/src/brand/`, `web/public/assets/brand/` | `sailfold/`, copied by hand; a test compares `web/src/brand/` |
| `Sailfold.Gateway/Brand/` | `sailfold/`, by [`scripts/build-brand-icons.mjs`](../../scripts/build-brand-icons.mjs) |
| `mobile/assets/*.png`, `mobile/src/brandArt.ts` | `sailfold/`, by [`scripts/build-brand-icons.mjs`](../../scripts/build-brand-icons.mjs) |
