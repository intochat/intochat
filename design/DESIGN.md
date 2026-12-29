# IntoChat OS design language

The one design language reference for IntoChat. Written 2026-10-26 from the OS prototype as built (`apps/os`, `apps/cards`, `packages/ui`), after round 7 plus the round 8 work in progress.

## 0. How to use this file

- **Scope.** Everything IntoChat shows on a screen: the OS shell, Ino, inline cards, every app window, sheets, the signed-out share page, and any future product surface. The marketing site and emails follow it too when they are next redesigned.
- **Three files, three jobs.**
  - `DESIGN.md` (this file): how things look and feel. Tokens, type, layout, components, states.
  - `SPEC.md`: what things do. Behaviour, flows, shortcuts, demo data. Where SPEC describes looks (§3 Look, card details), this file is the full version.
  - `Cowork/30 Projects/IntoChat/voice-profile.md`: how IntoChat writes. §16 here covers only UI copy mechanics.
- **Code is the implementation, this file is the rule.** Tokens live in `packages/ui/lib/src/tokens.dart`. If code and this file disagree, fix one of them in the same commit. A new value goes into tokens first, then here, then into a widget.
- **Changes.** Same rule as SPEC: change this file only on Jeff's decision, in the same commit as the code change.
- **Superseded.** Earlier IntoChat design references no longer apply where they differ: the website design system v2 readme (Schibsted Grotesk + JetBrains Mono), the 2026-10-17 Figma Make tokens file, and §9 of `design-brief.md`. Copies sit in `Cowork/30 Projects/IntoChat/99 Archive/`.
- **Section 20** lists the places where the prototype currently breaks these rules. They are the clean-up backlog; never copy them as patterns.

## 1. Principles

1. **Function first, looks second** (Jeff, 2026-10-20, hard rule). IntoChat is a work tool. Every control says what it does before it is clicked. Nothing unlabelled, nothing decorative, no rows that mix different kinds of things. When unsure, leave it out and ask Jeff.
2. **A real operating system, quietly.** It's a desktop with a bar, Dock, windows and a palette. People already know how that works, so it behaves like macOS where it can and invents only where IntoChat is new (Ino, inline cards, connections).
3. **Warm and precise.** Warm paper and warm ink, one blue for action. No gradients, no purple, no photo wallpaper, no texture.
4. **High contrast, firm edges.** Visible borders, firm secondary buttons, a strong focused window. Never flatten the UI into low-contrast grey on grey.
5. **One accent, used for action and selection only.** Blue means "you can act here" or "this is selected". Status uses the green, amber and red tokens, always paired with an icon.
6. **Icons, never colour dots, for status.** A raised hand means needs you. A spinning loader means working. A check means done. Colour backs up the icon and never carries the meaning on its own.
7. **Chat never asks you to fill in a form.** Ino pre-fills. You correct values in place inside a card and approve.
8. **Every state is designed.** Pending, working, saved, done, rejected, empty, error, loading, disabled, off. In light and dark. With long content.
9. **Plain words.** Main screens use everyday language. Technical wording only in AI models and API keys.
10. **One font family.** Inter everywhere, Inter Display for big headings. No monospace anywhere. Numbers use tabular figures.
11. **Keyboard first in Ino** (Jeff, 2026-10-27, hard rule). Every widget in Ino works without a mouse: reachable, answerable and correctable from the keyboard. A card that waits for your answer takes the composer's place like a console prompt, with numbered answers and "Chat about this" always last (§14.8). A new widget isn't done until it works this way.

## 2. Colour

All colours come from `IcColors` (`IcTheme.of(context)`). Two palettes, `light` and `dark`, picked by Settings › General › Appearance (Light / Dark / Auto). Dark is warm brown-black, never neutral grey or blue-black.

### 2.1 Surfaces

| Token | Light | Dark | Use |
|---|---|---|---|
| `surfacePage` | `#FBFAF7` | `#17140F` | Window content background, conversation, Settings content, Files content, share page |
| `surfaceSunk` | `#F2EFE9` | `#110F0B` | Recessed areas: sidebars, table header bands, tracks, skeletons, key caps, glyph wells |
| `surfaceCard` | `#FFFFFF` | `#2A251E` | Raised surfaces: windows, cards, panels, inputs, sheets, toolbars, active rows |
| `surfaceInk` | `#17140F` | `#110F0B` | Inverted surfaces: tooltips and toasts (light mode), avatars, call pill, secure window band, scrim base |
| `bubbleMine` | `#17140F` | `#FBFAF7` | User's own message bubble (`surfaceInk` in light, warm paper in dark) |

### 2.2 Text

| Token | Light | Dark | Use |
|---|---|---|---|
| `textStrong` | `#17140F` | `#FBFAF7` | Titles, labels, values, active items |
| `textBody` | `#2A251E` | `#F0ECE4` | Reading text, row text at rest |
| `textMuted` | `#7C7264` | `#9C9182` | Help lines, meta, group labels, icons at rest |
| `textSubtle` | `#9C9182` | `#7C7264` | Placeholders, hints, disabled-looking text, separators |
| `onInk` | `#FBFAF7` | `#FBFAF7` | Text and icons on `surfaceInk` (avatars, tooltips, toasts, call pill, secure window band) |
| `onBubbleMine` | `#FBFAF7` | `#17140F` | Text inside the user's own message bubble (`bubbleMine`) |

Rule: never put readable copy in `textSubtle` when it has to be read to act. Use it for placeholders, counts and decorative separators.

### 2.3 Borders

| Token | Light | Dark | Use |
|---|---|---|---|
| `borderHairline` | `#E4DFD5` | `#423B31` | Structure: row separators, panel and card edges, dividers, title bar bottom |
| `borderInput` | `#C2B9AB` | `#5E554A` | Interactive edges: inputs, secondary buttons, select boxes, focused window frame, empty-state outlines |
| `borderStrong` | `#17140F` | `#F0ECE4` | Emphasis: switch thumb when off, hovered service tiles |

### 2.4 Accent

| Token | Light | Dark | Use |
|---|---|---|---|
| `accent` | `#1F5EFF` | `#4B7DFF` | Primary buttons, links, selected nav rows, focus border, edited values, chart main series, needs-you icon |
| `accentHover` | `#1541C7` | `#1F5EFF` | Primary button hover, hovered chart column |
| `accentTint` | `#E7EEFF` | `#4B7DFF` at 16% | Selected but not primary: palette launcher, active icon buttons, drop targets, flash, banners, chip backgrounds, picked rows |
| `onAccent` | `#FFFFFF` | `#FFFFFF` | Text and icons on `accent` |
| `ring` | `#1F5EFF` at 35% | `#4B7DFF` at 45% | Focus ring around inputs and edit fields |

### 2.5 Status

Each status has a foreground and a background. Always pair the colour with its icon.

| Status | Foreground light / dark | Background light / dark | Icon | Words |
|---|---|---|---|---|
| Done, connected, saved | `done` `#12A150` / `#8FE0AF` | `doneBg` `#E1F6EA` / `#12A150` at 16% | `check`, `circleCheck` | Done, Saved, Installed, Connected |
| Working, warning, still trying | `working` `#E8A317` / `#F6D28A` | `workingBg` `#FCF1DA` / `#E8A317` at 16% | `loaderCircle` spinning, `WorkingPulse` | Working, Saving, Syncing |
| Error, failed, destructive | `error` `#E0402F` / `#F3A99F` | `errorBg` `#FCE7E3` / `#E0402F` at 16% | `triangleAlert`, `x` | Not saved, Failed |
| Idle | `idle` `#9C9182` / `#7C7264` | none | none | Off, Waiting |
| Needs you | `accent` | `accentTint` | `hand` (raised hand) | Needs you, Needs your response, Needs your approval |

"Needs you" uses the accent because it asks for action.

### 2.6 OS layer and data colours

| Token | Light | Dark | Use |
|---|---|---|---|
| `chrome` | `#FFFFFF` at 90% | `#2A251E` at 90% | Bar, palette, popovers, menus, window switcher (always over a background blur) |
| `chromeBorder` | `#E4DFD5` | `#423B31` | Edge of chrome surfaces |
| `titleBarFocused` | `#F2EFE9` | `#332D25` | Title bar of the focused window |
| `titleBarBlurred` | `#FBFAF7` | `#2A251E` | Title bar of windows behind |
| `chartContext` | `#9C9182` | `#9C9182` | The comparison series in a chart (last year), 3:1 on the card in both modes |

### 2.7 Desktop tones

Settings › Desktop & Dock › Background. Plain fills only.

| Tone | Light | Dark |
|---|---|---|
| Cream (default) | `#F2EFE9` | `#1D1914` |
| Sand | `#E6DFD2` | `#231E17` |
| Ink | `#2A251E` | `#0D0B08` |
| Peat | `#3B3228` | `#17120E` |

Anything drawn straight on the desktop (the first-visit hint) must read on all four tones in both modes.

### 2.8 Overlay fills (hover, selected, pressed)

These sit on top of any surface, so they are ink at low alpha in light mode and paper at low alpha in dark mode. They should be tokens (see §20); until then use exactly these values:

| Role | Light | Dark | Used by |
|---|---|---|---|
| Hover | `#17140F` at 4% (`0x0A17140F`) | `#FBFAF7` at 8% (`0x14FBFAF7`) | `hoverFill()`: session rows, Files rows, crumbs, popover rows, text buttons |
| Bar hover | `#17140F` at 6% | `#FBFAF7` at 10% | Bar buttons |
| Selected or icon hover | `#17140F` at 7% | `#FBFAF7` at 12% | Palette selected row, `IcIconBtn` hover |

Two other hover styles are allowed, for specific surfaces:
- **Swap to `surfaceSunk`**: clickable rows inside an `IcPanel` on `surfaceCard` (Connections, Apps, Team, Memory), `IcSelectBox`, Model pill.
- **Swap to `surfaceCard`**: rows and tiles on a `surfaceSunk` sidebar (Favourites tiles), History rows on `surfacePage`.

### 2.9 Colour rules

- No colours outside `tokens.dart`. Brand tiles for third-party apps are the only exception (their real logo).
- No gradients except the composer's fade from transparent `surfacePage` to solid, which lets messages scroll under it.
- No purple, no second accent, no decorative colour.
- Text on `accent` is always `onAccent`. Never put `accent` text on `accentTint` for long copy, only for chips and short labels.
- Dark mode has its own values: `surfaceCard` is lighter than `surfacePage`, and the accent is lifted to `#4B7DFF` so it holds contrast.
- Translucent colours (alpha) are for chrome, overlays and status backgrounds in dark mode only.

