# Web design system: decision log (Issue #124)

Why the [web design system](web-design-system.md) is the way it is. The owner decides; the agent researches and recommends. Prototypes were throwaway and are not in the repository.

## Decided (2026-12-29)

| Decision | Why |
|---|---|
| Keep the Sailfold brand (mark, indigo, fonts, face rule) | Distinct and sound |
| Home was the quality bar; bring every screen up to it | Strongest screen at the start |
| Design first for one household that runs it itself; do not rule out hosting it later | Owner's priority |
| Personality: a mix of calm and playful, "playful, but not toy-like" | Owner |
| Direction: Glide (sail-shaped header), revised | Most distinctive and shapely |
| Lavender page background instead of warm off-white | White cards and the navy sail stand out; it is what was approved |
| Overview of every subject, then one subject with a switcher and "+N more" | Urgent items were easy to miss and many pets meant scrolling |
| Order by urgency, three sail-corner markers | Owner feedback; shapes and words, not only color |
| `/` as a launcher and `/dashboard` as Sailfold's home, tracked in #279 | One front door for the household's apps |

## Rejected

| Option | Why |
|---|---|
| Harbor: today's Home style everywhere | Liked least; not playful enough |
| Patchwork: tiles with a color per Lens | Liked, but closest to toy-like and changes the brand's color rule. Its friendly cards were kept |
| Glide with a pet list beside the page | Scrolled past every pet on a phone |
| One fixed pet order | Did not surface what was due |

## Working rule

Treat the owner's suggested fixes as descriptions of the problem; the designer proposes the solution.

## Audit at the start

No type, spacing, elevation or motion scales; inputs styled five ways; page width and alignment differed between screens; the database explorer was nearly unstyled; raw ISO dates reached the screen; dark mode followed the system only; the signed-out page's "Most screens are still being built" may be stale; CSS tokens still use the `--ge-` prefix.

## Build order

One pull request each, all related to #124:

1. Design document and outdated docs.
2. Color and scale tokens, and the `--ge-` to `--sf-` rename. Check open pull requests that touch web or mobile first.
3. Shared components and states.
4. Navigation and Home.
5. Pets.
6. Lenses, Health, Finance.
7. Ask, Activity, Household, Services, Recordings, signed-out page.
8. Database explorer and visual checks.

Then #279. A mobile Issue for the pet order and markers is still to be proposed.

## Still open

- Where care other than vaccines and medications (for example dental or annual exams) gets a due date.
- Whether the web gets a light, dark or system choice like mobile.
