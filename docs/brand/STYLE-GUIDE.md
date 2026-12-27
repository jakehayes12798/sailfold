# GuardianEye Brand & UI Style Guide

Version 2.0. The web and mobile apps have the tokens, fonts and icons. The wordmark files are not redrawn yet.

## 1. Brand foundation

GuardianEye is a private, household-first command center that brings important household information into clear view. It connects life domains, bills, finance, health, pets, vehicles, and home, without turning the household into a surveillance target.

Brand promise: Everything that matters. In one place. With your household in control.

### Brand attributes
- Protective, not paranoid: reassuring security, never threat theatrics.
- Intelligent, not cold: capable technology with human warmth.
- Clear, not clinical: dense information made calm and understandable.
- Private by design: individual identity, consent, and data boundaries are respected.
- Connected, not monolithic: distinct life domains work together while retaining their own boundaries.

### Voice
Use plain language, explain why access is needed, distinguish current facts from plans, and make privacy boundaries visible. Avoid fear-based copy, claims of perfect security, and phrases that imply monitoring people without their knowledge.

Suggested product line: "Your household. In clear view."

## 2. Visual concept

The visual system is called Harbor Paper: deep harbor navy and teal from the original Quiet Guardian brand on warm paper, with a restrained amber for attention. Editorial serif headings and plain sans text make a household's information read like a calm briefing rather than a control panel. The mark is unchanged: an eye with a two-tone rim on a rounded tile, representing attentive stewardship and not watching people.

The interface should feel warm, personal and premium: open pages, generous space, few boxes, one clear thing to do first, and highly legible data.

## 3. Logo system