## 3. Typography

### 3.1 Families

- **Inter** (`IcType.text`): weights 400, 500, 600, 700. Everything that isn't a big heading.
- **Inter Display** (`IcType.heading`): weights 600, 700, 800. Headings 17px and up. Tracking −0.4, line height 1.15.
- **Schibsted Grotesk** appears only inside the IntoChat wordmark artwork. Never as UI text.
- **No monospace**, not even for keys, codes, versions or IDs. Use Inter with tabular figures.
- `IcType.text` gives −0.2 tracking at 20px and up, 0 below.
- Tabular figures (`tnum: true`) for every number that can change or sits in a column: clock, counts, amounts, dates in tables, versions, token counts, badges, codes.

### 3.2 Scale

The roles below are the scale. Use the named size for the role; don't invent new sizes.

| Role | Style | Where |
|---|---|---|
| Display number | heading 40 / 800, tabular | Billing balance |
| Page title | heading 30 / 800 | `SectionHeader` in Settings, Profile name |
| Hero title | heading 28 / 800 | Ino empty state "What do you need?", History title, share page app name (24 / 800 for "link gone") |
| Secure window title | heading 22 / 800 | Secure window |
| Sheet title | heading 20 / 700 | `SheetFrame` |
| Popover title | heading 17 / 700 | Clock popover month, Save-to picker |
| Input large | text 18 / 400 | Palette field |
| Card title (approval) | text 16 / 600, height 1.4 | Approval card |
| Card title | text 15 / 600 | Every other card title, conversation header, Settings row label, Connections row name |
| Record name | text 17 / 700, height 1.3 | Record card |
| Body | text 14 / 400, height 1.5 (Ino replies 1.6) | Messages, sheet body, help paragraphs, empty-state lines |
| Row label | text 14 / 500 | Settings nav, palette row, History row |
| Row label compact | text 13 / 500 | Session rows, menu rows, popover rows, Files sidebar, buttons are 13 / 600 |
| Help line | text 13.5 / 400, `textMuted` | `SettingRow` help |
| Input text | text 13.5, tabular (500 in `IcSelectBox` and file names) | `IcInputBox`, `IcSelectBox`, file list names |
| Secondary | text 13 / 400, `textMuted` | Meta lines, details, footnotes, kind labels |
| Caption | text 12.5 / 400, `textMuted` | Source lines on tables and charts, chip names, hints next to group labels |
| Label small | text 12 / 600 | Card source line, section labels in sidebars and popovers, tags, chips, tooltips (12 / 500) |
| Group label | text 11.5 / 700, UPPERCASE, tracking 0.6, `textMuted` | `GroupLabel`, Apps window sections, chart and table axis labels (11.5 / 400) |
| Micro | text 11 / 700 | Notification badge, card object label (UPPERCASE) |

Allowed sizes are exactly those above plus heading 26 for `#` headings in Quick view documents: 40, 30, 28, 26, 24, 22, 20, 18, 17, 16, 15, 14.5 (memory text and document body only), 14, 13.5, 13, 12.5, 12, 11.5, 11. Anything else is a bug.

### 3.3 Type rules

- Sentence case everywhere: titles, buttons, menu items, group headers in the palette ("Top hit", "Sessions").
- UPPERCASE only for group labels (11.5 / 700, tracking 0.6) and card object labels (11 / 700). Never for headings or buttons.
- One line where possible; titles ellipsize after 1 line in rows and 2 lines in cards and tiles.
- Weight carries hierarchy before size does: in a row, the label is 500 or 600, the meta is 400 muted.
- Line heights: headings 1.15, card titles 1.3 to 1.4, body 1.45 to 1.6.
- No italics. No underlines except links that sit inside running text.

## 4. Spacing and layout

### 4.1 Spacing values

There is no spacing token yet; the prototype uses this set. Stick to it.

`2 · 4 · 6 · 8 · 10 · 12 · 14 · 16 · 18 · 20 · 24 · 28 · 32 · 40 · 48 · 56`

- **2 to 6**: inside a control (icon to text 5 or 6, chip padding 3 vertical, line to line 2 to 4).
- **8 to 12**: between related items (buttons 8 apart, icon to label 8 to 12, card section gap 12).
- **14 to 18**: inside cards and rows (card padding 18, row padding 14, SettingRow 18 vertical).
- **24 to 28**: between blocks (sheet padding 24, between messages 28, group label top 28, section header bottom 28).
- **32 to 56**: page margins (Settings content 32 or 56, Profile 32 or 56, share page 48 vertical).

### 4.2 Fixed dimensions

| Thing | Size |
|---|---|
| Bar | 48 high, full width, bottom |
| Bar / Tray button | 36 high (16px icon, 12.5px semibold label) |
| Dock slot | 40 × 40 (26px app icon, 28px folder badge) |
| Window title bar | 38 high |
| Window minimum | 640 × 420 |
| Toolbar (Files) and conversation header | 52 high |
| Quick view header | 48 high |
| Share page top bar | 56 high |
| Files status bar | 28 high |
| Button | 36 high (small 30, share page 40) |
| Input, select | 36 high |
| Composer controls (attach, model pill, send) | 38 |
| Icon button | 28 box, 16 icon (24 box, 14 icon when small) |
| Switch | 36 × 20, thumb 14 |
| Tag | 22 high |
| File chip | 28 high |
| Menu row | 32 high |
| Session row, Files list row | 32 high |
| Settings nav row | 34 high (44 with a second line) |
| Files sidebar row | 28 high (40 with a second line) |
| Table row | 44 (header 38, footer 48) |
| History row | 52 |

### 4.3 Widths

| Thing | Width |
|---|---|
| Ino sidebar | 264 (hides below 720 window width) |
| Settings sidebar | 248 |
| Files sidebar | 216 |
| Conversation column | max 760 |
| Ino reply text | max 680 |
| User bubble | max 78% of the column |
| Ino empty state | max 620 |
| Settings content | max 860, left aligned |
| Profile content | max 760, centred |
| Share page column | 480 |
| Card default | max 560 (Record card 520) |
| Error line | max 560 |
| Sheet | 520 default; 460 confirm; 480 to 580 for specific sheets |
| Palette | screen width − 48, clamped 320 to 720, top at 14% of screen height |
| Popovers | clock 300, tokens and running 320, notifications 360, Dock menu 240 |
| Context menu | 228 (model menu 340) |
| Palette actions list | 260 |

### 4.4 Screen sizes

- Designed at 1440 × 900, checked at 1280 × 800 and 1920 × 1080.
- At least 1024 × 640: full desktop.
- Below 1024 wide or 640 tall: focus mode. One window at a time, zoomed, radius 0, no border, no shadow. Unpinned open apps collapse behind "…" in the Dock.
- Below 480 wide: one centred line on `surfacePage`, 15 / 500 `textBody`: "Make this window wider to use IntoChat OS."

## 5. Radius

| Token | Value | Use |
|---|---|---|
| `xs` | 6 | Tags, tooltips, menu rows, Files rows and crumbs, key caps, palette glyph wells, skeleton bars, small badges |
| `sm` | 8 | Session rows, Settings nav rows, icon buttons, segments, file chips, chart tooltip, drag chips |
| `button` | 10 | Buttons, inputs, select boxes, palette rows, toast, menus, model pill, option rows, inner tables in cards, Favourites tiles, banners inside cards |
| `input` | 12 | Large search fields (History), card result lines |
| `card` | 14 | Windows, cards, panels, error lines, popovers, suggestions, Apps window tiles, grid tiles, banners, live preview |
| `bubble` | 18 | Message bubbles and typing indicator, with the corner nearest the speaker at 6 |
| `panel` | 20 | Palette, sheets, composer, window switcher |
| `pill` | 999 | Status chips, badges, switch track, progress bars |

- App tiles: 22% of the tile size, at any size.
- Chart columns: 4 on the top corners, square at the baseline.
- Inner corners: when something sits flush inside a rounded container, its radius is the container's minus the border (for example a card table header at `button − 1`).
- Zoomed and focus-mode windows have radius 0.

## 6. Elevation and materials

### 6.1 Shadows

Warm ink shadows in light mode (two layers), black in dark mode (one layer).

| Token | Light | Dark | Use |
|---|---|---|---|
| `sm` | 0/1/3 at 7% + 0/1/2 at 4% | 0/1/3 at 35% | Cards, active session row, active Favourite, segments, tooltips, chart tooltip, badges, PDF thumbnails |
| `md` | 0/4/12 at 8% + 0/1/3 at 5% | 0/4/12 at 40% | Quick view page |
| `lg` | 0/12/32 at 10% + 0/4/10 at 5% | 0/12/32 at 45% | Windows behind the focused one, composer, toast, drag chips, lifted drag rows |
| `xl` | 0/24/60 at 14% + 0/8/20 at 6% | 0/24/60 at 55% | Focused window, chrome panels (palette, popovers, menus), sheets |

Format: x/y/blur at opacity.

- `IcPanel` in Settings has no shadow, only a hairline. Cards in the chat stream have `sm`.
- Coloured shadows are never used. The only glow is the focus `ring`.

### 6.2 Chrome (translucent surfaces)

- `IcAcrylicBox.chrome` is the one material for floating UI: fill `chrome`, 1px `chromeBorder`, background blur 30, shadow `xl`, radius `card` by default (`button` for menus, `panel` for the palette and switcher).
- The bar uses the same fill with blur 16 and a top `chromeBorder` line.
- Nothing else is translucent.

### 6.3 Scrim

Behind sheets: `surfaceInk` at 28% (light) or 50% (dark). Clicking the scrim or pressing Esc closes the sheet. Sheets inside a window cover only that window.

### 6.4 Layer order

Desktop, windows (behind ones `lg`, focused `xl`), bar, sheets with scrim, popovers and menus, palette, tooltips, toast.

## 7. Motion

| Token | Value | Use |
|---|---|---|
| `IcMotion.fast` | 120 ms | Hover fills, pressed, switch, Dock icon scale, icon button, flash in |
| `IcMotion.base` | 220 ms | Segments, zoom, toast fade, selection moves, list row state |
| `IcMotion.slow` | 340 ms | Scroll to a row (Anchor), progress bar fill |
| `IcMotion.ease` | cubic (0.2, 0.8, 0.2, 1) | Every eased transition |

