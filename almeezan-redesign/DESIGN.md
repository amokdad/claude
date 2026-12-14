# Al Meezan redesign: DESIGN.md

Design direction for **almeezan.qa**, the Qatar Legal Portal run by the Ministry of Justice.
Values live in `tokens.css` next to this file. Pages use token names, never raw values.

## Direction

**A reading room, not a news site.** People come to find one law and read it accurately.
So: search first, long Arabic text set generously, calm warm paper surfaces, navy for anything
you can click, maroon only as the State of Qatar signature.

- **Audience:** lawyers, judges, researchers, government staff, the public.
- **Feeling:** authoritative, calm, precise.
- **Kept from the current site:** navy `#0d4261`, steel `#3d6881`, Qatar maroon `#8a1538`,
  the dune neutrals, the Lusail Plus typeface, Bootstrap Icons.
- **Changed:** about 60 ad-hoc colors become 20 with roles; 25 font sizes become 7; 15 radii
  become 3; 8 shadows become 2; two icon sets become one; carousels and the banner hero go.
- **Languages:** Arabic (RTL, default) and English (LTR). Every rule below holds in both.

## Color

Light theme only (see Open decisions). Contrast is against `surface` unless stated.

| Token | Value | Role | Contrast |
|---|---|---|---|
| `--mz-bg` | `#fbfaf7` | Page background | |
| `--mz-surface` | `#ffffff` | Cards, inputs, the reading column | |
| `--mz-surface-sunken` | `#f6f3ec` | Filter panels, table headers, metadata bars | |
| `--mz-surface-tint` | `#eef3f6` | Selected rows, hover on list items, info panels | |
| `--mz-border` | `#dad4c8` | Dividers and card borders (decorative) | |
| `--mz-border-strong` | `#8c8473` | Input and control borders | 3.7 |
| `--mz-text` | `#1f2529` | Body text and headings | 15.5 |
| `--mz-text-muted` | `#566068` | Metadata, captions, placeholders | 6.4 |
| `--mz-primary` | `#0d4261` | Primary buttons, links, header bar, footer | 10.7 |
| `--mz-primary-hover` | `#0a3550` | Hover and pressed for primary | 12.8 |
| `--mz-secondary` | `#3d6881` | Icons, secondary buttons' text, focus ring | 6.0 |
| `--mz-on-primary` | `#ffffff` | Text on navy | 10.7 on navy |
| `--mz-on-primary-muted` | `#cfd9df` | Secondary text on navy (footer links) | 7.4 on navy |
| `--mz-accent` | `#8a1538` | Brand signature: active nav marker, section rule, article numbers | 9.4 |
| `--mz-dune` | `#a3937d` | Decorative hairlines and ornaments only, never text | 3.0 |
| `--mz-success` / `-bg` | `#1f6b33` / `#eaf5ec` | "In force" badge, success messages | 5.9 |
| `--mz-warning` / `-bg` | `#8a5a14` / `#fdf4e3` | "Amended" badge, warnings | 5.4 |
| `--mz-danger` / `-bg` | `#b3261e` / `#fdeceb` | "Repealed" badge, errors, destructive actions | 5.7 |
| `--mz-info` / `-bg` | `#1a5fa8` / `#eaf2fb` | Notices, tips | 5.7 |

Rules:

- Navy means "interactive". Do not color non-clickable text navy.
- Maroon is never a button, a link or an error. At most one or two maroon marks per screen.
- Maroon and danger red are close in hue, so every status carries an icon and a word, never color alone.
- No gradients. The current stylesheet has twelve; flat fills replace them.

## Typography

One family: **Lusail Plus** (Arabic and Latin), already self-hosted. Fallback
`Tahoma, Arial, sans-serif`. Weights: 400 text, 500 labels and buttons, 700 headings.
Drop 300, 600, 800 and 900 so only three font files load.

| Token | Size / line height | Use |
|---|---|---|
| `--mz-text-xs` | 14px / 1.5 | Badges, captions, table metadata |
| `--mz-text-sm` | 16px / 1.6 | UI text, buttons, inputs, cards |
| `--mz-text-md` | 18px / 1.9 | **Legislation body text** and long reading |
| `--mz-text-lg` | 22px / 1.5 | Card titles, article headings |
| `--mz-text-xl` | 28px / 1.4 | Section headings |
| `--mz-text-2xl` | 36px / 1.3 | Page titles |
| `--mz-text-3xl` | 48px / 1.2 | Home page headline only (36px on phones) |

- Nothing below 14px. Arabic needs the taller line heights above; do not tighten them.
- Reading column: max 72 characters (`--mz-measure: 72ch`), start-aligned, never justified.
- No letter-spacing on Arabic. No all-caps for English labels.
- Law numbers, years and dates use `font-variant-numeric: tabular-nums`.