### Primary mark
Use [core/guardian-eye-mark.svg](core/guardian-eye-mark.svg): a midnight (#172638) rounded tile holding an eye with a two-tone rim (#63D2C5 upper lid, #087F80 lower lid) and an amber (#E7A947) pupil. For dark or colored surfaces where the primary tile would disappear, use guardian-eye-mark-light.svg (#F2F6F8 tile, #087F80 and #12A6A0 rim, amber pupil).

### Mark construction and rules
- The upper and lower lid points are filled into the rim. They lean in opposite directions (the upper notch left, the lower notch right, a 180° rotation) so the mark suggests steady turning without pointing forward or backward, and never reads as a side glance. The inner points, which face the pupil, stay straight and symmetrical.
- Flat solid fills only: no gradients, glow, bevels, metallic effects, outlines around the rim, or sparkle details.
- The two-tone rim comes from a hard horizontal split at the eye's midline; do not blend it.
- Do not add a shield or lock to the mark. Protection comes from the product's behavior and copy, not from a crest.
- The pupil is amber in the primary mark. A #F2F6F8 pupil is a reviewed alternate; it is reserved in case pupil color is later used to signal state, and is not currently used.
- At 16 px the pupil and rim stay legible; do not shrink the pupil below its current proportion.

### Approved lockups
- Primary horizontal: mark left, GuardianEye wordmark right. Use on app headers, documentation covers, and desktop splash screens. The wordmark is set in Newsreader, in one text color. The wordmark SVG files still use the earlier sans lettering until they are redrawn with outlined letterforms.
- Stacked: mark above wordmark. Use on centered onboarding and promotional layouts.
- Symbol only: use for app icons, favicons, compact navigation, and avatars.
- Monochrome: use core/guardian-eye-mark-mono.svg (the eye alone, in currentColor, without the tile) where color reproduction is limited or on busy backgrounds.

### Clear space and sizing
- Maintain clear space equal to at least one-half the mark height on every side.
- Never stretch, skew, rotate, outline, add shadows, or rearrange the symbol.
- Do not place the full-color mark on a visually busy image.
- Recommended minimum symbol size: 20 px in UI; 16 px only for favicons where necessary.
- Recommended wordmark minimum height: 20 px digital and 6 mm in print.
- Prefer the full-color mark on the feature color, canvas or white. Use monochrome on surfaces with insufficient contrast for the full-color version.

### Export sizes
Keep SVG as the master. Export PNG/WebP at 1x, 2x, and 3x as needed.

| Use | Recommended sizes |
|---|---|
| Browser favicon | 16, 32, 48 px |
| PWA / app icon | 72, 96, 128, 144, 152, 192, 256, 384, 512 px |
| Desktop app icon | 256, 512, 1024 px |
| Compact navigation | 20, 24, 32 px |
| Documentation / social | 256, 512, 1024 px |
| Wordmark lockup | SVG; raster exports at 320, 640, 1280 px wide |

For platform-specific icon packages, generate required masks and safe zones from the symbol master; do not bake rounded-square corners into the source mark unless a platform explicitly requires them.

## 4. Color system

Colors are named by role. Use the role, not the hex value, in code.

### Palette
| Role | Light | Dark | Use |
|---|---|---|---|
| Canvas | #F7F4EE | #0F1724 | Page background |
| Surface | #FFFEFB | #172334 | Secondary buttons, fields, dialogs, menus, cards |
| Sunk | #ECE8DF | #0B121D | Wells, neutral chips, skeletons |
| Ink | #131F30 | #F1EEE6 | Primary text |
| Muted | #52606F | #ADBAC8 | Secondary text |
| Line | #DDD7CA | #2A3A4F | Decorative rules and borders |
| Accent | #06696A | #69D3C6 | Primary action, links, current navigation, focus ring |
| On accent | #FFFFFF | #06201F | Text on accent |
| Accent soft | #DFF0ED | #143A41 | Selected rows, avatar tiles |
| Attention | #855012 | #F0BD69 | Due and overdue, date headings |
| Attention soft | #FBEBCF | #3A2E18 | Attention chips |
| Feature | #132238 | #21364F | The "Needs you first" card, toasts, mark tile in product |
| On feature | #F5F2EA | #F1EEE6 | Text on feature |
| On feature muted | #B8C6D2 | #BCCADA | Secondary text on feature |

Mark colors are the same in both themes: rim Teal #087F80 and #63D2C5, pupil Amber #E7A947.

### Semantic colors
Semantic colors communicate state, not decoration. Pair every semantic color with text or an icon; never rely on color alone.

| Meaning | Light | Light soft | Dark | Dark soft |
|---|---|---|---|---|
| Success | #1D6E4B | #DFF0ED | #65C99A | #143A41 |
| Attention (warning) | #855012 | #FBEBCF | #F0BD69 | #3A2E18 |
| Danger | #A63A3A | #FBE9E9 | #F08B88 | #3C2227 |
| Information | #286A9B | #E4EFF7 | #82BCE8 | #17324A |

Danger is for failures and destructive actions. An overdue reminder uses attention plus the word "Overdue".

Form fields and other controls whose border is their only boundary use a control border of #7D8794 (light) or #6F8097 (dark), which meets 3:1.

### Lens identity
Identify a Lens by its icon and name, not by its own color. There are more Lenses than colors that stay distinct, and color already carries action and attention. Chart series colors will be defined with the first charts.

### Color usage
- Accent is the only action color. Amber is for attention and the pupil, never a second action color.
- Use at most one feature card on a page.
- Avoid pure black, pure white page backgrounds, neon green, and saturated red as a brand color.
- Validate text and controls against WCAG 2.2 AA: 4.5:1 for normal text, 3:1 for large text and meaningful UI graphics.

## 5. Typography

### Typefaces
- Headings, dates, key figures and wordmark: Newsreader (variable, with optical sizing), weight 400. Fallback: Georgia, serif.
- Everything else: Inter (variable). Fallback: system sans-serif.
- Code and technical values: system monospace.

Both are under the SIL Open Font License 1.1. Self-host them with their license files; do not load fonts from another site. The mobile app must bundle them before it can use them.

| Token | Desktop | Phone | Face | Use |
|---|---|---|---|---|
| H1 | 40 / 48 px | 28 / 34 px | Newsreader | Greeting or page title |
| Feature title | 30 / 36 px | 25 / 30 px | Newsreader | "Needs you first" card |
| H2 | 23 / 30 px | 23 / 30 px | Newsreader | Section |
| H3 | 18 / 24 px | 18 / 24 px | Newsreader | Item |
| Body | 14 / 22 px | 16 / 24 px for inputs | Inter | Default text |
| Small | 12 / 18 px | 12 / 18 px | Inter | Metadata, provenance |

Use sentence case. Italic Newsreader is for short time headings such as "Also this week". Use tabular numerals for amounts, dates, counts and measurements. Dense tables use Inter only.

## 6. Layout and shape
- Open page: separate content with space and 1 px rules. Do not box every group. Use a bordered surface only where something must read as one object, such as a dialog, menu or field.
- Menu: a top bar on desktop with Home, Lenses, Ask, Activity and Household. On phone widths the same five become a bottom bar.
- Spacing (airy): 4 px base unit. Steps: 4, 8, 12, 16, 20, 24, 32, 40, 48, 64. About 32 px between groups.
- Corners (soft): buttons and chips fully rounded; fields, dialogs and the feature card 14 px; mark tile as drawn.
- Home is a wide reading column with a narrower side column for context; one column on phones.
- Content max width: 1080 px. Data-heavy views may go to 1440 px.
- Shadows only for things that float: dialogs, menus, toasts.

## 7. Components and interaction

### Buttons
- Primary: accent fill, high-contrast text, clear verb. One per view where possible.
- Secondary: surface fill with border.
- Tertiary: text-only for low-emphasis actions.
- Destructive: semantic danger treatment and explicit confirmation for irreversible actions.
- Minimum interactive target: 44 × 44 px where practical.

### "Needs you first" card
- Home shows one feature card above the list: the single most urgent item. It is never repeated in the list below.
- Content: a state chip with icon and words, a Newsreader title that says what and when, one line saying where it came from and who can see it, then at most two actions.
- States: due ("Needs you first"), overdue ("Overdue by 3 days"), and all clear ("Nothing needs you today", with what is next). Never invent urgency to fill it.
- It may carry one faint, one-color eye as a watermark, hidden from screen readers. This is the only decorative use of the eye.
- Completing the item shows a confirmation with Undo where the action can be undone.

### Data surfaces
- Keep title, key value, status, and supporting context visually distinct.
- Use tabular numerals for currency, dates, counts, and measurements.
- Show freshness/provenance for synchronized information: source, last updated, and whether data is live, cached, or historical.
- Empty states should explain what the domain does and how to connect it, never imply data exists when it does not.

### Forms
- Persistent labels; placeholders are examples, not labels.
- Explain why sensitive permissions or credentials are requested.
- Show validation inline and preserve entered data after recoverable errors.
- Distinguish save, sync, revoke, and delete actions.

### Charts
- Use series colors only for identity; use semantic colors for status.
- Label units, date ranges, and source. Avoid 3D charts and decorative gradients.
- Provide a table or text alternative for important values.
- Never imply precision beyond the source data.

### Motion
- Use restrained 120–200 ms transitions for hover, focus, and surface changes.
- Avoid ambient pulsing, scanning beams, radar sweeps, or surveillance-inspired animation.
- Respect reduced-motion preferences. Motion must never be the only way state is communicated.

## 8. Iconography and imagery

Use Lucide line icons (line, not two-tone) at 18 px with a 1.7 px stroke, 20 to 24 px in phone navigation. Icons should be simple, recognizable, and paired with labels when meaning is not universal. Avoid eye icons everywhere; reserve the eye motif for the product identity and the feature card watermark.

Photography should feel candid, warm, and domestic, not stock-photo-perfect. Use real household contexts and consent-aware imagery. Avoid CCTV cameras, facial-recognition overlays, tactical shields, locks covering every screen, and hacker-green code.

## 9. Accessibility and trust
- Meet WCAG 2.2 AA for text, controls, focus indicators, and status communication.
- Provide a visible keyboard focus ring using a 3 px accent outline with 2 px offset.
- Never use color as the only indicator of status or domain.
- Use plain-language explanations for data collection, sharing, retention, and AI access.
- Make account ownership and data-subject scope explicit.
- Distinguish local storage from information sent to a cloud AI or external provider.
- Never claim that home hosting means information sent to an AI service stays exclusively local.
- Do not market the product as unhackable or guarantee safety.

## 10. Product writing

### Voice on screen (conversational)
Home greets the person by name and says plainly how much needs them: "Good morning, Alex. Two things need you this week." When nothing does, say so calmly. Counts must match what is shown, and must not claim more than the connected sources know. Errors, permissions, sharing and deletion stay plain and exact.

| Prefer | Avoid |
|---|---|
| “Last synced 12 minutes ago” | “Everything is up to date” when not verified |
| “Connect your health provider” | “Give us access to all your data” |
| “Shared with two household members” | “Everyone can see this” |
| “This request sends selected details to your AI assistant” | “Your data never leaves home” |
| “No bills have been connected yet” | “You have no bills” |

## 11. Design tokens

CSS custom properties for the web app:

    :root {
      color-scheme: light;
      --ge-canvas: #F7F4EE;
      --ge-surface: #FFFEFB;
      --ge-sunk: #ECE8DF;
      --ge-ink: #131F30;
      --ge-muted: #52606F;
      --ge-line: #DDD7CA;
      --ge-control: #7D8794;
      --ge-accent: #06696A;
      --ge-on-accent: #FFFFFF;
      --ge-accent-soft: #DFF0ED;
      --ge-attention: #855012;
      --ge-attention-soft: #FBEBCF;
      --ge-success: #1D6E4B;
      --ge-danger: #A63A3A;
      --ge-danger-soft: #FBE9E9;
      --ge-info: #286A9B;
      --ge-info-soft: #E4EFF7;
      --ge-feature: #132238;
      --ge-on-feature: #F5F2EA;
      --ge-on-feature-muted: #B8C6D2;
      --ge-radius-control: 999px;
      --ge-radius-surface: 14px;
      --ge-space-unit: 4px;
      --ge-font-display: Newsreader, Georgia, serif;
      --ge-font-sans: Inter, ui-sans-serif, system-ui, sans-serif;
    }

    [data-theme='dark'] {
      color-scheme: dark;
      --ge-canvas: #0F1724;
      --ge-surface: #172334;
      --ge-sunk: #0B121D;
      --ge-ink: #F1EEE6;
      --ge-muted: #ADBAC8;
      --ge-line: #2A3A4F;
      --ge-control: #6F8097;
      --ge-accent: #69D3C6;
      --ge-on-accent: #06201F;
      --ge-accent-soft: #143A41;
      --ge-attention: #F0BD69;
      --ge-attention-soft: #3A2E18;
      --ge-success: #65C99A;
      --ge-danger: #F08B88;
      --ge-danger-soft: #3C2227;
      --ge-info: #82BCE8;
      --ge-info-soft: #17324A;
      --ge-feature: #21364F;
      --ge-on-feature: #F1EEE6;
      --ge-on-feature-muted: #BCCADA;
    }

The mobile app draws with [the shared tokens](../../packages/shared/src/tokens.ts) and the web app with the CSS above. Tests keep both equal to this section.

Design principle: GuardianEye should feel like a steady hand on the household's shoulder, not an eye watching over its shoulder.