Loops and holds (to become tokens, §20):

- Spinner: one turn every 900 ms.
- Working pulse in the bar: 1400 ms, ring scales 1 to 2.4 while fading out.
- Skeleton: opacity pulse over 1100 ms.
- Typing dots: 1000 ms loop, 2.5px bounce.
- Flash after jumping to a row: fade in 120 ms, hold 1400 ms, fade out 900 ms. After an install: 2400 ms.
- Hover hint delay: 350 ms (file chip path 380 ms).

Rules:

- Motion confirms a change. It never decorates.
- Buttons press down 1px (`fast`). Dock icons grow from 18 to 22 on hover, no magnification wave.
- New messages fade in only when under 3 seconds old. Switching sessions is instant: no fade, no scroll jump.
- Dragging a window never animates. Zoom does (`base`).
- Respect reduced motion (`MediaQuery.disableAnimationsOf` or user `motion == 'reduced'`): `UiMotion.effectiveDuration` collapses to `Duration.zero`, and spinners, pulses, skeletons, typing dots, and `UiLottie` loops stop on their deterministic static fallback frame.
- Palette, popovers, menus and sheets open with `ITransitions` (`TransitionSpec` — `fade-through` 220 ms default, `hero-morph` for window/sheet shared elements, or 120 ms fade + at most 4px movement).
- **Lottie (`IMotion`)**: Deterministic micro-animations under `ui/assets/lottie/*.json` (`v: "5.7.4"`, 60fps, `< 50 KB`) rendered via `LottieNode` / `UiLottie` with static vector fallback (`FallbackIcon`).

## 8. Iconography

### 8.1 Glyphs

- **Lucide** (`lucide_icons_flutter`) for standard glyphs (default 2px stroke, one glyph per meaning across the OS), paired with curated custom IntoChat SVG glyphs (`ui/assets/icons/*.svg`) and empty-state/onboarding illustrations (`ui/assets/illustrations/*.svg`) authored in the warm-paper / warm-ink / accent palette.
- Sizes: 11, 12, 13, 14, 15, 16, 18, 20, 24, and 26 to 32 for empty states. Common pairs:
  - 13 to 14 with 12 to 13 text (chips, tags, status)
  - 15 with 13 to 14 text (rows, menus, inputs)
  - 16 in icon buttons and nav rows
  - 18 in the palette field, composer and section headers
  - 24 to 32 in empty states
- Colour: `textMuted` at rest, `textStrong` on hover or when active, `accent` when selected or when it's a link, `onAccent` on accent fills.
- Status glyphs: `hand` needs you, `loaderCircle` (spinning) working, `check` done, `triangleAlert` error, `x` rejected, `lock` can't change, `ban` not allowed, `unlink` gone, `searchX` no match.
- Never use emoji.

### 8.2 App tiles

`AppTile` draws every app icon.

- Rounded square, radius 22% of size.
- **House style, ink**: tile `#17140F`, glyph `#F7F4EE`, one 14% blue dot (`#1F5EFF`) at the bottom right.
- **House style, cream**: tile `#F7F4EE`, glyph `#17140F`, same blue dot.
- Glyph at 58% of the tile size, one Lucide glyph.
- **Brand**: third-party services use their real logo on a white tile with a 0.5px ink edge at 12%.
- In dark mode, ink tiles get a 0.75px edge in paper at 25% so they don't sink into the background.
- The IC mark (`ic-mark.svg`) is the IntoChat brand mark. It appears on the share page and sign-in, never as an app icon or the launcher.
- Fixed assignments: Ino = messages glyph on ink. Settings = gear. Files = folder. Sheets = grid. Apps = layout grid on cream. The launcher is the ⌘ symbol.
- Sizes in use: 16 to 18 (bar, rows), 20 (app icon rows), 24 (palette), 28 to 36 (popovers, list rows), 44 (install card), 48 (empty state), 64 (Apps window, share page).

### 8.3 Status badges on icons

A small circle on `surfaceCard` with `IcShadow.sm`, bottom right or top right of the icon:

- Bar: 12px with a 10px spinner.
- Apps window: 24px with a `borderInput` edge and a 13px spinner or raised hand.
- File thumbnails: 20px.
- Favourite tiles: a 12px status icon at the top right, only while working or waiting.

## 9. Interaction states

Every interactive element shows each of these, built from the same parts:

| State | How it looks |
|---|---|
| Rest | As specified per component |
| Hover | One step of fill (§2.8). Pointer cursor on anything clickable. Hint after 350 ms when the control is icon only |
| Pressed | Buttons move down 1px |
| Focused (keyboard or input) | Inputs: 1.5px `accent` border plus a `ring` glow (spread 2 for inputs, 3 for the composer). Lists: the selection moves (palette, Apps grid) |
| Selected | Strong: `accent` fill with `onAccent` text (Settings nav, Files rows and sidebar, palette actions list, menu row on hover). Soft: `accentTint`, often with an `accent` border of 1.5 to 2px (Apps tiles, Files grid tiles, Favourites, picker rows, switcher thumbnails, bar buttons). Neutral: `surfaceCard` with hairline and `sm` shadow (active session row) |
| Drop target | `accentTint` fill, 1.5px `accent` border. Reorder lines are 2px `accent` |
| Dragged item | Source at 35 to 50% opacity. Drag chip on `surfaceCard`, `lg` shadow |
| Disabled | 45% opacity, default cursor, no hover |
| Locked (allowed by nobody) | A `lock` icon at 13 next to a disabled control, with a hint that says why |
| Off (app) | Icon at 40% opacity, "Off" as the sub-line |
| Edited value | Text turns `accent` and stays accent |
| Error in a field | 1.5px `error` border and a 12.5 / 500 `error` line under the field |

Rules:

- Hover is never the only way to reveal an action that matters. Hover-only actions (copy, retry, remove from Open, restore) are shortcuts that also exist in a menu.
- A control looks the same in a card, a sheet and Settings. Reuse the widget.
- Keyboard: `↵` does the primary action, `Esc` closes or cancels, arrows move selection. Every overlay closes with `Esc`.

## 10. OS shell

### 10.1 Desktop

- `LiveDesktopShell` renders a live 3D brain backdrop (`BrainScene3D`) behind floating windows on the selected desktop tone fill (§2.7). There is no separate `NeuronSpace` root switch; the Workspace app renders `SpatialAppCanvas` inside a window.
- First visit with no windows open: the live 3D brain backdrop is interactive and centred with "Press [/] to search or ask anything", 15 `textMuted`. The key is an outlined cap: 1px `borderInput`, radius `xs`, "/" 14 / 600 `textStrong`. On the Ink tone the colours lift so they read.

### 10.2 Bar

- 48 high (`UiTokens.osBarHeight = 48.0`, `IcFoundation.osBarHeight`), full width, bottom. `chrome` fill, blur 16, top `chromeBorder`, side padding 8.
- **Launcher** at the left: 36 high button (`_BarButton`), ⌘ glyph 16 `textStrong`, tooltip "Search or ask  ⌘K", `accentTint` while the palette is open.
- **Dock** centred: `40 × 40` dock slots (`osDockSlot`), `26px` app icons (`osDockIcon`, `28px` folder badge), growing subtly on hover without magnification wave. Open apps show a `6 × 2.5` accent/ink pill under the icon; the focused app shows a `12 × 3` `accent` pill. Unpinned open apps follow a 1 × 24 `borderInput` divider.
- **Widgets** at the right, from the right edge in: Clock, then the user's order of Tokens, Running apps, Notifications, Connections, Credits, Sync. All tray controls unify at `36px` height with `16px` Lucide icons.
  - Clock: `14:32`, 13 / 600 `textStrong`, tabular.
  - Value widgets (Tokens, Credits): icon 16 `textMuted`, gap 6, 12.5 / 600 `textBody` tabular.
  - Icon widgets (Notifications, Connections): icon 16 `textBody`. Count badge: 16 high pill in `accent`, 11 / 700 `onAccent` tabular.
  - Running apps: the app icon 16 with a spinner badge.
- **Bar button**: 36 high, radius `sm`, hover overlay (§2.8), `accentTint` when its popover is open. Bar tooltips sit 6px above the bar with no delay.

### 10.3 Popovers from the bar

- `IcAcrylicBox.chrome`, radius `card`, 8px above the bar, centred on the button, kept 8px from screen edges.
- Heading: 12 / 600 `textMuted`, padding 14 / 12 / 14 / 6.
- Rows: padding 8 × 7 inside a 6px margin, radius `sm`, hover overlay. Label 13 / 500 `textStrong`, detail 12 `textMuted` under it, trailing value 13 / 500 `textBody` tabular.
- Dividers: 1px `borderHairline` with 6px above and below.
- Progress: 6 high pill on `surfaceSunk`, fill `working` while running, `done` when complete.
- Clicking the bar again toggles the popover. Clicking elsewhere closes it.

### 10.4 Palette

- Centred at 14% from the top, radius `panel`, `IcAcrylicBox.chrome`.
- Field: search glyph 18 `textMuted`, text 18, placeholder "Search or ask anything…", padding 20 / 16 / 20 / 14, hairline under it.
- Group headers 12 / 600 `textMuted`, sentence case. At most 4 rows per group, then "Show all in …" (13 / 600 `accent` with a chevron).
- Row: radius `button`, padding 12 × 8 inside an 8px margin. Leading 24 (app tile, or a glyph on a `surfaceSunk` well with radius `xs`). Label 14 / 500 `textStrong`, detail 13 `textMuted`. The kind (Session, App, Setting, File, Command) at the right in 13 `textMuted`.
- Top hit: leading at 125%, padding 12 vertical, label 15 / 600.
- Selected row: selected overlay (§2.8). Hover moves the selection.
- Settings toggles work in place with a small switch.
- Footer: hairline on top, padding 14 × 8. Left: "⌘↵ asks Ino" in 12 `textSubtle`. Right: the verb (Open, Change, Switch) 12 / 600 `textBody` and its key caps, then Actions `⌘.`.
- Key caps in footers: 22 high, min 22 wide, `surfaceSunk`, radius `xs`, 12 / 600 `textBody`.
- Actions list (`⌘.`): `IcAcrylicBox.chrome` radius `button`, 260 wide, bottom right of the palette. Selected row is solid `accent`.

