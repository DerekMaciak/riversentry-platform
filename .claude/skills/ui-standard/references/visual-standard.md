# Visual standard

The target look. Both apps use the same names and values. "New" tokens are added in phase 2
(docs/ui-audit.md); until then use the nearest existing token in
`src/RiverSentry.UI.Shared/wwwroot/css/riversentry-shared.css` and never invent a local value.

## Colour

Brand, from the logo:

| Token (new) | Value | Use |
|---|---|---|
| `--brand-bar` | `#0a1f3d` | Top bar, **both themes**. White text and icons; secondary `#c5d3e8` |
| `--brand-blue` | `#0067a5` | Brand fills, charts, map family marks |
| `--brand-light` | `#22b8e6` | Accent line or focus ring **on the dark bar only** (too pale on white) |
| logo red | in the logo file only | **Red means alarm.** Never decoration, links, destructive buttons or charts |

Surfaces and text (replaces the neutral greys; contrast checked for text on bg, surface and surface2):

| Token | Dark | Light |
|---|---|---|
| `--bg` | `#0b1220` | `#f3f6fa` |
| `--surface` | `#121b2c` | `#ffffff` |
| `--surface2` (hover, selected, header rows) | `#1a263b` | `#e8eef6` |
| `--line` (decorative) | `#2a3a55` | `#d3dce8` |
| `--control` (input and button edges) | `#7f8ea8` | `#67768c` |
| `--text` | `#f2f6fc` | `#142033` |
| `--text2` | `#b3c0d4` | `#46546a` |
| `--accent` / `--on-accent` | `#6fd0f2` / `#04121f` | `#0a5aa8` / `#ffffff` |

State colours do not change: `--alarm`, `--alarm-fill`, `--drill`, `--ok`, `--fault`, `--unknown`
and their tints. Green, amber and violet are **states**, never button colours.
Lowest ratios: text 6.3:1 or better; `--control` 3.9:1 (3:1 needed). Re-check when a value changes.

## Type

`system-ui, -apple-system, "Segoe UI", Roboto`. Four levels are enough on one screen.

| Role | Size / line / weight |
|---|---|
| Page title (one `h1`) | 1.5rem / 1.25 / 700; 1.25rem on a phone |
| Section or card title (`h2`) | 1.0625rem / 1.3 / 650 |
| Body | 1rem / 1.45 / 400 |
| Secondary, labels, badges | .875rem / 1.35 |
| Metric number | 1.75rem / 1.1 / 700, `font-variant-numeric: tabular-nums` |

Sentence case everywhere. Nothing under .75rem (rail labels .6875rem are the one approved case).
MAUI: 24 / 17 / 16 / 14; nothing under 12.

## Spacing, radius, elevation, motion

- Spacing steps `--space-1..6` = 4, 8, 12, 16, 24, 32. Card padding 16; between cards 12; between sections 24.
- Radius: `--radius-control` 8, `--radius-card` 12, `--radius-pill` 999.
- Elevation: page is flat. `--shadow-1` `0 1px 2px rgba(10,31,61,.10), 0 1px 3px rgba(10,31,61,.08)`
  for cards (light theme; dark uses a 1px line and no shadow). `--shadow-2` `0 8px 24px rgba(0,0,0,.28)`
  for menus, sheets and dialogs. One dim behind overlays: `rgba(4,10,22,.65)`.
- Motion: 120ms ease-out for hover and press; 200ms for a sheet or drawer. Only opacity, colour,
  shadow and transform. Under `prefers-reduced-motion: reduce` use none. The one thing that turns is the busy ring (`Spinner`). Nothing pulses or blinks,
  alarms included. An alarm appears at once, never after a transition.

## Components

- **Top bar:** `--brand-bar`, 56px, logo directly on it (no plate), white icons, 1px
  `rgba(255,255,255,.12)` bottom line, focus ring `#6fd0f2`. The alarm line sits below it.
- **Nav rail / module pane (owner approved, keep):** rail 80px, pane 232px; selected = rounded tile
  (surface2, radius 10), icon and name in accent, bold, 3px bar at the edge; `Highlight` in forced colours.
  Every other "current item" (menu sheet, search result, list) uses the same treatment.
- **Card:** surface, 1px line, radius 12, shadow-1, padding 16. Head = title left, one action right.
  No cards inside cards: use a divider.
- **Buttons:** 48px high, radius 8, weight 600. *Primary* accent fill, one per view. *Secondary*
  surface with `--control` edge. *Quiet* text in accent. *Destructive* secondary with a 2px `--text`
  edge, warning icon, an explicit verb ("Delete tower") and a confirm dialog. Red fill only to act on
  an alarm ("Stop alarm"). Disabled 55% and say why next to it. Busy: label "Saving…", same width.
- **Form fields:** label above (.875rem 600), 48px, surface, `--control` edge, radius 8; help text
  below in text2; error below with icon and words, `aria-describedby`. One column; two from 700px only
  for short related pairs. Actions at the end, primary first. Never placeholder as label.
- **Tables:** `RsDataGrid`. Header row surface2, .875rem 600; rows at least 48px with 1px dividers,
  hover surface2; numbers right-aligned tabular; no zebra stripes. Below 700px show rows as cards.
- **Tabs:** text in a row, selected = accent, bold, 3px underline; scroll sideways, never wrap.
- **Filter chips:** pill, 48px target, `aria-pressed`; selected = surface2 + 2px accent + bold.
  Show how many filters are on and one "Clear filters".
- **Status badges:** pill with icon **and** word; styles per state in `riversentry-shared.css`
  (drill and disarmed dashed, unknown dotted). Never a bare dot.
- **Empty state:** centred in its card: 32px muted icon, one plain title, one sentence on why,
  at most one button.
- **Loading:** skeleton or "Loading…" text; never a zero or a state word while loading.
