# IntoChat OS prototype: spec

Agreed with Jeff on 2026-10-26 (grilling session). Every round builds against this file. Change it only on Jeff's decision, in the same commit as the change.

## 1. What this is

A clickable design prototype of IntoChat OS, the AI-ready operating system. Fake data, no backend. It is the design reference for the real Flutter shell in `intochat/os` (`src/IntoChat.OS.Modules/Google/Flutter/app`), so it uses the same libraries (forui, flutter_chat_ui) and is written so widgets can be lifted into `intochat_os_ui` later.

- Repo: `intochat/design` (private). Local: `Cowork/20 Areas/Muncly Repos/design/`.
- Two Flutter web builds, deployed to private GitHub Pages (org members only) on every push to `main`:
  - `/os/`: the OS prototype (`apps/os`)
  - `/cards/`: the inline card inventory, Widgetbook (`apps/cards`)
- Shared widgets and tokens live in `packages/ui`, used by both builds.
- References (free to adapt to the OS concept): Figma Make [IntoChat user panel](https://www.figma.com/make/ELTE0Ul5ANUdTD9lQigt3D/IntoChat-user-panel) and [IntoChat app (original)](https://www.figma.com/make/qlGn1QynpHjUOs4Sfvlysl/IntoChat-app--original-); prompt pack `Cowork/30 Projects/IntoChat/2026-10-17 figma-make-prompts.md`; tokens `Cowork/30 Projects/IntoChat/2026-10-17 figma-make attachments/tokens.md`.
- Copy follows `Cowork/30 Projects/IntoChat/voice-profile.md`. Plain words on main screens; technical wording only inside AI models and API keys.

## 2. Container

The OS always lives inside a container: a browser tab or a desktop app window. The "screen" is that container and resizes at any time.

- At least 1024 × 640: full desktop. Windows keep their size and are pushed back inside the visible area when the container shrinks.
- Below 1024 wide or 640 tall: focus mode. Every window is zoomed, one visible at a time, switching through the Dock or `⌥\``. Unpinned open apps hide behind a "…" in the Dock.
- Below 480 wide: one message, "Make this window wider to use IntoChat OS."
- Designed at 1440 × 900, checked at 1280 × 800 and 1920 × 1080.
- Shortcuts stay web-safe so they work in a browser and a desktop window.

## 3. Look

- IntoChat v2 tokens (colour, radius, shadow, spacing, motion) as the base. Warm palette, dark mode warm brown-black, no gradients, no purple.
- Font: Inter everywhere (Display cut for headings). No mono font anywhere. Numbers use tabular figures. Schibsted Grotesk only inside the IntoChat wordmark/logo.
- OS layer on top of the tokens:
  - Desktop: plain warm background, tone Cream / Sand / Ink (Settings, Desktop & Dock). No photo wallpaper, no desktop icons. First visit shows a centred hint "Press / to search or ask anything".
  - Bar and palette: translucent `surface-card` with background blur.
  - Windows: cards, radius 14. Focused window `xl` shadow and a high-contrast title bar; windows behind get `lg`.
- Keep contrast high: visible edges, firm secondary buttons. Do not flatten.
- Light and dark modes (Light / Dark / Auto).
- App icons: rounded-square tiles (radius 22% of size), ink or cream background, one Lucide glyph in 2px stroke, blue accent on one detail only. Ino (the chat app) = messages glyph on an ink tile (not the IntoChat logo, Jeff 2026-10-26). Settings = gear, Files = folder, Sheets = grid. Third-party apps (Salesforce) use their real logo on a white tile.

## 4. Bar

32px high, full width at the bottom, fixed height (not user-adjustable).

- Left: launcher button with the command symbol (⌘), opens the palette. Not the IntoChat logo (Jeff 2026-10-26).
- Middle: Dock. Pinned apps always shown, 2px dot under open apps, unpinned open apps after a divider. 18px icons in 28px hit areas, 8px gaps. Hover = gentle highlight to 22px, no magnification wave. Right-click: Pin / Unpin, App settings, Quit, list of windows. Default Dock (INT-2597): Ino (Unified Messenger), Files, Sheets, Apps, Settings. Standalone `Creator`, `Engineer`, `Tasks`, and retired `Friends` / `Agent` apps are NOT pinned in `defaultDock`; all 5 messaging modes live inside Ino's unified 264px Arc Messenger, and Friend Codes / Roster / Connection Permissions live in `Settings > People & Team`. The 3D Brain Graph remains opt-in `DevUI`.
- Right, from the right edge inward:
  1. Clock `14:32` (tabular). Click: small calendar popover.
  2. Tokens: live count across open sessions today, e.g. `48.2k`. Click: per-session breakdown, today vs this month, cost in credits, link to Settings > Billing.
  3. Running apps & tasks: background apps without an interface (e.g. Salesforce mid-sync with a spinning loader) plus active Ino session tasks (working, waiting, done, failed). Click: Job progress popover with 6px pill progress bars, click-to-open session rows, and link to its app page.
  4. Notifications: bell with count. Click: panel of pending approvals, failed jobs, mentions; each opens its session.
- Widgets are chosen and ordered in Settings > Desktop & Dock. Clock and Notifications can't be removed. Extra widgets: Connection status, Credits left, Sync (Files, see §12).
- Each app shows in exactly one place: windowed apps in the Dock, interface-less running apps on the right.

## 5. Palette (launcher and search are one thing)

Raycast-style, centred on screen, translucent.

- Open: `/` when no text field has focus; `⌘K` (Ctrl+K) from anywhere. Also the launcher button.
- Empty field: quick access rows Profile and Settings at the top, then Suggestions (recent sessions and apps).
- Results, grouped, max 4 per group, `↓` shows more in a group:
  1. Top hit (larger row)
  2. Sessions (open, pinned, History with an archive glyph)
  3. Apps (with interface: `↵` launches; without: `↵` opens its page in Settings > Apps)
  4. Settings rows (individual rows; toggles work in place, e.g. "dark" finds Theme)
  5. Files (name and path across every location, see §12): `↵` opens it selected in Files, `⇧↵` attaches it to a session through the session picker
  6. Commands (New session, Install app, Clear open sessions, Switch theme, Lock)
  7. Ask Ino: "<text>" as the last row; it moves to the top when nothing else matches
- Each row shows its kind on the right (Session, App, Setting, File, Command).
- Footer: primary action with `↵`, Actions with `⌘.`. Actions: Pin, Open in new window, Rename, Archive, Copy link.
- `⌘↵` always asks Ino. Asking opens a new session in Ino (last focused Ino window) with the text sent.
- Pasting an app link (`https://intochat.io/a/owner/app` or just `owner/app`) makes "Install <app>" the top hit; `↵` opens the Apps window at the install review. An installed app's link shows the app itself; a link to no app shows "Install from this link", which opens the sheet with its error. App rows' Actions: Pin to Dock, App settings, Copy share link.

## 6. Windows

- macOS-like. Title bar controls on the left: close, minimise (into its Dock icon), zoom (fills the screen above the bar). Double-click title bar = zoom.
- Drag to move, resize from edges and corners, minimum 640 × 420.
- Settings opens zoomed.
- Position and size remembered per app across reloads.
- Closing the last Ino window doesn't quit Ino while sessions are working.
- `⌥\`` cycles all windows of all apps, most recently used first, with a thumbnail overlay while `⌥` is held. `⌥1…9` jump to Dock apps.

## 7. Ino, the Unified 264px Arc Messenger (deeply integrated)

The unified messenger app is called **Ino** (decided with Vlad 2026-10-22, kept by Jeff 2026-10-26, expanded in Master Blueprint Track B / INT-2597 on 2026-11-27): the preinstalled assistant and communications shell. It is an app like any other (System badge in Settings > Apps, can't be turned off or uninstalled). Its deep integration shows in the palette (Ask Ino), in inline cards from other apps, and across all 5 unified messenger modes.

Persistent **264px Arc left sidebar** (collapses cleanly below 720px window width):

1. **Favourites**: tile grid of up to 8 tiles covering `@Ino`, favorite Custom Specialist Bots, and close Friends (with unread count / online indicators and Lucide status icons).
2. **Pinned**: pinned sessions, drag to reorder, rename inline.
3. **Squads & Projects**: expandable project and squad folders (one level), drag to reorder, rename inline.
4. **People & Rooms**: 1:1 Friend DMs and Multi-Human Group Rooms with unread badges and `lock` (`CrossBrainShared · E2EE`) indicators.
5. **+ New** split menu: `New chat`, `New squad`, `New room / DM`, and `New specialist` (which opens the **`+ New Specialist / Import SKILL.md`** creation sheet).
6. **Today** (Open): today's unpinned sessions as tabs, with "Clear" (moves all to History in one go). A tab keeps its place when clicked; new, restored and unpinned sessions go on top (Arc behaviour, Jeff 2026-10-26).
7. **History** row pinned at the bottom: full archive, searchable, restorable, also in the palette.

### Unified Messenger Modes & Immutable `ThreadTrustPosture` (INT-2597)

Every thread carries an immutable **`ThreadTrustPosture`** badge in its 52px header — **`OwnerTrusted`** (`shieldCheck` icon) vs **`CrossBrainShared · E2EE`** (`lock` icon) — so the user can never confuse private owner-scoped automation with cross-brain encrypted messaging:

1. **Mode 1 — Direct `@Ino` (`OwnerTrusted`)**: Personal assistant stream with live `VoiceClipCard`, multimodal attachments, Plane 1 live mini-app / artifact cards, and right `SplitPane` Drawer (`Preview | PR Diff | Logs`).
2. **Mode 2 — Custom `@Specialist Bot` (`OwnerTrusted`)**: Dedicated specialist threads (e.g. `@CodeReviewer`, `@ProductStrategist`) displaying `OwnerTrusted · Custom Bot`, allowed tool/contract scope, and isolated `memory/bots/{handle}` storage. Created or imported via **`+ New Specialist / Import SKILL.md`** (name, `@handle`, instructions, `SKILL.md` import/paste, allowed contracts/tools checkboxes, isolated `memory/bots/{handle}` indicator).
3. **Mode 3 — Orca-Style Squad Room (`OwnerTrusted`)**: Multi-agent coordination room with unmistakable `OwnerTrusted · Squad` header badge, seated participant chips (`@Ino` Lead + `@Architect`, `@Coder`, `@QA`), composer **`@mention` autocomplete pills** (filterable popup inserting styled `@mention` pills into composer and sent messages), inline **`JobCard`** parallel worker progress cards, docked **`ChoiceCard`** (`1..9` shortcuts + `Chat about this`), and a **Squad Plan (Kanban / Checklist) tab** in the right `SplitPane` Drawer alongside `Preview | PR Diff | Logs`.
4. **Mode 4 — 1:1 Friend DM (`CrossBrainShared · E2EE`)**: End-to-end encrypted direct message with unmistakable `CrossBrainShared · E2EE` lock badge, playable **`VoiceClipCard`**, image/file attachments, inline reply quotes & reply action, interactive emoji reaction pills (+ add reaction), and unread badge handling.
5. **Mode 5 — Multi-Human + Room-Safe `@Bot` Group Room (`CrossBrainShared · E2EE`)**: Encrypted group room with unmistakable `CrossBrainShared · E2EE` lock badge AND **`@Ino · Room only`** policy pill, speaker-attributed left/right bubbles (right-aligned for self, left-aligned with avatar + name for friends and `@Ino · Room only`), and a live interactive **`Pinned Apps` tab** in the right `SplitPane` Drawer usable by both host and guests without exposing private host memory.

- Closing a session never deletes it, it moves to History.
- Session status is shown with icons, not colour dots: a raised hand (`hand`) when the session needs your response, a spinning loader (`loaderCircle`) while it works, a check (`check`) when a task finishes, and a warning triangle (`triangleAlert`) when a task fails (Jeff 2026-10-26, extended Item #350).
- Switching sessions is instant: no fade or scroll jump for existing messages.
- Unpinned open sessions auto-archive after 24h unused (Settings > Apps > Ino: 12h / 24h / 7d / 30d / Never). A session still working (waiting for approval, running a job) never auto-archives.
- No split view. Drag a tab out or "Open in new window" to get another Ino window; windows share the sidebar data.
- The Ino input keeps `/` for session commands: `/scenario`, `/new`, `/rename <name>`, `/pin`, `/menu` (Favourites, folders, new window, History), `/copy` (Ino's last answer), `/history`, `/model`, `/clear`.
- Model picker per session (Auto / Anthropic / OpenAI / Grok / DeepSeek / Local), from the Make work.

### Keyboard (hard rule, Jeff 2026-10-27)

Everything in Ino works without a mouse. This is a rule for every widget, now and later: a card or control that can't be reached, answered and corrected from the keyboard is not done.

- **A waiting card replaces the cursor.** When a card waits for your answer (Choice, Approval, Change preview, Draft, Remember this?, App install, Credential request, Save-to picker, two file versions), it takes the composer's place, like a console prompt. Its answers are a numbered list; `↑` `↓` move, `↵` or the number picks. The last option is always **Chat about this** (also `Esc`): the composer comes back, the card stays in the session waiting, and a line above the composer says what waits with "↑ to answer". Where the card was asked the session shows "Answer below". Typing while the card is docked also chats about it. Several waiting cards dock one at a time, oldest first. A card that arrives while you are typing waits beside the composer instead of taking it.
- **Pre-filled values are stops in the same list.** Select one with `↑`, `↵` to correct it, `↵` to keep it (`⌘↵` for a multi-line text), `Esc` to drop the change. The selection then comes back to the first answer, so `↵` approves.
- **Cards that only show something** (Record, Table preview, Chart, Job progress, File cards, error lines, answered lines) stay in the session. `↑` from an empty composer walks up through them, `↓` comes back down, `Esc` or typing goes back to the composer. Their buttons, links, column heads ("sort"), Show all and the chart (`←` `→` through the points) are all stops.
- **Ino's replies** are stops too: `↑` reaches Copy and Retry under any reply (they show on hover or when selected). Retry answers the message before it again.
- **Composer**: `↑` or `Tab` on an empty composer goes to the waiting card, or up through the attached files and then the session; `Esc` stops a running job ("Esc to stop" shows above the composer); `Backspace` on an empty composer removes the last attached file. Attaching is the `@` file search; the paperclip starts it. Each attached file and its × are stops (`↵` shows the file in Files, or removes it).
- **Sidebar**: `⌥S` puts the keys in the sidebar, on the session you are in. `↑` `↓` move over Favourites, folders, sessions, New session, Clear and History; `↵` opens (a folder opens or closes); `←` `→` close and open a folder; `F2` renames; `⇧↑` `⇧↓` move a session within its section; `⌫` moves it to History; `⌘.` opens its menu (Favourites, pin, folders, new window, rename, History); `Esc`, `Tab` or typing goes back to the composer. Opening a session also goes back to the composer.
- **Window**: `⌥N` new session, `⌥[` `⌥]` previous and next session in sidebar order, `⌥\` sidebar, `⌥H` History (`↑` `↓` `↵` there, `Esc` clears the search, then closes it). Menus take `↑` `↓` `↵` `Esc`. Bringing an Ino window to the front puts the keys in its composer (or its docked card).
- **Screen readers** hear every stop as a button, and which one the selection is on; a card that docks is announced ("Ino needs your answer: …").
- Shortcuts stay web-safe (§2). Settings > Keyboard lists them all.

### In-chat apps

- Inline cards sit in the message stream (flutter_chat_ui custom messages); a card waiting for your answer docks in place of the composer until you answer (see Keyboard above). Once answered they collapse to a one-line result ("Approved by Jeff, 14:32").
- **Canvas / Inline Live App & Artifact Preview Drawer** (Item #350): bigger apps and live artifacts (mini-apps, spreadsheets, interactive tools) open as a right-side split drawer inside Ino (~55–60% width at `>=1024px`, collapsing to a slide-over sheet with a scrim in `<1024px` focus mode).
  - **48px drawer header** (`surfaceCard`, 1px `borderHairline`): artifact title, live status chip (`WorkingSpinner` Building / `check` Ready / `triangleAlert` Error — icons, never colour dots), `Preview | Diff | Logs` `IcSegmented` switch, primary **`Pin as App`** button (opens an `AppInstallCard` / install consent review), plus Pop-out and Close `IcIconBtn` controls.
  - **Dismissible `28px` active context chip** (`accentTint` fill, `accent` border) above the composer (`Editing: <artifact>`): while active, plain follow-up messages iterate directly on the open artifact without magic `"change <alias>: ..."` prefixes.
- **Orca-style Task & Multi-Option Ask Cards** (Item #350): multi-option `ChoiceCard` docks in place of the composer (`1..N`, `↑/↓`, `↵`, with **"Chat about this"** / `Esc` always last) and collapses to a 1-line `CardResult` when answered. Live `JobCard` task progress stays in-stream with a step checklist, 6px pill progress bar, and `Stop` / `Open artifact` / `Retry` actions, mirrored in the Bar status popover and Ino sidebar status icons.
- **Multimodal Composer — Voice-Note Clips & Attachments** (Item #350): left-to-right (`DESIGN.md` §13.3): `[+] Attach` (`38×38` `paperclip` button + `@` file trigger showing `28px` removable file/image chips above the field) → multiline field → Model pill → Mic control (tap to record a voice-note clip with an inline waveform bar, tabular timer `0:14`, `Send clip` / `Transcribe to draft` / `Cancel`) → Co-Presence Voice HUD toggle (inline listening bar with Mute & End) → Send. Recorded clips render in-stream as a **`VoiceClipCard`** (Play/Pause `IcIconBtn`, waveform progress bars in `accent` played / `borderInput` unplayed, tabular duration, and an expandable 1-line `13px textMuted` auto-transcript).
- Rule: chat never asks the user to fill in forms. It pre-fills everything it can; the user corrects values in place inside Approval or Change preview cards, then approves.
- **Install by pasting a link** (round 5a): paste an app link (or `owner/app`) into a session and Ino answers with an App install card: icon, name, handle, version, publisher, what it does, the connections it works through. Review and install opens the same review in the Apps window (§8), so you always see what it may do before it installs; Not now collapses the card. Once installed the card collapses to "<app> installed" and Ino says it is ready. A link to an app you already have shows Open app page; a link to no app says so.
- **Credentials asked in chat** (round 5a): Ino never takes a password, token or key in a message. It shows a Credential request card ("I need your Sveve API key", why, where to find it) with Enter it securely and Skip. Enter it securely opens the **secure window**, a separate small window (not an app) with a dark band "Only you see this window. Ino and the session never see what you type.", the field, and Save. The value goes to Settings > Variables and secrets (or API keys for a model provider key), marked "Added by Ino, in session …". The card collapses to "<name> saved, in Variables and secrets, never in this session". Closing the window cancels; the card goes back to waiting.
- **Empty states and errors** (round 5b, INT-20): every string Ino shows on its own lives in one strings file, `packages/ui/lib/src/copy/ino_copy.dart`, with the copy deck `copy/ino-copy.md` generated from it (`python3 scripts/copy_deck.py`). The build ports the strings as they are. An error is one line in the session (Error line): icon, what happened, what didn't, and one action (Try again, Replace key, Add credits, Sign in again, Turn on, Install app…). While Ino keeps trying (offline, provider busy) it shows a spinner on an amber line instead of red. 16 errors; palette command "Show every error" opens them all in one session.
- **First run with no model** (round 5a): a "Welcome to Ino" session. Ino greets without a model line and asks with a Choice card "How should Ino run?": IntoChat Cloud (pay as you go from prepaid credits; no starting credit is promised until Billing has one, Jeff 2026-10-26), My own API key (which provider, then a Credential request and the secure window; the key lands in API keys), On this computer (Job progress: find Ollama, load the model, test). The reply after it names the model it now uses. Skipping the key asks again. The composer stays open (Jeff 2026-10-26): a message sent before a model is picked shows at once, Ino says "Got it. I’ll answer that as soon as you pick how I run." and answers it right after the choice. In the prototype: palette command "Show first run".

### Card inventory

Widgetbook build `/cards/`. Every card has every state (pending, answered, rejected, error, loading), light and dark, adjustable content (long titles, many rows). The OS uses the same widgets.

Round one cards:

| Card | Provided by |
|---|---|
| Approval (with editable pre-filled values) | Approvals app |
| Record card | Salesforce app |
| Choice | Ino (system, any app can use it) |
| Job progress | Ino (system, any app can use it) |
| App install (round 5a) | Ino |
| Credential request (round 5a) | Ino |
| Error line (round 5b) | Ino |
| Remember this? (round 6) | Ino |
| Change preview (round 5c) | Ino, shown under the app that makes the change (Salesforce) |
| Table preview (round 5c) | Ino, shown under the app the rows come from |
| Chart (round 5c) | Ino, shown under the app the numbers come from |
| Voice clip (Item #350) | Ino / Friends (`VoiceClipCard`: play/pause, waveform progress, tabular duration, expandable transcript) |

Never: quick form.

Round two cards (5c):
- **Change preview**: one record, a row per field with Now (struck through, or "Empty") and After. After is pre-filled; click it to correct in place (corrected values turn accent). Fields that follow from others (Stage, Probability) are read-only. Cancel / Apply N changes; Saving with a spinner; Applied collapses to "Updated <record>, N changes in <system>, by Jeff 14:40" and opens read-only; Not saved shows the system's reason and Try again.
- **Table preview**: title, "N rows from <system>", header on a sunk band, numbers right aligned in tabular figures, 6 rows then "Show all N", Download CSV and Open in Sheets. Click a column head to sort every row inside the card (Jeff 2026-10-26): numbers and dates biggest first, text A to Z, a second click reverses, a third goes back to Ino's order; an arrow marks the sorted column. Filtering, grouping and charts stay in Sheets. Loading shows grey bars; empty and error say what happened in one line.
- **Chart**: one series in the accent colour (validated against both surfaces), title names it so there is no legend. Columns at most 24px wide with 4px rounded tops on one baseline, or a 2px line with a 10% wash and an end dot. Hairline grid on clean ticks (€0 / €200K / €400K); only the highest and the latest value carry a label; hover any mark for its full value; Show as table; Open in Sheets. Never two y-axes. **Comparing two series** (round 8, this period against the same period last year): the earlier series is context, so it draws in warm grey (`chartContext`, 3:1 on the card in both modes) and the current one stays in the accent. Columns go in pairs, last year left, 2px apart, 16px wide at most; as a line, last year is dashed with no wash and the current line keeps its end dot, with both series named at their ends. A legend under the title (swatch + name) appears only when there are two series. The tooltip shows both values and the change ("+19% on 2025"); the table adds a column per series and a Change column. Same one y-axis from 0. Three or more series are not a card: Ino opens them in Sheets. In the prototype: ask Ino "chart won per month compared with last year" (add "line" for the line).
- In the prototype: "Which accounts had no activity in 60 days?", "Chart won deals by month" (add "as a line"), "Mark Havbris pilot as won".

## 8. Apps

| App | Handle | Interface | Notes |
|---|---|---|---|
| Ino | `intochat/ino` | yes, built | System, the chat app (with inline artifact drawer & task cards) |
| Friends | `intochat/friends` | yes, built | System, 2-pane Direct Messages & Group Rooms with `@Ino · Room only` (§13) |
| Apps | `intochat/apps` | yes, built | System, every installed app (round 4b) |
| Settings | `intochat/settings` | yes, built | System |
| Files | `intochat/files` | yes, round 5 | System, the file explorer (§12) |
| Sheets | `intochat/sheets` | placeholder window | the canvas app for spreadsheets |
| Salesforce | `intochat/salesforce` | none | Record card, Job progress for syncs, processes like "Update close dates" |
| Approvals | `intochat/approvals` | none | Approval card, who approves what |
| Morning Brief | `jeff/morning-brief` | none | daily process at 08:00, posts into a session; made by Jeff, so it shows an own app |
| Invoice Check | `kari/invoice-check` | none | not installed at first: the install-by-link demo (Fiken + Google Workspace) |

Apps without an interface are mostly invoked inside chat sessions (cards, processes). They have no Dock icon and can't be launched; they are reached through the Apps window, Settings > Apps, the palette and the bar. Every app has a handle `owner/app`, a publisher (who made it) and a version, kept apart as in the INT-52 manifest.

Default Dock (INT-2597): Ino (Unified Messenger), Files, Sheets, Apps, Settings (`⌥1` = Ino, `⌥2` = Files, `⌥3` = Sheets, `⌥4` = Apps, `⌥5` = Settings). Standalone `Creator`, `Engineer`, `Tasks`, and retired `Friends` / `Agent` apps are NOT pinned in `defaultDock`; all 5 messaging modes live inside Ino's unified 264px Arc Messenger, and Friend Codes / Roster / Connection Permissions live in `Settings > People & Team`. The 3D Brain Graph remains opt-in `DevUI` (reachable from Apps or the palette, never pinned by default).

**Apps window** (Jeff 2026-10-26: its own app, like the Applications folder on a Mac). One place that shows every installed app, opens it, and installs a new one. It never shows app pages; those live only in Settings > Apps.

- System app, cream tile with the layout-grid glyph, opens at 900 × 660 (not zoomed).
- Toolbar: app count, search field, **Install app**.
- Grid of 64px icons with the name and one line under each, in two groups: **With a window** and **Background** ("They work inside your sessions"). Ino first, then by name. The line under the name is the publisher (System for system apps), or the status: raised hand + "Needs you", spinner + "Syncing"/"Working", "Off" with the icon dimmed.
- Click selects, double-click or `↵` opens, `←` `→` move the selection. Opening a background app (or an off app) opens its app page.
- Right-click: Open, Keep in Dock / Remove from Dock (windowed apps), App settings, Copy share link and Uninstall… (not for System apps).
- A search with no match says "No app called "…"" and offers Install app.

**Install by link** (a sheet over the Apps window or Settings > Apps, two steps):

1. Link (Jeff 2026-10-26): the sheet never reads the clipboard by itself, because a browser would ask for permission. Pasting an app link into the palette or Ino opens the sheet with the link filled in and goes straight to step 2. Opened from **Install app**, the field starts empty and focused, with a **Paste** button inside it (the click is what lets the browser read the clipboard). A wrong link says so; an installed app says "<app> is already installed."
2. Allow: icon, handle, version, publisher and what it does; then **It works through**: one row per connection slot in the manifest, with the rights it asks for. A slot reuses an existing connection (select, default the first one; "Add another <service> account" is in the same menu) or shows **Connect <service>** (sign in, pre-filled, as in Connections). Rights the existing connection doesn't allow are crossed out: the app won't get them. Below: the data it works with, the variables it reads, the cards it adds to Ino. "You can narrow this later on its app page."
3. Install (enabled once every slot has a connection) binds the slots, adds the app to its variables, and lands it in the Apps window selected and flashed, with a toast "<app> installed. Open app page". From Settings it opens the app page.

Also from the palette (paste a link, or the Install app command). Install from inside Ino is part of the Ino round (INT-54). Updates and re-consent: see **Updates** below; the signed-out page: see **Share link page** below.

**Share link** (app page > Share, Apps window and palette > Copy share link): `https://intochat.io/a/owner/app`. The sheet shows the link with Copy and says what is shared (the app and its default settings) and what never is (your settings, connections, variables, secrets, data). Anyone with the link installs the app's current version in their own IntoChat and picks their own connections (the link names the app, never a version). System apps have no share link.

**Share link page, signed out** (round 8, INT-52 asked for it; Jeff 2026-10-26 accepted the recommendation): opening the link without being signed in shows a plain web page outside the OS. Top bar: the IntoChat mark and name, Sign in. Then the app tile, "<publisher> shared an app with you", the name, `owner/app · version`, what it does in one sentence; **It works through** with one row per connection slot (service and the rights it asks for, never the sharer's accounts) and "You pick your own accounts when you install it. <first name> never sees them."; **What the link shares** (the app and its default settings; never their settings, connections, variables, secrets or data); **Sign in to install** (primary) and **Create an account**; "After you sign in, IntoChat shows what <app> needs before anything is installed." Signing in lands in IntoChat on the install sheet's Allow step, the same consent as everywhere else. Signed in already: the link skips this page and opens that step directly. **Link gone** (the app was removed or made private): an unlink icon, "This link doesn't work any more", "Its publisher removed <owner/app> or made it private. Ask whoever sent you the link for a new one.", Go to IntoChat. It never says which of the two happened. In the prototype: palette "Show share link page" and "Show a share link that's gone", or open `/os/#/a/kari/invoice-check`.

**Updates** (round 8; Vlad built re-consent on os.test, this is its design; Jeff 2026-10-26 accepted the recommendation): an update that asks for nothing new installs by itself and shows on the app page's Status as "Version 1.1.0, updated by itself yesterday 03:10: it asks for nothing new." with **What's new** (a sheet with the changes). An update that asks for more never installs on its own: the old version keeps running, the app's status becomes raised hand + "Update needs you" (Apps window, Settings › Apps, app page), and the app page shows a banner "Version 1.5.0 asks for more access. 1.4.0 keeps running until you decide." with **Review update**. The update sheet "Update <app> to 1.5.0?": `owner/app · 1.4.0 → 1.5.0 · Made by …`, What's new as bullets, then **It now also needs** with only the additions, in the same rows as the install step: a connection the app already uses lists its rights with the new ones tagged "New: Create"; a new kind of connection gets the slot picker (reuse an existing one or connect a new one); rights a connection doesn't allow are crossed out. "Unchanged: …" names the connections that stay as they are. Footer: "Not now keeps 1.4.0 running.", Not now, Update (enabled once every slot has a connection). Update grants the new rights, the header shows the new version and the toast says "<app> updated to 1.5.0." There's no notification or bar item for a waiting update. In the prototype: Morning Brief 1.5.0 waits (adds Salesforce Read and Google Workspace Create); Approvals 1.1.0 updated by itself.

**On / off and uninstall** (not for System apps): Off keeps everything but the app doesn't run, Ino doesn't offer its cards, a windowed app closes and can't open ("<app> is off. Turn on" toast). Uninstall (confirm sheet) removes it from the Dock, windows, bar, palette and lists, and removes its rights on connections and variables; connections, variables and sessions stay. The toast offers Undo.

## 9. Settings

macOS System Settings style: a window (opens zoomed) with the section list on the left and the content on the right. Row pattern and save rules from the Make work: two-column rows (label + help on the left, control on the right), hairlines between rows, inline Save for text fields, instant save + toast for toggles and selects.

Sections:

1. General (with Appearance: Light / Dark / Auto)
2. Desktop & Dock (pinned apps, bar widgets, desktop tone)
3. Apps
4. Connections
5. Files (roots, synced folders, naming convention; round 5a, see §12)
6. AI models
7. API keys
8. Variables and secrets (values and credentials that apps and Ino use; credentials asked in chat land here)
9. Billing (designed now from the Make work; the cloud tier makes it real)
10. People & Team (24h Friend Codes, `@handle` lookup, Friend Roster / Unfriend, Connection Permissions, plus org Team & Roles)
11. Notifications
12. Keyboard (all shortcuts)
13. Danger zone (last, red label)

**Search** (Jeff 2026-10-26): a search field above the section list. Typing filters to matching rows across every section; picking one opens its section and briefly highlights the row. It uses the same row index as the palette, so both always agree. Picking a Settings row in the palette does the same; toggles in the palette still work in place.

**Sections in detail** (round 4, Jeff 2026-10-26):

- **General:** Appearance (Light / Dark / Auto), Language, Time zone, Date format. Chat options live on Settings > Apps > Ino.
- **Desktop & Dock:** a live preview of the bar at the top. Below it: Dock apps (pin switch, drag to reorder), Bar widgets (switch, drag to reorder; Clock and Notifications show a lock and can't be switched off; the Clock stays at the right edge), Desktop colour. Changes apply to the real bar at once with a toast.
- **Files:** see §12.
- **Connections:** list rows with logo, name and account, the apps that use it, "Used 14:32 by Ino"; a raised hand only when it needs you (e.g. an expired sign-in). A row opens a detail page inside the section (back arrow): sign-in and credentials (Sign in again / Replace), what it allows, apps using it with their rights, recent activity, Disconnect. "+ Add connection" opens a sheet with three steps: pick a service, sign in (pre-filled), what it may do; then Connect. This computer is a connection type.
- **Rights in two layers:** the connection sets the ceiling (Read, Create, Update, Delete, and "Ask me before changing more than N records"). Each app can narrow it on its app page (Access), never exceed it. The lower change limit wins.
- **AI models:** Default model for new sessions; Models shown in the picker (switch per model, by provider, each marked "IntoChat credits" or "Your key"); Local server (address, Test connection, detected models). The monthly spend limit lives only in Billing.
- **API keys:** your IntoChat API key (shown once, Copy, Rotate, Revoke with a typed confirm) and model provider keys (masked, inline Save).
- **Variables and secrets:** values and credentials apps and Ino use for work (e.g. a Fiken token, a mail server password, the VAT number). Variables can be shown; secrets never, only replaced. Each shows who added it ("Ino, in session Invoice check, October"), the apps that use it and when it was last used.
- **Billing:** the full Make billing: credit balance with Add credits, automatic top up, monthly spend limit, payment method, usage table with pages, invoices. The bar's token widget opens it.
- **People & Team** (updated INT-2597; expands Team and permissions):
  - **24h Friend Codes**: interactive **Mint** (generates a copyable 24h tabular code such as `NORD-4821` with expiry countdown — Inter tabular figures, never monospace) and **Redeem** (input + Redeem button that connects the peer and adds them to the Friend Roster and `People & Rooms`).
  - **`@handle` Lookup**: search input to locate a peer by `@handle` (e.g. `@henrik`, `@ingrid`) and send a friend connection / jump straight to an E2EE DM.
  - **Friend Roster & Unfriend**: list of connected E2EE friends with online/verified badge, quick **Message** button (opens their 1:1 DM in Unified Messenger), and **Unfriend** confirmation/removal.
  - **Connection Permissions**: per-friend and default switches controlling DM access, Group Room invites, shared Pinned Apps, and shared Files folders.
  - **Org Team & Roles** (round 7, INT-58): Invite at the top right (email and role, Member or Admin; members start with Read on every connection). The people list: avatar, name and email (an invite shows the address and "Invite sent"), role, last active. Roles explained: Owner (everything incl. billing and deleting the account), Admin (everything the connections allow, not billing or deleting), Member (within the rights on their page). "Ino and apps act as the person who asked": Ino has that person's rights, and an app has its own rights narrowed to theirs. A person page (back arrow): role select (the owner is locked), What they may do = the same per-connection panel as an app's Access (rights switches capped by the connection, own change limit; Admins and the Owner see "Everything each connection allows"), Apps they can use (switches), Remove from Nordlys AS (confirm; their sessions move to the owner). An invite's page has Resend and Cancel invite. Decided (Jeff 2026-10-26): only the Owner and Admins can invite (Members don't see Invite); a person page shows no separate rights for Ino, because "acts as the person who asked" covers it; no Guest role in 0.1.
- **Notifications:** each event with two switches, In IntoChat and Email; quiet hours.
- **Keyboard:** every shortcut, grouped, read only.
- **Danger zone:** Export my data, Delete account (typed confirm).

**Profile** (name, email, password, 2FA, log out other devices) is not a section: it opens from the palette's Profile row as its own window in the same Settings style (Jeff 2026-10-26). Built in round 4c:

- A window 860 × 700, not zoomed, one page (no section list), not an app: it isn't in the Apps window or Settings > Apps, and shows in the Dock only while open. The palette also finds its rows (Name, Email address, Password, Two-step verification with "2fa", Log out other devices, kind "Profile") and opens the window at that row.
- Header: initials avatar (ink circle), name, email · Nordlys AS.
- Personal details: Photo (Upload photo; initials when there is none), First name and Last name (inline Save).
- Sign-in: Email with Change (sheet: new email, then a 6-digit code sent to the new address, then a toast). Password with Change password (sheet: send a code to the current email, enter it, new password with three live rules). People who sign in with Google have no password row; a line under the panel says so.
- Codes are one field ("6-digit code"), not six boxes, so pasting and the browser's one-time-code autofill work. A wrong code keeps the field focused with the code selected.
- Two-step verification: Email code (On; once an authenticator is set up it becomes "Email code as a fallback", a switch, on by default; turning it off asks first and says that only the authenticator or a backup code gets you in then; removing the authenticator turns email codes back on), Authenticator app (Set up: scan a QR or copy the key, enter a code, save 10 backup codes with Copy all / Download .txt and an "I saved these codes" switch; Remove with a confirm), Backup codes (N of 10 left, New codes).
- Devices: each signed-in device with place and last activity, "This device" tagged; Log out others with a confirm. Log out at the bottom.

**Connections** rules (from the 2026-10-22 backlog): every connection is listed with the apps that use it, last used and by whom; installing an app asks for the connections in its manifest (reuse one, or add one for that app); credentials change in one place and update every app; your own computer is one connection type.

**Memory** (round 6, INT-57): Ino's app page has a Memory row with Manage, which opens Settings › Apps › Ino › Memory (back link "Ino"; also the palette row "Ino memory"). The page: Export at the top right; Ask before remembering (on: a "Remember this?" card first; off: Ino remembers and says so in the session); a filter All / About you / Nordlys AS / Preferences and a search field; each memory as one row with its kind and the session it came from ("From “Board pack, November”, 5 days ago"); the session name opens that session in Ino, and a deleted session reads "(deleted)" (Jeff 2026-10-26); memories have no expiry and no folder scope in 0.1, you correct or forget them by hand; click the text to correct it in place; the bin forgets it with an Undo toast; Forget everything with a typed confirm ("forget"). Apps can't read Ino's memory (memory is scoped per user, INT-32). The **Remember this?** card (Ino) shows the memory pre-filled from what you said and its kind; click to correct it; Not now / Remember; it collapses to "Ino will remember this" or "Not remembered". In the prototype: tell Ino "I prefer amounts in NOK in reports" or start with "remember …".

There is no Ino section and no Archived chats section (History in Ino owns that). Ino's settings, including **Memory** (what Ino remembers: list, view, edit, delete, export, confirm before saving), live on Settings > Apps > Ino (Jeff 2026-10-26).

Settings > Apps lists every installed app (Jeff 2026-10-26: each app registers itself here and gets its own settings screen, the app page). Install app at the top right; filter All / With a window / Background with a count; Ino first, then by name. Each row: icon, name (System tag), one line, the kind, and the status (raised hand "Needs you" when a connection it uses needs a new sign-in, spinner while working, "Off", else the last run). A row opens the app page inside the section (back arrow), like a connection page. Each app page (round 4b):

1. Header: big icon, name, what it does in one plain line; under it the System / With a window / Background tags, `owner/app · Version · Made by`, Open (windowed apps) and Share (not for System apps). A banner with a raised hand when a connection it uses needs you, with Sign in again.
2. What it does: the line under the name.
3. Status: On switch (not for System apps), Last run (or Last opened; live "Syncing, 42%" while it works), Next run with Run now (e.g. Sync now, Post now) for background apps.
4. Settings: the app's own options (Ino: archive unused sessions after, model link to AI models, suggest next steps, ask before remembering, Memory, which comes in the Memory round). "<app> has no settings of its own." when there are none.
5. Access: one panel per connection it uses, showing only the rights its manifest asks for. Each is a switch that narrows the connection; a right the connection doesn't allow is locked off ("Salesforce doesn't allow it. Change that on the connection."). Its own "Ask me before it changes more than N records", never above the connection's limit (the lower one wins). A Connection button opens the connection page. Below: the variables and secrets it reads, the data it works with.
6. Used in: sessions it was invoked in (open in Ino), the cards it adds to Ino, Ask Ino to use it. Activity: the last 20 runs with an icon each (check, raised hand, failed), 6 shown, "Show all 20".
7. Uninstall (not for System apps).

The connection page's "Apps using it" opens each app page at Access, and shows the rights the app still has after narrowing.

## 10. Demo scenario: "Close dates" (Nordlys AS)

The one fully scripted path. Everything else is clickable with fake data. Smaller scripted paths: paste an app link (`kari/invoice-check`), ask for an SMS (credential request), and the palette command Show first run. Free chat input outside them gets a canned reply that lists the three things to try.

1. Empty desktop, press `/`, type "push all Acme deals that slipped to next month", `↵` on Ask Ino.
2. Ino opens a new session. Choice card: "Which Acme? Acme Logistics / Acme Retail".
3. Pick one. Job progress card while Salesforce checks 14 deals; Salesforce appears on the bar with the amber pulse.
4. Record card for the biggest deal, then an Approval card with 14 new close dates, pre-filled. Click one date to edit it, Approve.
5. Approval collapses to "Approved by Jeff, 14:32". Token widget ticks up. The bell shows a second pending approval from another session.
6. Drag that session out into a new window, `⌥\`` between the two, then Clear the Open sessions into History.
7. `/` then "salesforce", open the Salesforce app page (Used in, Access, Activity), switch Dark mode in General.

## 11. Rounds

Design done (Linear UI Design issues) = the Pages links ([/os/](https://studious-adventure-8lp2n84.pages.github.io/os/), [/cards/](https://studious-adventure-8lp2n84.pages.github.io/cards/)) and the SPEC.md section are in the issue, and Jeff accepted it. The Figma Make files are history, kept as reference (Jeff 2026-10-26).


Each round ends with a deployed link for Jeff's review.

1. Shell: desktop, bar (launcher button, Dock, widgets with fake data), windows (move, resize, minimise, zoom, `⌥\``), light/dark, focus mode.
2. Palette + Ino: palette with all groups and Ask Ino; Arc sidebar (Favourites, Pinned + folders, Open, Clear, History, auto-archive); tear-out windows.
3. Cards + scenario: Widgetbook with the 4 round-one cards in every state, wired into the Close-dates script.
4. Settings: 12 sections from the Make reference, Desktop & Dock widget picker, Keyboard (4a). Apps window, Settings > Apps list and app pages, install by link, share link (4b); Profile window (4c).
5. Ino lane (ran on main in parallel with the Files lane below, so both use round 5): install by pasting a link, credential requests with the secure window, first run with no model (5a); empty states and errors copy (5b); round-two cards Change preview, Table preview, Chart (5c).
5. Files (§12): the window, sidebar, list and grid, actions, Trash, Recents, search, connecting roots, sync with conflict, Settings > Files, bar Sync widget (5a). Ask Ino with the session picker, drag, @-mention, right-click verbs, the three file cards, demo tie-ins (5b). A parallel lane: it owns `apps/os/lib/apps/files/`, the Files Settings section, the Sync widget and its cards in the inventory, and announces any change to shell, palette or Ino files before making it.
6. Ino memory: Settings › Apps › Ino › Memory and the Remember this? card (INT-57).
7. Team and permissions: people, invites, roles, person pages with the shared per-connection panel (INT-58).
8. Jeff's review of rounds 4b to 7, plus the last open designs: app updates with re-consent, the signed-out share-link page, Chart comparing two series.

## 12. Files, the file explorer

Agreed with Jeff on 2026-10-26 (grilling session). Files is a System app with a window: a Finder-like view onto the folders the user chose, with their own structure. Ino is part of the system and reaches every file under those roots; Files is where a person sees, arranges and hands files to Ino.

**Locations** (the sidebar's Locations group), one root per source:

- **IntoChat storage**: always present. Holds uploads, exports, files Ino and apps create, and every synced folder.
- **Google Drive** (later OneDrive, Dropbox): appears once a Google connection exists in Settings > Connections. The first click opens a folder picker sheet to choose the root; changeable in Settings > Files. Slower than sync, but workable.
- **This computer**: the desktop app only. In the browser it is listed greyed with "Get the desktop app" and a link. The prototype fakes desktop mode with a toggle in Settings > Files. The root is chosen with the same folder picker.

**Structure.** The user's own folders, any shape. The default tree, created in IntoChat storage on first run, follows the numbered convention: `00 Inbox`, `10 Notes`, `20 Areas`, `30 Projects`, `40 Resources`, `99 Archive`. Each project and area folder carries `CONTEXT.md` (current state) and `CLAUDE.md` (rules), which Ino reads first. File names are date first, lowercase, spaces allowed: `2026-10-26 nordlys close dates update.xlsx`. The convention is a setting (Settings > Files > Naming convention: date first, default; underscores and dashes; none) and Ino follows it when it saves. Everything can be renamed, nested and deleted.

**Sync.** Right-click a folder on This computer or Drive > **Sync with IntoChat**: the folder gets a small sync badge on its icon, appears under IntoChat storage, and shows up on every machine signed in to the account. A **Sync** bar widget (Settings > Desktop & Dock) says "Synced 2 min ago", a spinner with "Syncing 14 files", or a raised hand on a conflict; click opens Files at the folder. **Conflicts** keep both versions side by side (`report (Jeff's Mac).docx`, `report (Drive).docx`) with the raised hand on the row; Ino offers to merge them in a card.

**Window.** Opens 1040 × 680, not zoomed, remembers size and place. Finder layout:

- Sidebar: Favourites (drag folders here; drag a favourite up or down to reorder, Jeff 2026-10-26), Recents, the folder tree of the current location, Locations (IntoChat storage, Google Drive, This computer), Synced (every synced folder), Trash.
- Toolbar: back / forward, path crumbs (click any level), search field, list / grid switch, New folder, Upload, and **Ask Ino** (active with a selection).
- List view: Name, Modified, Size, Where (the location), Synced (badge). Sort by any column. Folders open in place with a disclosure arrow, like Finder (click it, or `→` to open and `←` to close; Jeff 2026-10-26). Grid view: 96px tiles with thumbnails for images and PDFs, the same selection and keyboard model as the Apps window (click selects, `↵` opens, arrows move, `⇧` and `⌘` extend). No preview pane and no column view.
- Double-click opens **quick view**: an in-OS viewer window for PDF, images, text and Markdown; spreadsheets open in Sheets. Unknown types show an info sheet with Download. On the desktop app the menu also offers **Open in <system app>**.
- Right-click (multi-select works): Open, Open in <system app> (desktop), Ask Ino, Summarise, Rewrite, Extract table, Ask about this (each starts a session with the verb pre-filled, through the session picker), Rename, Move to…, Duplicate, Sync with IntoChat (folders on Drive or This computer), Copy path, Download, Move to Trash.
- **Trash**: deleting moves to Trash; Restore and Empty trash (confirm sheet). Nothing is deleted outright, and there is no activity log: Trash is the safety net.
- **Recents**: the files touched last, by you, Ino or an app, newest first, with Where.

**Search.** The toolbar field filters live with a scope toggle **This folder / Everywhere**; results show Where. The palette's Files group matches name and path across every location: `↵` opens the file selected and flashed in Files, `⇧↵` attaches it through the session picker. No match says "No file called "…"" and offers **Ask Ino to find it**, which opens a session with the query pre-filled.

**Handing a file to Ino.** Four ways, all ending in a file reference chip in a session's input:

1. **Ask Ino** (toolbar button, `⇧↵`, right-click): opens the palette as a **session picker**, the most recent session pre-selected, arrows or mouse to change, "New session" at the top. `↵` attaches the selected files and focuses that Ino window.
2. **Drag** onto an Ino window (that session) or onto the Ino Dock icon (a new session).
3. **@-mention** in the Ino input: `@` searches files by name and path, `↵` inserts the chip.
4. The palette's `⇧↵` on a File row (above).

**Access.** Ino reads and writes anywhere under the roots without asking; every write shows as a File card in the session, so the person always sees what changed. Other apps get a **files slot** in their manifest ("Reads: 30 Projects/Nordlys AS", "Writes: its own folder"), shown in the Allow step at install and under Access on the app page, narrowable like connection rights.

**File cards** (card inventory, round 5b, every state light and dark):

- **File reference chip**: in the input and in messages; icon, name, path on hover, remove (input only). Click opens the file selected and flashed in Files.
- **File card**: a file Ino created or changed; icon, name, size, where it was saved; Open, Reveal in Files, Save to…. States: writing, saved, failed.
- **Save-to picker**: when Ino must choose a location; the folder is pre-filled from the project structure and the naming convention, the person corrects it in place, Approve. Never a form.

**Settings > Files**: Locations (IntoChat storage used, Google Drive root with Change, This computer root with Change, or the "desktop app" note and the prototype's desktop-mode toggle), Synced folders (list, remove), Sync over Drive (switch), Naming convention (select), Default location for new files.

**Empty states**: no connection yet (Drive), root chosen but empty, syncing (skeleton rows), offline, Trash empty, no Recents. Copy follows the voice profile.

**Demo.** The Nordlys tree across locations: `30 Projects/Nordlys AS` (CONTEXT.md, CLAUDE.md, `2026-10-14 nordlys contract.pdf` on Drive, `2026-10-20 nordlys meeting notes.md`, `2026-10-26 nordlys close dates export.xlsx`), `20 Areas/Sales` and `20 Areas/Finance` (one synced folder from This computer), `40 Resources`, `99 Archive`. The Close-dates script ends with Ino saving `2026-10-26 nordlys close dates update.xlsx` into the project folder: a File card in the session, the file on top of Recents, flashed in Files. Second path: select the contract PDF, Ask Ino, the picker pre-selects the Nordlys session, the chip lands in the input, Ino answers with the payment terms. One synced file sits in conflict with the raised hand in the bar, resolved through an Ino card.

## 13. Friends (Unified into Ino Messenger & Settings > People & Team)

Originally added in Item #350 (INT-2507) as a standalone window, Direct Messages and Multi-Human Group Rooms are unified into the **264px Arc Messenger (`Ino`, §7 Modes 4 & 5)** in INT-2597, while Friend Codes (`Mint` / `Redeem`), `@handle` lookup, Friend Roster / Unfriend, and Connection Permissions live in **`Settings > People & Team` (§9)**.

- **Trust boundary**: 1:1 Friend DMs and Multi-Human Group Rooms carry the immutable **`CrossBrainShared · E2EE`** lock badge. Group Rooms with `@Ino` enabled also display the **`@Ino · Room only`** (`shieldCheck`) policy pill in the header and on every `@Ino` reply attribution.
- **Multi-human speaker bubbles**:
  - `self`: right-aligned warm ink/paper bubble (`surfaceInk` in light mode, paper in dark mode, radius 18 with bottom-right 6).
  - `human` (friends): left-aligned `surfaceCard` bubble with `1px borderHairline` (radius 18, bottom-left 6) paired with a `24px` initials avatar and `12px w600 textMuted` sender name above grouped turns.
  - `agent` (`@Ino` Room Agent): unboxed left-aligned Ino layout with an explicit **`@Ino · Room only`** `IcTag` (`shieldCheck` icon).
- **Room-only privacy boundary & live interactive `Pinned Apps` Drawer tab**:
  - Typing `@` in a Group Room composer opens `@mention` autocomplete pills including `@Ino · Room only`. `@Ino` only sees messages and pinned shared mini-apps inside that room — zero host private memory, files, or CRM records can leak into the room.
  - Group Rooms surface a live interactive **`Pinned Apps`** tab in the right `SplitPane` Drawer usable by both host and guests (e.g. shared dinner poll, cabin split-bill checklist, and host/guest perspective switcher).