### 10.5 Windows

- Frame: `surfaceCard`, radius `card`:
  - **Focused window**: `1.5px` `accentBorder` (`windowFocusBorder`), `UiShadows.xl`, plus a subtle outer focus halo (`accent` at `0.14` alpha, `windowFocusHaloAlpha`).
  - **Blurred / background window**: `1.0px` `borderHairline` (`windowBlurBorder`), `UiShadows.md`, and `0.94` inactive content dimming (`windowInactiveDim`). Pin status displays in the title bar chrome only — a pinned background window NEVER overrides its blurred border with the accent focus border.
- Title bar: 38 high, `titleBarFocused` or `titleBarBlurred`, hairline under it. Title centred, 13 / 600, `textStrong` focused and `textMuted` behind. Window header action buttons are sized for clear desktop legibility (`28 × 28` box, `15px` icon).
- Controls at the left: three 12px circles, 8 apart. Close `error`, minimise `working`, zoom `done`. Behind and not hovered, all three turn `borderInput` grey. Hovering the group shows their glyphs (x, minus, maximise) at 8px.
- Resize from 6px edges and 14px corners. Minimum 640 × 420.
- Zoom fills the screen above the bar with radius 0, no border and no shadow, animated at `base`.
- Settings opens zoomed. Apps opens at 900 × 660.

### 10.6 Window switcher (`⌥\``)

- Centred `IcAcrylicBox.chrome`, radius `panel`, padding 14. Thumbnails 168 wide, 10 apart.
- A thumbnail is a mini window (92 high, radius `sm`, hairline, title strip with three 5px dots) with the app icon at 30, then the title 12 / 600 and a sub-line 11 `textMuted`.
- Selected: `accentTint` fill and a 2px `accent` border.

### 10.7 Menus

- `showMenuAt`: `IcAcrylicBox.chrome` radius `button`, 228 wide, padding 6 vertical. Opens at the pointer, kept 8px from edges, flips up near the bottom.
- Row: 32 high, radius `xs`, padding 10. Icon 15 `textMuted`, label 13 / 500 `textBody`. Hover: solid `accent` with `onAccent` (danger: solid `error`). Checked items show a trailing check.
- Dividers: 1px `borderHairline`, 4px above and below.
- Destructive items come last, after a divider, and end with "…" when they open a confirmation.

### 10.8 Tooltips

- `surfaceInk` in light mode, `surfaceCard` with a hairline in dark mode. Radius `xs`, padding 8 × 4, shadow `sm`. Text 12 / 500 in paper (light) or `textStrong` (dark).
- Show after 350 ms for icon-only controls. Bar tooltips show at once.
- A tooltip names the action and its shortcut: "Search  ⌘K", "Send  ↵", "Move to History".

### 10.9 Toast

- Centred, 16px above the bar. `surfaceInk` in light mode, `surfaceCard` with hairline in dark. Radius `button`, shadow `lg`, padding 16 / 10 / 10 / 10.
- Text 13 / 500. One optional action at the right: 13 / 700 in light blue on ink (`#8FB0FF`, to become a token).
- Fades in and out at `base`. One toast at a time.
- Wording: a full sentence in the past tense that names the thing. "Quiet hours turned on." "Invoice Check installed." Action words: Undo, Open app page, Turn on.

### 10.10 Sheets

- `SheetFrame`: `surfaceCard`, radius `panel`, hairline, shadow `xl`, over the scrim. Width 520 unless the content needs otherwise.
- Header: title (heading 20 / 700), close icon button at the right. Padding 24 / 18 / 14 / 0.
- Body: padding 24 / 12 / 24 / 20.
- Footer: hairline on top, padding 24 / 14 / 24 / 16. Buttons right aligned, 8 apart, primary last (rightmost). Explanatory text ("Not now keeps 1.4.0 running.") sits at the left of the footer.
- Multi-step sheets show the steps in the footer as numbered labels ("1  Service", "2  Sign in", "3  Allow"), 12.5 tabular, current step 700 `textStrong`, others 500 `textMuted`, joined by 18 × 1 `borderInput` lines with 6px on each side.
- **ConfirmSheet**: 460 wide. Body 14 `textBody`, height 1.45, says exactly what will happen and what stays. Footer: Cancel, then the action as a danger primary. For irreversible actions add "Type **X** to confirm." with an input; the action stays disabled until it matches. Reversible actions (Stop syncing, Rotate key, Log out others) use a normal primary.

## 11. Controls

### 11.1 Buttons (`Btn`)

| Variant | Fill | Edge | Text |
|---|---|---|---|
| Primary | `accent`, `accentHover` on hover | none | `onAccent` |
| Secondary | `surfaceCard`, `surfaceSunk` on hover | 1px `borderInput` | `textStrong` |
| Danger primary | `error` | none | `onAccent` (dark: `surfaceInk`) |
| Danger secondary | `surfaceCard`, `errorBg` on hover | 1px `error` | `error` |
| Text link | none | none | 13 / 600 or 700 `accent`, optional trailing `arrowUpRight` 14 |

- Height 36 (small 30), padding 14 (small 10), radius `button`, label 13 / 600. Optional leading icon 15, gap 6.
- Disabled: 45% opacity, no hover.
- Pressed: 1px down.
- Labels are verbs that say the outcome: "Apply 3 changes", "Review and install", "Enter it securely", "Sign in to install". Never "OK", "Submit" or "Confirm".
- One primary per view or card. Everything else is secondary or a text link.

### 11.2 Icon button (`IcIconBtn`)