## Spacing and layout

4px base: `4, 8, 12, 16, 24, 32, 48, 64, 96` (`--mz-space-1` to `--mz-space-9`).

- Page container: 1200px max, 24px gutters (16px on phones).
- Space between sections: 64px desktop, 48px phones. Inside cards: 24px.
- Law page: reading column plus a 280px sticky contents sidebar from 992px up; one column below.
- Breakpoints stay Bootstrap's: 576, 768, 992, 1200.
- Logical properties only (`margin-inline-start`, `padding-inline`, `inset-inline-end`).

## Shape and depth

| Token | Value | Use |
|---|---|---|
| `--mz-radius-sm` | 4px | Badges, checkboxes, highlight marks |
| `--mz-radius-md` | 8px | Buttons, inputs, menus |
| `--mz-radius-lg` | 12px | Cards, modals, the search box |
| `--mz-shadow-raised` | `0 1px 3px rgba(13,66,97,.08)` | Sticky header, hovered card |
| `--mz-shadow-overlay` | `0 8px 24px rgba(13,66,97,.14)` | Dropdowns, modals, the highlight toolbar |

Cards are flat with a 1px `border`; shadow appears on hover only. Circles are for avatars only.

## Components

- **Buttons** (44px tall, 16px/500, `radius-md`, 24px inline padding)
  - Primary: navy fill, white text. Hover `primary-hover`.
  - Secondary: white fill, 1px navy border, navy text. Hover `surface-tint`.
  - Quiet: no border, navy text. Hover `surface-tint`.
  - Danger: `danger` fill, white text; only for destructive confirmation.
  - Focus (all controls): 3px `secondary` ring with 2px offset. Disabled: 45% opacity, no hover.
- **Links:** navy, underlined in running text; underline on hover only in nav and cards.
  Visited links in legislation text keep navy (consistency over history).
- **Search box** (the home page's main element): 56px tall, `radius-lg`, 1px `border-strong`,
  scope select at the start, primary "Search" button at the end, advanced-search link beneath.
- **Inputs and selects:** 44px, white, 1px `border-strong`, `radius-md`, label above in 16px/500.
  Error: `danger` border plus message with icon below.
- **Law card:** type and number in `text-muted` 14px, title 22px/700 as the link, one-line
  excerpt, then a row with status badge and Hijri and Gregorian dates. Whole card clickable.
- **Status badge:** 14px/500, `radius-sm`, tinted background with matching text and an icon:
  In force (success), Amended (warning), Repealed (danger), Draft or other (sunken with muted text).
- **Article block:** article number in maroon 16px/700 above the text, body at 18px/1.9,
  hairline `border` between articles, amendment notes in a `surface-sunken` inset.
- **Reader toolbar:** quiet icon buttons (print, share, bookmark, highlight, font size) in one
  sticky row above the reading column; each has a text label or tooltip.
- **Tables:** `surface-sunken` header at 14px/500, 1px row dividers, no zebra stripes, 16px cells,
  horizontal scroll inside the table on phones.
- **Accordion and tabs:** active tab has a 3px maroon bar on the block-end edge; accordion
  chevrons flip with direction.
- **Header:** white bar with the Ministry of Justice logo at the start; navy text nav; language
  switch and sign-in at the end; 3px maroon rule on top of the page. Collapses to a menu
  button below 992px.
- **Footer:** navy, white headings, `on-primary-muted` links, four columns collapsing to an accordion.
- **Empty, loading and error states:** every list and search result defines all three.

## Imagery and icons

- **Icons:** Bootstrap Icons only, outline style, 20px in UI and 24px in feature rows, colored
  `secondary`. Remove Font Awesome. Directional icons mirror in RTL.
- **Photos:** none decorative. No hero carousel, no stock imagery of gavels or scales.
- **Ornament:** one optional thin `dune` geometric band under the header. Nothing else.
- **Logo:** the Ministry of Justice lockup as supplied, never recolored, on white or navy only.

## Open decisions

1. **Dark mode.** The current site has none, so no dark values are defined. Worth adding for long reading?
2. **Numerals in Arabic.** Western (2024) or Arabic-Indic (٢٠٢٤) digits for law numbers and dates.
3. **Header color.** White header (chosen, matches the colored logo) or navy header with a white logo.
4. **Government identity rules.** Confirm these choices against any official State of Qatar or
   Ministry of Justice brand guideline before building.

## Basis

Built from the live site's own stylesheet (`/assets/css/styles.css`, `fonts.css`) and logo.
The rendered pages and competitor sites were **not** viewed, so this direction is not based on
real-site comparisons. All contrast ratios above were calculated, WCAG 2.1 AA.
