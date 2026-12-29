# Sailfold web design system

**Status:** Approved by the owner on 2026-12-29 from clickable prototypes and built under [Issue #124](https://github.com/jakehayes12798/sailfold/issues/124). The launcher ([Issue #279](https://github.com/jakehayes12798/sailfold/issues/279)) is not built.

This document says how web screens look and behave. The [brand guide](../brand/sailfold/STYLE-GUIDE.md) covers the mark, voice and face rule. Why each choice was made is in the [decision log](web-design-system-log.md).

## Principles

- Playful, but not toy-like. Play comes from shape, the sail curve and pet photos. Data stays calm.
- What needs you is impossible to miss, wherever you are in a list.
- The same thing looks and works the same on every screen.
- Every screen says whose records it shows and how fresh they are.

## Color

[`tokens.json`](../brand/sailfold/tokens.json) is the source. The design keeps its roles and changes these values:

| Role | Light | Dark |
|---|---|---|
| `canvas` | `#EEEFF8` | `#0C0D1D` |
| `surface` | `#FFFFFF` | `#181A33` |
| `sunk` | `#E2E4F2` | `#22254A` |
| `line` | `#D5D8EC` | `#2F325A` |

- `accent` is the only action color.
- `attention` means due today or overdue, always with words. `danger` means an error or a destructive action.
- `line` is decoration. Edges that identify a control use `control`.
- The colors are shared with mobile, so a change to them changes both apps.

## Type

Bricolage Grotesque for headings and key figures, Instrument Sans for everything else.

| Use | Size | Weight |
|---|---|---|
| Page title | 40 (30 on phones) | 700 |
| Big figure | 28 | 500 |
| Panel title | 21 | 500 |
| Item title | 17 | 500 |
| Body | 15 | 400 |
| Detail | 13 | 400 |
| Label and chip | 12 | 600 |

Nothing is smaller than 12. Money, dates and measurements use tabular figures. Screens show dates as words ("Due Tuesday, January 5"), never `2027-01-05`; the database explorer is the exception and shows stored values.

## Icons

Lucide, outline only, 1.7 stroke. Size 16 in text, 20 in buttons and lists, 24 in navigation. One icon per idea on every screen: Home `House`, Lenses `LayoutGrid`, Ask `MessageCircle`, Activity `Activity`, Household `Users`, Health `HeartPulse`, Finance `Wallet`, Pets `PawPrint`, needs you `CircleAlert`, due today `Clock`, coming up `Calendar`, done `Check`.

## Space, shape, depth and motion

| Scale | Values |
|---|---|
| Spacing | 4, 8, 12, 16, 24, 32, 48 |
| Radius: fields, rows | 14 |
| Radius: panels, pickers | 22 |
| Radius: sail header | 28 |
| Radius: subject and launcher cards | 28, with 8 on the bottom left (the sail corner) |
| Radius: buttons, chips | full |
| Panel shadow | `0 2px 10px #161A330F` |
| Hover shadow | `0 6px 20px #161A3326` |
| Picker and dialog shadow | `0 16px 48px #161A3350` |
| Press | 120 ms |
| Color change | 200 ms |
| Card lift | 250 ms, `cubic-bezier(.3,1.7,.5,1)` |

Dark mode relies on surface and edge, since shadows barely show. All motion stops under reduced motion. Health and money figures never bounce.

## Layout

| Width | Layout |
|---|---|
| Up to 600 px | One column, navigation in a bottom bar, tables become labeled blocks |
| 601 to 960 px | One column of panels, navigation shows icons with accessible names |
| Wider | Top bar, two columns where they help, content at most 1088 px wide |

Every screen uses the same width and alignment.

## Components

- **Sail header:** the `feature` surface with a curved sail edge at the bottom. It holds the page title, one line saying whose records these are, and what needs you. Buttons on it keep the brand rule for the feature surface.
- **Panel:** `surface`, radius 22, a title and at most one action beside it.
- **Buttons:** primary (filled `accent`), secondary (`control` edge), quiet (text only) and destructive (`danger`). Each has hover, visible keyboard focus, pressed, disabled (sunk fill and dashed edge, not only faded) and working (spinner and words) states. Targets are at least 44 px high.
- **Fields:** one style everywhere. A visible label, and an error under the field that says what to enter.
- **Popovers** (Services, account, "+N more"): Escape closes one and returns to its button. It also closes when the keyboard leaves it, so it never covers what has focus.
- **Chips:** words, with an icon when they report a state.
- **Confirmation:** a destructive action states its exact effect and what cannot be undone. Stopping a Health share keeps the existing approve or deny step.
- **Loading:** skeleton lines and words. **Empty:** the sleeping glider only when nothing needs doing, never when data failed to load or was never connected. **Failed:** no glider; say what failed, why and what to do.

## Choosing a pet or person

For any Lens about one subject at a time:

- The Lens opens on an overview: what needs you across everyone, then a card for each subject.
- A subject's page has a back link and a row of small faces to switch between them. The one shown is marked.
- Up to 7 are all shown. Past 7, the first six show with a "+N more" button that opens the full list. The current subject is always in the row, and the button is flagged when someone hidden needs you.
- A face is the profile photo, or the initial when there is none. The prototype's animal drawings were placeholders.

## Urgency

Order: most overdue first, then due today, then due in the next 30 days by date, then everyone else by name. Ties go by name. The order is set when the page opens, so nothing moves while you work.

| Level | Corner of the card | Card edge | Words |
|---|---|---|---|
| Coming up, within 30 days | Small `accent-soft` sail, calendar | None | "Due January 11" |
| Due today | Larger `attention-soft` sail, clock | Dashed `attention` | "Due today" |
| Overdue | Largest `attention` sail, exclamation mark | Thick solid `attention` | "Overdue by 3 days" |

Size, icon, edge and words differ, so color is never the only sign. The sail header lists at most three items that need you, then "and N more". Marking one done offers Undo only if the tool behind it can undo.

Pet care reminders exist only for vaccines and medications (`get_upcoming_due`, `complete_pet_care_reminder`). Do not show other kinds of care until they are recorded with due dates, and do not show Mark done to a member who cannot write.

## Screens

| Screen | Design |
|---|---|
| Home | Sail header with what needs you, then coming up and your accounts |
| Lenses | A card per Lens with its state, then the setup actions (bank, patient portal, credit report) |
| Pets | Overview and subject pages as above, with care, weight, visits and documents |
| Health | Person switcher, records list with a filter, coming up, sharing, connections |
| Finance | Account count and the age of the oldest balance in the header, then accounts, connections, imports. No total: card and loan balances are debts, so a sum would mislead |
| Database explorer | Table list and rows side by side; on phones one at a time. Says it is read only and logged. Dense in text, spacing and table cells; its buttons, loading, failure and retry are the shared ones |
| Launcher (`/`) | A card for Sailfold and each connected service ([Issue #279](https://github.com/jakehayes12798/sailfold/issues/279)) |

Ask, Activity, Household, Services, Recordings and the signed-out page were not prototyped. Build them from the same parts and show the owner before merging. Changing the signed-out page's wording needs the owner's approval.

## Mobile

The Android app follows the same colors, type, shape, urgency rules and words ([Issue #293](https://github.com/jakehayes12798/sailfold/issues/293)). The sizes above apply, with the page title at 30. It differs where a phone does:

- Navigation is the bottom tab bar, with Services and Sign out in the top bar. The sail header scrolls with the screen.
- Mark done confirms in a dialog, and "+N more" opens a dialog listing the other pets.
- The Health person switcher is a row of names.
- Loading is shown in words, without skeleton lines.

## Accessibility

WCAG 2.2 AA. Contrast is tested for every allowed color pair in both themes. Keep the skip link, focus moved on navigation, forced-colors support and reflow at 320 px. Check keyboard use and reduced motion in a browser, and a screen reader and a real phone by hand.