28 box (24 small), radius `sm`, icon 16 (14 small) `textMuted`. Hover: selected overlay with `textStrong` icon. Active (a toggle that's on): `accentTint` with `accent` icon. Always has a hint.

### 11.3 Text field (`Field`, `IcInputBox`)

- `IcInputBox`: 36 high, radius `button`, `surfaceCard`, 1px `borderInput`, padding 12, text 13.5 `textStrong` tabular. Focus: 1.5px `accent` plus `ring`. Error: 1.5px `error`. Optional prefix and suffix (icon 15 or text 13.5 `textMuted`) 6 away.
- Placeholder in `textSubtle`, describing what to type ("6-digit code", "Search apps").
- Return submits and the field keeps focus. Errors clear only when the text changes.
- Labels above fields: 13 / 600 `textStrong`, 6 above the field. Help under fields: 13 `textMuted`.
- Large search (History): 40 high, radius `input`.

### 11.4 Inline save (`IcInlineSave`)

For typed values in Settings. An `IcInputBox` with an 86px status slot to its right: empty until the value changes, then a small primary Save, then a spinner with "Saving", then a `done` check with "Saved" for 2 seconds. Errors show under the field. Inline save doesn't also toast.

### 11.5 Select (`IcSelectBox`)

36 high, 240 wide by default, radius `button`, `surfaceCard` (hover `surfaceSunk`), 1px `borderInput`, value 13.5 / 500, `chevronsUpDown` 15 `textMuted`. Opens a menu of the same width 4px below, current value checked. Saves at once and toasts.

### 11.6 Segmented (`IcSegmented`)

Track: `surfaceSunk`, 1px `borderInput`, radius `button`, padding 3. Segments 30 high, radius `sm`, padding 14. Selected: `surfaceCard`, hairline, `sm` shadow, 13 / 600 `textStrong`. Others 13 / 500 `textMuted`. Use for 2 to 4 short, mutually exclusive options.

### 11.7 Switch (`IcSwitch`)

36 × 20 pill. On: `accent` track and border, `onAccent` thumb on the right. Off: `surfaceSunk` track, `borderInput` border, `borderStrong` thumb on the left. Thumb 14. Moves at `fast` with `ease`. Saves at once; the caller shows the toast. Locked: lock icon 13 before the switch, 45% opacity.

### 11.8 Tag (`IcTag`)

22 high, radius `xs`, padding 8, 12 / 600 tabular, optional icon 12. Plain: `surfaceSunk`, hairline, `textBody`. Strong: `accentTint`, `accent` border at 40%, `accent` text ("This device", "On", "Your key", "You").

### 11.9 Status chip (`CardChip`)

Pill, padding 8 × 3, 12 / 600, optional icon 12 to 13, gap 5. Colours from §2.5. Neutral working chips (job running, file writing) use `textBody` on `surfaceSunk`.

### 11.10 Key cap (`IcKeyCap`)

For shortcut lists: min 26 × 26, radius `xs`, `surfaceCard`, `borderInput` with a 2px bottom edge, 12.5 / 600 tabular. In palette and footers the flat variant (`IcKeyCap.flat`) from §10.4 is used.

### 11.11 Progress

- Bar: 6 high (Billing spend 8), pill, `surfaceSunk` track. Fill `accent` while running in cards, `working` in the bar popover, `done` when complete, `error` on failure. Spend switches to `working` at 80%.
- Spinner (`WorkingSpinner`): `loaderCircle`, 13 to 15, `textMuted` or `textStrong`.
- Skeleton: `surfaceSunk` bars, radius `xs`, pulsing. Bars follow the shape of the content they replace.

### 11.12 Status line (`IcStatusLine`)

Icon 14 (raised hand, spinner or `done` check), gap 6, text 13. Needs you is 600 `textStrong`; everything else 400 `textMuted`. Used for app, connection and sync status in lists.

## 12. Settings patterns

Settings is the template for every configuration surface (app pages, Profile, Team).

### 12.1 Window

- Sidebar 248 on `surfaceSunk` with a hairline at its right. Search on top (`IcInputBox` with search prefix and clear button).
- Nav row: 34 high, radius `sm`, padding 10, icon 16, label 14 / 500 `textBody`. Selected: solid `accent` with `onAccent`. Hover: `surfacePage`. Danger Zone sits apart under a divider, in `error`.
- Content on `surfacePage`: max 860, left aligned, padding 56 at the sides when the window is wider than 1000 (else 32), 40 top, 64 bottom. Every page opens scrolled to the top.

### 12.2 Page anatomy

1. **Section header**: optional back link ("‹ Connections", 14 / 600 `accent`), title heading 30 / 800, one line 15 `textMuted` that says what the page is for, optional trailing main action (primary button with icon) or a 48 to 56 tile or avatar. 28 below.
2. **Group label**: UPPERCASE 11.5 / 700 `textMuted`, tracking 0.6, 28 above and 8 below, optional hint at the right in 12.5 `textMuted`.
3. **Panel**: `surfaceCard`, radius `card`, hairline, no shadow, padding 12 × 0 (clickable lists 4 × 4).
4. **Setting rows** inside the panel: padding 18 × 8, hairline between rows. Label 15 / 600 `textStrong`, help 13.5 `textMuted` 3 below, control at the right 24 away, centred vertically. Content that belongs to the row goes under it, full width, 14 below.
5. **Footnote** under a panel: 13 `textMuted`, 8 to 12 above, 4 from the left.
6. **Danger action** at the end: one danger secondary button, 28 below the last panel, opening a ConfirmSheet.

### 12.3 Lists and detail pages

- Clickable rows in a panel: padding 14 × 13, radius `button`, hover `surfaceSunk`, leading tile or avatar 36, gap 14, name 15 / 600, sub-line 13 `textMuted`, trailing `chevronRight` 16 `textMuted`. Hairlines between rows.
- The detail page uses the section header with a back link and the item's tile, avatar or icon at 48 to 56.
- Search and the palette jump straight to a row: it scrolls into view (`slow`) and flashes `accentTint`.

### 12.4 Banners

Inside a page when something needs you: `accentTint` fill, `accent` border at 50%, radius `card`, padding 16 / 14 / 14 / 14, raised hand 18, gap 12, text 14 / 500 `textStrong`, primary button at the right. One banner per page, at the top under the header.

### 12.5 Tables

Panel with no padding. Header 38 high on `surfaceSunk` with top corners rounded to the panel, 12 / 700 `textMuted`. Rows 44 high with hairlines between. Cells 13.5: names 500 `textStrong`, amounts 600 `textStrong`, dates `textMuted`. Numbers right aligned and tabular. Side padding 18 throughout. Footer 48 high with "Page n of N" and small Previous and Next buttons.

### 12.6 Access panels

One panel per connection (`ConnectionAccess`), used on app pages and person pages:

- First row: connection tile 32, name, account, a "Connection" button that opens it.
- Then one row per right (Read, Create, Update, Delete…) with a switch. A right the connection itself doesn't allow shows a locked, disabled switch with a hint that says so.
- Then the change limit as an inline save with the suffix "records".
- On a connection's own page, rights used by apps show as tags; rights not allowed sit at 50% with a `ban` icon.

### 12.7 Live preview

Settings that change the OS show a preview of the real thing: Desktop & Dock shows the real bar on the chosen tone, 104 high, radius `card`, `borderInput`, labelled "Preview" in 12 / 600.

### 12.8 Drag to reorder

Rows 52 high with a 22px grip area (`gripVertical` 16 `textMuted`, grab cursor), icon 24, label and help, switch at the right. While dragging, the row lifts: `surfaceCard`, radius `button`, `borderInput`, shadow `lg`. A group label hint says "Drag to reorder".

### 12.9 Saving

- Switches, selects and segments save at once and toast a sentence ("Theme set to Dark.").
- Typed values use inline save.
- Nothing has a page-level Save button.

## 13. Ino

### 13.1 Window

Sidebar 264 at the left, conversation at the right. The sidebar hides below 720 window width.

### 13.2 Sidebar

- `surfaceSunk`, hairline at the right. Top bar: hide sidebar at the left, search and new session at the right (icon buttons).
- Order: Favourites, Pinned, divider, New session, Today (Open), with History pinned at the bottom above a hairline.
- Section labels 12 / 600 `textMuted`. "Clear" as a small text button at the right of Today.
- **Favourites**: 4 columns, 6 apart, tiles 44 high, radius `button`, glyph 18. Rest: `surfacePage` with hairline. Hover: `surfaceCard`. Active: `surfaceCard`, 1.5px `accent` border, shadow `sm`, `accent` glyph. Empty: an outlined 44 box with "Drag a session here to keep it on top" in 12 `textSubtle`.
- **Session row**: 32 high, radius `sm`, glyph 15, gap 9, title 13 / 500 `textBody`. Hover: overlay. Active: `surfaceCard`, hairline, `sm`, title 600 `textStrong`. Status icon at the right (raised hand or spinner, 14). On hover an Open row shows a small × "Move to History".
- **Folders**: chevron 14 `textSubtle`, folder glyph, count at the right while collapsed, children indented 16.
- Rename by double click, in place.

### 13.3 Conversation

- `surfacePage`, column max 760, centred.
- **Header**: 52 high, hairline under it. Session glyph 16 `textMuted`, title 15 / 600. While waiting: a "Needs your response" chip (accent on accentTint, raised hand). At the right: Pin, Open in new window, More.
- **Messages**: 28 apart, side padding 24.
  - **You**: a bubble at the right, max 78% wide, padding 16 × 12, radius 18 with the bottom right at 6. Light: `surfaceInk` with paper text. Dark: paper with ink text. 14, height 1.5. Attached files show as chips above the bubble.
  - **Ino**: no bubble, text max 680 at the left, 14 `textBody`, height 1.6. Bullets as 4px `textMuted` dots. Under the reply: the model in 12 `textMuted` at the left, Copy and Retry at the right (appear on hover).
  - No timestamps in the thread. Time shows in card results ("Approved by Jeff, 14:32") and History.
  - **Typing**: three 5px dots in a small bubble on `surfaceCard` with a hairline, radius 18 with the bottom left at 6.
- **Empty state**: Ino tile 48, "What do you need?" heading 28 / 800, then suggestion tiles in two columns (one below 460): min 68 high, padding 14, `surfaceCard`, radius `card`, hairline (hover `borderInput` and a 1px lift), icon 17 `textMuted`, text 14 `textBody`.
- **Composer**: floats over the bottom of the conversation on a fade, max 760. Box: `surfaceCard`, radius `panel`, 1px `borderInput`, shadow `lg`, padding 8. Focused: `accent` border with a 3px `ring`. Left to right: attach (38 box, paperclip 18), the field (1 to 8 lines, 14, height 1.5, placeholder "Ask anything."), model pill, send.
  - Model pill: 38 high, radius `button`, 13 / 600 `textBody` with a chevron, hover `surfaceSunk`. Opens the model menu (340 wide): Auto first, then models grouped by provider as "Name  ·  tag  ·  cost", current one checked.
  - Send: 38 × 38 `accent`, radius `button`, `arrowUp` 18 `onAccent`, 45% when there's nothing to send.
  - Slash menu (`/`): `IcAcrylicBox.chrome` radius `button` above the composer, rows with the command in an 80px column (13 / 600) and its description (13 `textMuted`), selected row `accentTint`.
- **History**: padding 32, heading 28 / 800, a line of intro, a 40 high search, rows 52 high with hairlines; hovered rows lift onto `surfaceCard` with a small Restore button.

### 13.4 Canvas

Bigger apps (Sheets) open as a side panel in the session, about 60% wide, chat at the left, and can expand to the full window or pop out (SPEC §7). Not built yet. When built: the panel is `surfaceCard` with a hairline divider, its own 52 high header with the app tile, title and expand and pop-out icon buttons.

### 13.5 Calls

Voice and video calls sit cleanly on top of conversations without breaking Warm Ink & Paper rules.

- **Header triggers**: Voice (`phone`) and Video (`video`) icon buttons appear in the 52px conversation header only when the thread supports calling (`CanCall`). Uncallable threads omit them rather than disabling dead icons.
- **Active call pill (`IcCallPill`)**: When a call is minimized or docked as a strip, render a compact pill on `surfaceInk` with `onInk` text (`radius: pill`, `IcShadow.lg`, positioned 48px above the bottom edge so it clears the 32px OS bar). Shows a `radio` Lucide icon in `done`, the call title (13 / 600, max 160px ellipsized), tabular elapsed duration (`MM:SS`, 12 `textMuted`), and compact Mute, Expand, and Leave (`error`) icon buttons.
- **Full & PiP call stage**: Uses `surfaceInk`, `surfaceCard`, `borderHairline`, `onInk`, `accent`, `done`, `working`, and `error` tokens only—never raw hex constants, never colour dots for connection status (pair a Lucide icon with a word), and never italics for interim captions.
- **Call errors**: Any call launch, join, or device error renders in a bounded `IcErrorBanner` (`maxHeight: 96`, `maxLines: 3`, `TextOverflow.ellipsis`) with plain-English copy (§16), optional `Try again` and `Details` (opening a scrollable `SheetFrame` with `Copy diagnostics`), and `Dismiss`. Never dump raw HTTP bodies or server stack traces inline.
- **Ended call summary (`CallSummaryCard`)**: Ended calls post as a collapsible `CardShell` in the timeline (never raw emoji or raw markdown lists): leading `phone` or `video` Lucide icon, title (`"Voice call  ·  01:24"` in tabular figures), participant summary, collapsible `"Transcript (N lines)"` body, and a small secondary `"Call again"` button.

## 14. Inline cards

Cards are how apps talk inside Ino. All of them live in `packages/ui/lib/src/cards/` and in the `/cards/` Widgetbook.

### 14.1 Card frame (`CardShell`)

- `surfaceCard`, radius `card`, hairline, shadow `sm`, padding 18, max 560 wide.
- **Source line** at the top: the app tile 16, gap 8, the app name 12 / 600 `textMuted`, an optional status chip at the right. 12 below. Every card names the app it comes from.
- Inside, top to bottom: title, a muted summary or meta line, the body block, the actions row.
- Title 15 / 600 (approval 16 / 600), summary 13 `textMuted` height 1.45, 12 to 14 between parts.

### 14.2 Body blocks

- **Inner table**: 1px hairline box, radius `button`. Header band on `surfaceSunk`, 11.5 to 12 / 600 `textMuted`. Rows separated by hairlines, min 40 high (approval) or about 33 (table preview), padding 12 × 6 to 8. Numbers right aligned and tabular.
- **Show all**: after 5 rows (approval) or 6 (table), a 36 high row "Show all N" in 13 / 600 `accent`, with a hairline above.
- **Fields**: two-column wrap, label 12 `textMuted` over value 14 / 600 `textStrong`.
- **Chips row**: what an app works through, as small `surfaceSunk` chips with the service tile 16 and 12 / 600 text.

### 14.3 Editing in place

- A value that can be corrected is 13 / 600 tabular `textStrong`. Hover: `surfaceSunk` fill, radius `xs`, a pencil 12 `textMuted`, text cursor.
- Editing: 26 high, `surfaceCard`, 1px `accent` border with a 2px `ring`. Enter or leaving the field commits, Esc cancels.
- A corrected value turns `accent` and stays accent, so you can see what you changed.
- Old values sit before the new one, struck through in `textMuted`, with an `arrowRight` 12 `textSubtle` between them. An old value that is a problem (an overdue date) is struck through in `error`. An empty old value reads "Empty" in `textSubtle`, not struck through.
- Fields that follow from others are read-only and show no pencil.

### 14.4 Actions

- A card that waits for an answer ends in a numbered answer list (§14.8): the outcome first ("Apply 3 changes", "Review and install", "Remember"), then the way out ("Cancel", "Not now", "Reject"), then "Chat about this". The note under it changes with what you did: "To change a close date, select it and press ↵, or click it." becomes "You changed 2 values."
- Cards that only show something (Record, Table preview, Chart, Job progress, a saved File card) keep small secondary buttons and links; each one is a keyboard stop.
- Destructive answers are never first and read in `error` ("Discard").

### 14.5 States

| State | Look |
|---|---|
| Pending | Full card. Chip "Needs your approval" or "Needs your answer" (accent on accentTint, raised hand) |
| Working, saving | Card read-only, buttons disabled, `CardWorking` line: spinner 15 plus "Saving to Salesforce…" 13 / 500. Chip "Saving" (working colours) |
| Loading | Skeleton bars in the shape of the content. Chip "Looking up" |
| Error | `CardError`: `errorBg` box, radius `button`, padding 12, `triangleAlert` 15, text 13 height 1.45, small "Try again" button. Chip "Not saved" |
| Empty | One line with an icon: what was looked for and that nothing came back |
| Answered | Collapses to `CardResult` (below) |
| Rejected, cancelled, skipped | Collapses to `CardResult` in the neutral tone: "Rejected by Jeff", "Not changed", "Not remembered" |

### 14.6 Answered line (`CardResult`)

One line, max 560: `surfaceCard`, radius `input`, hairline (hover `borderInput` when it opens), padding 12 × 10. A 22px tone circle (done: check on `doneBg`; rejected: × on `surfaceSunk`; error: alert on `errorBg`; neutral: circle check on `surfaceSunk`), gap 10, the result 13 / 600 `textStrong`, then "  ·  detail" in 13 `textMuted`, the source app tile 14, and a chevron when it can open to show the card read-only.

Shape of the result text: what happened, by whom, when. "Approved by Jeff, 14:32". "Updated Havbris pilot, 3 changes in Salesforce, by Jeff 14:40".

### 14.7 Card catalogue

| Card | Anatomy and specifics |
|---|---|
| **Approval** | Title, summary, inner table with Label / Amount / New value (flex 5 / 2 / 4), editable new values, Show all after 5. Answers: Approve N changes, Reject, Chat about this (error: Try again, Reject) |
| **Record** | 520 wide. Object label 12 / 600 muted, name 17 / 700, subtitle, fields in two columns, warning values in `error` with `clockAlert`. Footer link "Open in Salesforce ↗" after a hairline |
| **Choice** | Question 15 / 600, then the options as the numbered answer list (§14.8) with an optional icon each, ending with Chat about this. Picking collapses to "You picked …" |
| **Job progress** | Title, steps with an 18px status mark (done: check on doneBg; running: spinner; failed: × on errorBg; waiting: 1.5px ring), current step 600 `textStrong`, progress bar 6 high, Stop as a small button |
| **Change preview** | UPPERCASE object label 11 / 700, name 15 / 600, line "N changes in Salesforce. Select a new value to correct it." Table Field / Now / After (flex 3 / 4 / 5). Answers: Apply N changes (Create for a new record), Cancel, Chat about this. Error turns the first into Try again |
| **Table preview** | Title with "N rows from Salesforce" (12.5 muted) at the right, header band, sort by clicking a column head (sorted column 700 `textStrong` with an arrow 12), 6 rows then Show all, Download CSV and Open in Sheets as small secondary buttons |
| **Chart** | Title names the series (no legend for one series). Plot 180 high plus 22 for labels, y gutter 56, hairline grid on clean ticks from 0, labels 11.5 muted tabular in short form (€420K). Columns max 24 wide with 4 radius tops in `accent` (hover `accentHover`). Line: 2px `accent`, 10% wash, end dot 4 in a 6 `surfaceCard` ring. Only the highest and the latest value get a label (12 / 600). Tooltip on hover: `surfaceCard`, radius `sm`, `borderInput`, shadow `sm`. Comparison: last year in `chartContext` (columns in pairs 16 wide, 2 apart, last year left; line dashed 4 / 5 without wash), legend under the title, tooltip shows both values and the change. One y-axis from 0, never two. Three or more series go to Sheets. Footer: Show as table (text link) and Open in Sheets |
| **App install** | App tile 44, name 15 / 600, "owner/app  ·  1.4.0  ·  Made by …" 12.5 muted tabular, what it does in 14, works-through chips. Answers: Review and install, Not now, Chat about this |
| **Credential request** | 36px ink tile with a key, "I need your Sveve API key" 15 / 600, why in 14, lock line in 12.5 muted. Answers: Enter it securely, Skip, Chat about this. While the secure window is open the chip says "In the secure window" |
| **Remember this?** | Brain glyph 16, "Remember this?" 15 / 600, kind at the right, the memory as an editable block (14.5 / 500, `surfacePage`, hairline, radius `button`, pencil 13). Answers: Remember, Not now, Chat about this |
| **Error line** | Not a card frame: max 560, radius `card`, padding 14 / 10 / 10 / 10, `errorBg` with an `error` border at 35% (still trying: `workingBg` and a spinner), icon 16, text 14 / 500 `textStrong`, one small action button |
| **File chip** | 28 high, radius `sm`, `surfaceCard`, `borderInput` (hover `accentTint` and `accent`), file icon 14 `accent`, name 12.5 / 600, max 260, path in a hint. Missing file: struck through, muted |
| **File card** | 40px `surfaceSunk` tile with the file glyph 19 `accent`, name 14 / 600, meta 12.5 muted. States Writing, Saved, Not saved, Two versions. Two versions is a prompt: each version marked V1, V2, answers Merge them, Keep V1, Keep V2, Show in Files, Chat about this |
| **Save to picker** | Heading 17 "Save it here?", rows with a 64px label column and value boxes on `surfaceSunk` (radius `sm`, min 34 high), chip "Needs you". Name and Folder are stops (`↵` corrects the name or opens the folder list, whose rows are stops too). Answers: Save here, Don't save, Chat about this |

Never: a card that is a form.

### 14.8 Keyboard and the docked prompt (hard rule)

Every card is a keyboard group (`PromptKeys` in `packages/ui/lib/src/keys.dart`) with one selection that moves over its stops: values you can correct, options, buttons, links, toggles, sortable column heads and the chart plot. Anything clickable in a card is a stop (`Stop`); `Btn` is one by itself.

- **Keys in a card**: `↑` `↓` (and `Tab`, `←` `→`) move, `↵` or `Space` does the selected stop, `⌘↵` the first option, `1`…`9` pick a numbered option, `Esc` is "Chat about this". On a value, `↵` starts correcting it; `↵` keeps it (`⌘↵` in a multi-line text), `Esc` drops it, and the selection comes back to the card's first option. On the chart plot, `←` `→` step through the points and show the tooltip.
- **Answers are a numbered list** (`PromptOptions`), not a row of buttons: rows min 42 high, padding 12 × 8, radius `button`, gap 6, `surfaceCard` with 1px `borderInput` (hover `surfaceSunk`). A 22px number well on `surfaceSunk`, optional icon 15, label 14 / 600 `textStrong` (destructive in `error`), detail 12 `textMuted`, chevron 15 `textSubtle`. Selected: `accentTint`, 1.5px `accent` border, the number well turns `accent` with `onAccent` figures, and `↵` in `accent` replaces the chevron. The first live option is where the selection starts.
- **"Chat about this"** is always the last option (Jeff 2026-10-27): message glyph, 14 / 500 `textBody`, detail "Ask or tell Ino something first". It hands the composer back and leaves the card waiting.
- Under the list: the card's note at the left (12 `textMuted`, e.g. "You changed 2 values."), and while the card has focus "↑↓ to move  ·  ↵ to choose  ·  Esc to chat" at the right in 12 `textSubtle`.
- **Focused card**: 1.5px `accent` border with a 2px `ring` (3px when docked). **Selected stop**: buttons, links, values and column heads get `SelectionRing` (1.5px `accent` edge plus a 3px `ring` outside); rows (Show all, draft lines, history rows, suggestions) fill `accentTint`.
- **Docked**: a card that waits for your answer stands in for the composer. Same place and width (760), radius `panel`, 1px `borderInput`, shadow `lg`, at most two thirds of the session height and scrolls inside. Where it was asked, the session shows one line: `accentTint`, radius `input`, raised hand 15 `accent`, what it asks 13 / 600, "Answer below ↓" 12.5 / 600 `accent`.
- **Waiting line** above the composer when you chose to chat first: `accentTint`, radius `button`, padding 12 × 8, raised hand 14, what it asks 13 / 600 `textStrong`, "↑ to answer" 12.5 / 600 `accent` at the right. While a job runs and the composer is empty the same line shows a spinner, the job, and "Esc to stop" on `surfaceCard` with a hairline.
- **Outside cards** the same selection look applies: Copy and Retry under a reply, attached file chips and their ×, history rows, suggestions, menus. The sidebar (`⌥S`) draws `SelectionRing` (radius `sm`) on the selected row, folder, Favourites tile, New session, Clear or History.
- Every stop is a button for screen readers and says when it is selected; the docked card is a live region.
- In `/cards/` every card works with the keyboard (click a card, then use the arrows), and prompt cards have a "Docked in place of the composer" switch.

## 15. Other surfaces

### 15.1 Apps window

- Toolbar on `surfaceCard` with a hairline: "N apps" 13 / 600 muted tabular, search (240), Install app (primary with plus).
- Body on `surfacePage`, padding 28 / 8 / 28 / 32. Two group labels: "With a window" and "Background" (with the hint "They work inside your sessions").
- App tile item: 124 wide, radius `card`, padding 8 / 14 / 8 / 10. Icon 64, name 13.5 / 600 centred (2 lines), sub-line 12 muted (publisher, System, Off, or a status). Hover: overlay. Selected: `accentTint` with a 1.5px `accent` border at 55%. Just installed: same, flashing for 2.4 seconds. Status badge at the bottom right of the icon.
- No match: `searchX` 32, title 16 / 600, line 14 muted, Install app button.

### 15.2 Files

- Sidebar 216 on `surfaceSunk`. Section labels UPPERCASE 11.5 / 700 muted (see §20). Rows 28 high, radius `xs`, icon 15, label 13 / 500. Selected: solid `accent`. Drop target: `accentTint` with `accent` border. A second line in 11.5 / 500 `accent` is an action ("Connect Google").
- Toolbar 52 high on `surfaceCard`: back and forward, breadcrumbs, search (172), list and grid toggle, divider, New folder, Upload, then the context button (Ask Ino primary when something is selected; Empty Trash as danger in Trash).
- Breadcrumbs: 28 high, radius `xs`, chevrons 13 `textSubtle`. Current folder 14 / 700 `textStrong`, others 13.5 / 500 muted. Scrolls so the current folder stays visible.
- **List**: header 30 high, 12 / 600, sorted column `textStrong` with a chevron. Rows 32 high, radius `xs`, glyph 17, name 13.5 / 500, other columns 13 tabular. Odd rows have a faint `surfaceSunk` stripe at 45%. Selected: solid `accent`.
- **Grid**: tiles 112 × 132, radius `card`, thumbnail slot 64, name 12.5 / 600 (2 lines). Selected: `accentTint` with `accent` border at 60%. PDFs as a small page (46 × 60, `borderInput`, shadow `sm`), images as 64 × 48 thumbnails, everything else as a 40 to 48 glyph. Folders use `accent` glyphs, files `textBody`.
- Sync badges on icons 24 and up: synced `refreshCw` muted, syncing spinner, conflict raised hand.
- Status bar 28 high on `surfaceCard`: counts at the left, storage at the right, 12 muted tabular.
- Empty folder: 56px `surfaceSunk` square (radius `card`, hairline, icon 24), title 16 / 600, line 14 muted (max 380), optional action.
- Quick view: header 48 high, name 13.5 / 600, meta 12. Body on `surfaceSunk`. Documents as a 560 wide page with shadow `md` and square corners.

### 15.3 Profile

Its own window in the Settings style without a sidebar: content max 760, centred. Header: 64 avatar (`surfaceInk` with initials), name heading 30 / 800, email 15 muted. Groups: Personal details, Sign-in, Two-step verification, Devices. Devices as setting rows with a 36px `surfaceSunk` square icon; the current one tagged "This device". Codes go in one field ("6-digit code") so paste and autofill work.

### 15.4 Team

People as list rows with a 36 avatar (`surfaceInk` initials; pending invites `surfaceSunk` with a mail icon), name and email, role, last active, chevron. Your own row carries a "You" tag. Person pages follow §12.3 with role, access panels and app switches.

### 15.5 Secure window

A small separate window. Top band on `surfaceInk`: `shieldCheck` 18 and "Only you see this window. Ino and the session never see what you type." 13.5 / 600 in paper. Body on `surfacePage`: heading 22 / 800, why in 14, the session in 13 muted, label, obscured field with a key prefix and a show or hide eye, a lock note. Footer: Cancel and Save (primary with lock), Save disabled until something is typed.

### 15.6 Share link page (signed out)

Plain web page outside the OS on `surfacePage`. Top bar 56 high with the IC mark 24, "IntoChat" 16 / 700 and Sign in. Column 480: app tile 64, "Kari shared an app with you" 13 muted, name 28 / 800, "owner/app · version" 13 muted tabular, what it does 16 `textBody`. Boxes on `surfaceCard` (radius `card`, hairline) for "It works through" and "What the link shares", with check and × lines. Sign in to install (primary, 40 high) and Create an account. Link gone: 64px `surfaceSunk` circle with `unlink`, "This link doesn't work any more" 24 / 800, explanation 15, Go to IntoChat.

### 15.7 Friends & Rooms

Friends and encrypted rooms live inside the unified Chat workspace so connecting with people and starting a DM or call is one click—never split across nested sidebars.

- **Sidebar integration**: `FRIENDS & ROOMS` sits directly below Pinned in the 264px `surfaceSunk` sidebar with a `+` (`userPlus`) icon button to add a friend or create a room, and a pending-request count badge (`IcTag` strong) when incoming requests wait. Footer exposes `People & Friends` next to `History` to open the full Friends view in place.
- **People & Friends panel**: Max 760px centred on `surfacePage` (same calm hierarchy as Profile §15.3 and Team §15.4).
  - **Header**: Title `"Friends"` (heading 28 / 800), subtitle `"End-to-end encrypted messaging and calls across brains."` (14 `textMuted`), primary `"Add friend"` (`userPlus`), and secondary `"Friend code"` (`keyRound`).
  - **Segmented tabs (`IcSegmented`)**: `Connected (N)` · `Requests (N)` · `Friend codes`.
  - **Connected rows**: 52px rows inside an `IcPanel` (`surfaceCard`, radius `card`, hairline): 36px `IcAvatar` (initials on `surfaceInk`/`onInk`, optional Lucide status badge—never a colour dot), display name (14 / 600) + `@handle` (12.5 `textMuted`), status icon + word (`lock` `"Encrypted DM"`), and trailing `Message`, `Call`, `Video`, and `More` (`Unfriend…` opening a `ConfirmSheet`).
  - **Requests**: Separate `Incoming` (`Accept` primary / `Decline` secondary) and `Outgoing` (`Pending` tag + `Cancel` secondary) panels.
  - **Friend codes**: One-click `"Generate 15-min code"` displaying the 12-character code in large tabular Inter (`20 / 700 tnum`, never monospace), live `Expires in MM:SS` countdown, `Copy code` (toast `"Friend code copied."`), and `Revoke`, plus an inline `"Redeem a code"` input (`IcInputBox` + `Connect`).
- **Sheets (`SheetFrame`, 520 wide)**:
  - **Add friend**: `@handle` lookup field with live preview card (found name, brain, status, optional note, `Send request`) plus a Redeem 15-min code section.
  - **Share 15-min code**: Focused code card with Copy, live countdown, and Revoke.
  - **New group room**: Room name + multi-select friend checklist + optional `@Ino` toggle.
  - **Unfriend confirm (`ConfirmSheet`, 460 wide)**: Explains that encrypted DM history stays locally while future messages stop; danger primary `"Remove friend"`.

## 16. Copy in the interface

Voice is in `voice-profile.md`; Ino's own strings are in `packages/ui/lib/src/copy/ino_copy.dart` with the deck at `copy/ino-copy.md`. The mechanics:

- Sentence case. Full stops at the end of sentences, none on buttons, labels or titles.
- Name real things: the app, the model, the record, the number, the date. "Salesforce stopped answering after 12 of 14 changes. The other 2 didn't go through."
- Errors: what happened, what didn't, one next step. "You're out of credits, so I stopped halfway. Add credits and I'll finish this." Reassure with "Nothing changed." when that's true.
- Ino speaks as "I". The OS and Settings speak about the thing ("Invoice Check installed.").
- Buttons: a verb that says the result. Counts go in the label ("Apply 3 changes").
- Status words: Needs you, Working, Syncing, Saving, Saved, Done, Off, Not saved.
- Help lines say what the setting does in one line, no marketing.
- Placeholders say what to type: "Ask anything.", "Search or ask anything…", "6-digit code".
- Menu paths use "›": Settings › Apps › Ino › Memory.
- Shortcuts as symbols with two spaces before them: "Search  ⌘K".
- Separators in meta lines: "  ·  " (space, middle dot, space).
- Banned words from the voice profile apply everywhere, including placeholder and demo text.
- Never "agent" on main screens. Technical words only in AI models and API keys.

## 17. Accessibility

- Contrast: body text at least 4.5:1, large text and meaningful graphics (chart series, borders of inputs, icons that carry meaning) at least 3:1, in both modes.
- Never colour alone: every status has an icon and a word.
- Hit areas at least 28 × 28 (bar, icon buttons), 32 for rows.
- Every overlay closes with `Esc`. Every list works with arrow keys and `↵`.
- Ino works without a mouse (§1.11, §14.8). Menus take `↑` `↓` `↵` `Esc` and give focus back when they close.
- Focus is visible on every input (accent border plus ring), and the keyboard selection on every card (§14.8).
- Reduced motion turns off all loops.
- Window controls and icon-only buttons have semantic labels and hints.
- Tabular figures keep changing numbers from jumping.

## 18. Anti-patterns

- Monospace text, anywhere.
- Colour dots for status.
- A second accent colour, gradients, purple, photo wallpaper, desktop icons.
- Raw hex in widgets. New colour, radius, shadow or duration values that aren't tokens.
- Type sizes outside §3.2.
- A form inside chat. A card without its source app. A card with two primary buttons.
- Unlabelled icon buttons, unlabelled chips, decorative controls.
- Rows that mix different kinds of things without a kind label.
- Hover as the only way to reach an important action.
- "OK", "Submit", "Confirm", "Learn more" as button labels.
- Timestamps on every message.
- The IntoChat logo as the launcher or as Ino's icon.
- A page-level Save button in Settings.
- Toasting twice for one save (inline save plus a toast).
- Copying a private widget into a second file instead of moving it to `packages/ui` or `settings_widgets.dart`.

## 19. Pre-delivery checklist

Before a round ships:

1. Light and dark mode both checked on every new screen and card.
2. Cream, Sand and Ink desktop tones checked for anything drawn on the desktop.
3. 1440 × 900, 1280 × 800 and 1920 × 1080 checked; focus mode below 1024 × 640 still works.
4. Every state of every new component exists and is reachable in the prototype or the Widgetbook: pending, working, loading, empty, error, answered, rejected, disabled, off, long content.
5. No raw hex, radius, shadow or duration outside `tokens.dart` (search the diff for `Color(0x`, `BorderRadius.circular(`, `milliseconds:`).
6. Only Inter and Inter Display, only sizes from §3.2, tabular figures on numbers.
7. Status shown with icon plus word, never colour alone.
8. Every icon-only button has a hint; every overlay closes on `Esc`.
9. Button labels are outcome verbs; one primary per view or card; primary last in footers and card action rows.
10. Copy checked against `voice-profile.md` and §16, banned words scanned.
11. Shared widgets reused; anything built twice moved into `packages/ui` or `settings_widgets.dart`.
12. Reduced motion checked.
13. This file updated in the same commit when a pattern is new or changed.

## 20. Known deviations and clean-up backlog

Found while writing this file on 2026-10-26. Each line is a proposed fix; the canonical choice in brackets needs Jeff's OK before it becomes a rule.

### Tokens to add

- **Overlay fills**: `hoverFill` and `selectedFill` are now unified in `packages/ui/lib/src/tokens.dart:558-561`, while bar hover remains hard-coded in `bar.dart:141`. Promote to `IcColors` tokens (`hover`, `selected`). [Two strengths: hover 4% / 8%, selected 7% / 12%; bar hover folds into hover.]
- **Toast action blue** `#8FB0FF` (`overlays.dart:695`). Add `accentOnInk`.
- **Window control glyph** `#17140F` at 70% (`window_frame.dart:344`), palette switch thumb `#FFFFFF` (`palette.dart:837`), QR code colours (`profile_app.dart:917`, `:931`), PDF page colour in dark mode (`quick_view.dart:124`), preview label (`general.dart:132`), VISA badge text (`billing.dart:75`).
- **Transparent** written as `Color(0x00000000)` in 41 places. Define it once (`IcColors.none`).
- **Spacing**: add an `IcSpace` scale with the values in §4.1.
- **Blur**: `IcBlur.chrome = 30`, `IcBlur.bar = 16`.
- **Loops and holds**: spinner 900, pulse 1400, skeleton 1100, typing 1000, flash hold 1400 and out 900, install flash 2400, hint delay 350, double-click 350, as `IcMotion` constants.
- **Radii outside the scale**: chart tops 4, swatch 2, storage bar 3, rename field 4, thumbnails 3 and 4, skeleton rows 4 and 5, dock indicator 1 (palette key caps now use `IcKeyCap.flat` with `IcRadius.xs`). [Rename to `xs`; chart tops stay 4 as a named `IcRadius.bar`; the rest to `xs` or `pill`.]

### Inconsistencies to settle

- **Button order in cards**: primary first in Approval, Save to, File conflict and File saved; primary last in Secret, Remember, App install and Change preview. [Primary last, like sheets.]
- **Selected state**: solid `accent` in Settings nav and Files list and sidebar; `accentTint` with a border in Files grid, Apps grid and pickers; card-style in Ino session rows. [Keep the three on purpose: solid for navigation lists, tint for tiles and pickers, card-style for Ino tabs. Written into §9.]
- **Sidebars**: Settings 248 with 34 rows, `sm`, 14 labels, 16 icons; Files 216 with 28 rows, `xs`, 13 labels, 15 icons; Ino 264 with 32 rows, `sm`, 13 labels, 15 icons. [One sidebar row widget at 32 high, `sm`, 13 / 500, icon 15; Settings keeps 34 because its rows carry a second line in search.]
- **Section labels**: Files sidebar 11 / 700, `GroupLabel` 11.5 / 700, Ino and popovers 12 / 600 sentence case. [Sidebars and popovers 12 / 600 sentence case; page group labels 11.5 / 700 UPPERCASE.]
- **Hover systems**: Settings swaps fills, Files and the shell use alpha overlays. [Keep both, as in §2.8: overlays on mixed surfaces, swaps inside panels.]
- **Clickable row padding**: 14 in Connections, 13 in Apps, 12 in Team and Memory. [14 × 13 everywhere.]
- **Fixed row heights**: 32, 34, 44, 46, 52 for list rows of similar weight. [32 compact, 44 table, 52 rich rows; keyboard list moves from 46 to 44.]
- **Row label sizes**: 15 / 600 in setting rows, 14 / 600 in drag rows, pickers and service tiles. [15 / 600 when the row has a help line, 14 / 600 when it doesn't.]
- **Empty panel text**: 14 almost everywhere, 13.5 in Settings › Files. [14.]
- **Panels and cards**: Settings panel has a hairline and no shadow; Billing balance card has `borderInput` and `sm`. [Balance card to hairline and no shadow, unless it's meant to stand out.]
- **Banner**: private in Apps, copied inline in Connections with different margins. Move to `settings_widgets.dart`.
- **Group label style** copied in `more.dart:207`. Use `GroupLabel`.
- **Inline save** re-implemented in `keys.dart:500` without the Saved state. Use `IcInlineSave`.
- **Profile header** built by hand with a 4px gap instead of `SectionHeader` (6px). Use `SectionHeader`.
- **Profile name** confirms twice (inline save plus toast). Drop the toast.
- **Content widths**: Settings 860 left aligned, Profile 760 centred. [Keep: Settings is a two-pane window, Profile is a single page.]
- **Sheet padding**: 24 around sheets in Settings, 20 in Files and Profile. [24.]
- **Table padding**: header and rows 18, footer 14. [18.]
- **VISA badge** uses 10.5 / 800 (`billing.dart:75`), below the scale. [11 / 700.]
- **Display text via `IcType.text`**: share page name 28 / 800 and gone title 24 / 800 (`share_landing.dart:123`, `:262`). Use `IcType.heading`.
- **Tooltip timing**: bar tooltips show at once, others after 350 ms. [Keep: the bar is a dense strip people scan.]
- **Tooltip width** guessed from the label length (`overlays.dart:26`). Measure the text.
- **Hard-coded email** "jeff@nordlys.no" in the Danger Zone confirm (`more.dart`). Use the store.
- **Canvas** (SPEC §7) isn't built; §13.4 describes the look to build to.

## 21. UI Kit v2, Navigation, Transitions & Motion Contracts

Added alongside the IntoChat OS UI/UX Redesign (`intochat-ui-kit.figcraft` v2, `figcraft_tokens.g.dart`, `IntoChat.OS.UI`, and `ui/lib/src/primitives`).

### 21.1 UI Kit v2 Primitives
Every v2 primitive implements all 8 states (`Default`, `Hover`, `Focus`, `Active`, `Disabled`, `Loading`, `Error`, `Empty`) in Light & Dark modes across all 7 OS presets (`WarmPaper`, `FluentAcrylic`, `SpatialGlass`, `FluentWarmMica`, `LinearCarbon`, `CyberSynaptic`, `NordicTactical`):
- **`SplitPane` (`UiSplitPane`)**: Resizable two-pane layout with `SidebarCollapsible`, min/max drag clamp, and persisted extent key.
- **`MasterDetail` (`UiMasterDetail`)**: Responsive master-detail (`masterWidth: 348` desktop, collapses below `720px`), integrated search/filter bar, empty-detail state, and `OverflowSafeActionRow` header slot.
- **`AdaptiveToolbar` (`UiAdaptiveToolbar`)**: Title/subtitle slot paired with overflow-protected trailing actions.
- **`OverflowSafeActionRow` (`ActionRowNode` / `UiOverflowSafeActionRow`)**: Guarantees zero ellipsis clipping on button labels (`"Uninstall"`, `"Re-verify"`, `"Configure"`). Trailing secondary actions spill cleanly into a `"More"` `UiMenu` (`···`).
- **`ErrorBoundaryCard` (`ErrorBoundaryNode` / `UiErrorBoundaryCard`)**: Replaces raw inline red error boxes with plain-English `FriendlyError` summary, scrollable technical Details dialog, and a working Retry CTA.
- **`CodeFeatureBlock` (`CodeBlockNode` / `UiCodeFeatureBlock`)**: Renders `.feature` Gherkin specs and C# `ISkill` scripts using **`UiType.codeStyle(...)` (`Inter` + `FontFeature.tabularFigures()`)** — NEVER `JetBrainsMono` and NEVER `"mono": true` — with semantic keyword highlighting, tabular line numbers, and copy action.
- **`MetricTile` (`UiMetricTile`)**: Tabular KPI value, delta pill, optional sparkline, and threshold status.
- **`MasteryBadge` (`UiMasteryBadge`)**: Certifies `.intochatskill` evaluation outcomes (`Pass@1 100%`, `ECE`, `BDD Verified`, `Inhibited -1.0f`, `Mastered`).
- **`VaultCustodyPrompt` (`UiVaultCustodyPrompt`)**: Tactile `pin-vault` secret slot showing hardware-sealed status chip, masked secret, HTTP 428 claim prompt, and Seal/Unlock CTA.
- **`LottieMotionSlot` (`LottieNode` / `UiLottie`)**: Declarative Lottie animation slot with deterministic fallback to static SVG/Lucide `FallbackIcon` under reduced motion.

### 21.2 `INavigation`
Unified cross-surface navigation (`os.nav.to`, `os.nav.back`, `os.nav.split`, `os.nav.focus`, `os.nav.deeplink`) with a unified history stack (`maxDepth: 64`), departure guard (`ui.navigate-from`), and global keyboard bindings: `⌘[` / `Alt+Left` (back), `⌘]` / `Alt+Right` (forward), `⌘K` / `Ctrl+K` (Command Palette), and `Esc` (deterministic topmost overlay dismissal).

### 21.3 `ITransitions`
Standardized transition contracts (`TransitionSpec`, `ViewTransition.HeroMorph = "hero-morph"`, `os.transition.morph`) for `UiSharedAxisTransition`, `UiFadeThroughTransition`, and `UiHeroShellWrapper`. `UiMotion.effectiveDuration` collapses all durations to `Duration.zero` when reduced motion is active.

### 21.4 `IMotion` & Asset Library
- **Lottie (`ui/assets/lottie/`)**: `ino_thinking.json`, `ino_listening.json`, `ino_speaking.json`, `status_success.json`, `loading_orbit.json`, `empty_brain.json`, `skill_mastery.json`, `vault_lock.json`, `brain_resonance.json` (`v: "5.7.4"`, 60fps, `< 50 KB`).
- **Custom Vector Icons (`ui/assets/icons/`)**: `os_badge_*`, `gi_neuron_glyph`, `gi_skill_bundle`, `gi_mastery_seal`, `gi_inhibition_link`, `pin_vault_shield`, `resonance_wave`, `lan_mesh_node`, `studio_gridcraft`, `studio_artcraft`.
- **Illustrations (`ui/assets/illustrations/`)**: `empty_ino_brain`, `empty_marketplace`, `empty_files`, `empty_vault`, `onboarding_gi_compounding`, `error_boundary_calm`.

