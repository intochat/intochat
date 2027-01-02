# Workstream B: UI kit and shell

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever they differ.
- **Milestones (DESIGN.md section 8):**
  - **M1 Honest preview:** B1, B1a, B2, B3, B4, B5, B5a, B6.
  - **M2 Daily loop and LAN cluster:** B7, B8, B9, B9a, B10, B11, B12, B13.
  - First to cut if the iteration must be shorter (DESIGN.md section 9, item 4): B9a, B10 and B12. B9 is not on that list.
- **How the facts were gathered:** DESIGN.md was first written at commit `05e5e1ffa6`. The workstream files, this one included, were read one commit later, on the working tree of branch `mac-optimizations` at `c12f420992`. Line numbers are from that tree. Where a fact comes from the review and was not re-read for this file, the text says "per the review". Public documentation is named where it is used. Nothing was built or run.

## Goal

Fix the shared causes of poor layout, a theme that does not reach the client, server-side platform text, shell defects on macOS and a design file that disagrees with the shipped tokens. Fix each once, in the UI kit and the Flutter host, so every existing screen improves without being redesigned. Add a loop that shows any visual change as a picture in the pull request. Give C# screens one way to open the native "pick file" and "save file" dialogs.

## What is true today

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | A row with no `Extents` and no `Justify` is drawn as a Flutter `Wrap`. 93 `Layout.HStack` call sites under `software/` (specs excluded) and one bare `Row` set neither. | `ui/lib/runtime/host/ic_view_host.dart:230-264`; `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:21-25`; `software/intochat/files/Internal/FilesViewBuilder.cs:130-133` |
| 2 | A row whose `Extents` count differs from its child count also falls to `Wrap`. | `ui/lib/runtime/host/ic_view_host.dart:232` |
| 3 | `Column.Extents` is parsed and never read by the host. Every `Extents` found in `software/` sits on a `Row`. | `ui/lib/wire/parsers/ui_node_parser.dart:44`; `ui/lib/runtime/host/ic_view_host.dart:232-240`; `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:69` |
| 4 | A root that is not a full-viewport node gets a fixed 20 px padding in a scroll view and no maximum width. | `ui/lib/shell/neuron_window_screen.dart:226-243` |
| 5 | Modal overlays and drawers are lifted to the window only when the root is a `Column`. The rebuilt column keeps gap and padding but not `maxWidth`. Nested overlays are laid over their own column. | `ui/lib/shell/neuron_window_screen.dart:199-225`; `ui/lib/runtime/host/ic_view_host.dart:126-135` |
| 6 | `IcGrid` has one breakpoint: under 520 px every grid becomes one column. The Calculator opens at 380 px wide with a 4-column keypad. | `ui/lib/controls/layout/ic_panel.dart:199-230`; `software/intochat/calculator/Internal/CalculatorScreen.cs:44`, `:189-190` |
| 7 | The desktop projection carries style preset, density and reduced motion, and no theme mode. Flutter reads window specs, tiles, mascot and onboarding from it and nothing about appearance. | `software/intochat/ui/Contracts/DesktopShellProjection.cs:32-48`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:60-66`; `ui/lib/runtime/transport/kernel_client.dart:470-505`; `ui/lib/shell/intochat_app.dart:102-128` |
| 8 | The theme controller already has setters for mode, preset, density and reduced motion. | `ui/lib/theme/ic_theme.dart:119-147` |
| 9 | The Command Center "Dark Mode" toggle only flips screen state. | `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:26`, `:104-109`, `:257` |
| 10 | Only the main window engine subscribes to workspace events. Each subscriber starts every pump on the kernel; the channel holds 32 items and drops the oldest. The client reconnects with a backoff. | `ui/lib/shell/intochat_app.dart:111-116`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs:44-49`, `:60-155`; `ui/lib/runtime/transport/sse_client.dart:34-102` |
| 11 | `UserSettingsChanged` is emitted on every settings save. It carries theme mode and style preset, not density or motion. | `sdk/IntoChat.Sdk.Settings/IUserSettings.cs:86-101`; `software/intochat/settings/Internal/Preferences/UserSettings.cs:67` |
| 12 | No macOS runner file sets a window appearance (a search for `NSAppearance` in `ui/macos/Runner` finds nothing). The Windows title bar follows the system value only. | `ui/windows/runner/win32_window.cpp:48`, `:580` |
| 13 | The `warm-ink` preset is always dark, whatever the mode. | `ui/lib/theme/ic_palette.dart:199-202` |
| 14 | Screen text is chosen by the server's operating system in nine places. | `software/intochat/chat/Internal/ChatScreen.cs:1135`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:111-113`; `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:289-305`; `software/intochat/settings/Internal/Panes/CompanionSettingsScreen.cs:37`, `:57`; `software/intochat/files/Internal/FilesViewBuilder.cs:125-126`; `software/intochat/files/Internal/FilesCatalogBuilder.cs:414`, `:422`; `software/artcraft/suite/Internal/ArtCraftHubScreen.cs:101`; `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:749` |
| 15 | The Dart parsers use one small string helper for every string, with no knowledge of which property holds user data. There are five copies. | `ui/lib/wire/parsers/control_node_parser.dart:380`; `ui/lib/wire/parsers/feedback_node_parser.dart:110`; `ui/lib/wire/parsers/layout_node_parser.dart:437`; `ui/lib/wire/parsers/shell_node_parser.dart:70`; `ui/lib/wire/parsers/ui_node_parser.dart:369` |
| 16 | The existing emoji check throws at encode time and needs a hand-kept list of user-data properties. | `sdk/IntoChat.Sdk.UI/ViewValidation.cs:70-74`, `:96-109`; `sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:18-33` |
| 17 | Window titles are built from the app id, although tiles already carry a title that Flutter parses. Pop Out is passed only on web. | `ui/lib/shell/intochat_app.dart:331-333`, `:542-544`; `ui/lib/runtime/transport/kernel_client.dart:485-491` |
| 18 | There are two shortcut tables: a Swift key monitor and Flutter bindings. | `ui/macos/Runner/MenuBarController.swift:142-162`; `ui/lib/shell/intochat_app.dart:549-576` |
| 19 | The primary macOS window class is an `NSPanel` that overrides only `canBecomeKey`. `hidesOnDeactivate` is set only for the orb and console branches. | `ui/macos/Runner/MainFlutterWindow.swift:4-16`, `:128`, `:139` |
| 20 | The vault prompt root is a `ModalOverlay` that carries the capture guard and a cancel command. The cancel handler clears the staged secret. A control runs its command or its intent, never both. The close intent closes only an in-window sheet. The native close call has no Dart caller. | `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:70-79`, `:224-235`; `ui/lib/runtime/host/ic_view_host.dart:39-48`; `ui/lib/shell/intochat_app.dart:405-412`; `ui/lib/runtime/window/desktop_window_service.dart:292-301` |
| 21 | Notes and Browser share Dock value 7; Tasks and Gallery share 8. Tiles are already ordered by Dock and then by title. The fix is step D2's, not a step of this file (DESIGN.md 6.9). | `software/intochat/notes/Internal/NotesScreen.cs:90`; `software/intochat/browser/Internal/BrowserScreen.cs:82`; `software/intochat/tasks/Internal/TasksScreen.cs:97`; `software/intochat/gallery/Internal/GalleryScreen.cs:67`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:196` |
| 22 | The chat header prints the app name when a thread has no title. | `software/intochat/chat/Internal/ChatScreen.cs:1059-1068` |
| 23 | `IcPanel` always draws a border. Status pills and tree rows use the code text style. `ui/lib` holds 49 literal font sizes, 22 of them from 9 to 11. No `fontFamilyFallback` is set anywhere. | `ui/lib/controls/layout/ic_panel.dart:32-44`; `ui/lib/controls/display/ic_status_pill.dart:44`; `ui/lib/controls/navigation/ic_tree_view.dart:74`; counts by search |
| 24 | Existing specs open a screen through the test harness and serialise its view. The harness lets a spec replace services. Screens make ids from truncated random values. | `software/intochat/tasks/Specs/TasksSteps.cs:133-141`; `sdk/IntoChat.Sdk.UI/ViewValidation.cs:144`; `sdk/IntoChat.Testing/SoftwareTestHarness.cs:142`; `software/intochat/tasks/Internal/TasksScreen.cs:370`; `software/intochat/notes/Internal/NotesScreen.cs:344`; `software/intochat/spaces/Internal/SpacesScreen.cs:278` |
| 25 | Flutter tests load no fonts. The `golden` tag exists and CI excludes it. The Flutter workflow has read-only permission and a 10 minute limit. PNG files are binary to git. Four font families are bundled; none covers Chinese, Japanese or Korean. | no `ui/test/flutter_test_config.dart`; `ui/dart_test.yaml`; `.github/workflows/_ci-flutter.yaml:15-16`, `:27`, `:52`; `.gitattributes:26`; `ui/pubspec.yaml:61-94` |
| 26 | Settings panes are child screens fetched by reference. The fake repository used by the widget tests returns the root view for any child. | `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:135-150`; `ui/test/neuron_ui/ic_view_host_v5_all_56_nodes_test.dart:18-22` |
| 27 | Tokens exist in three committed states. The two Dart copies are identical. The two JSON copies differ by about 5,000 diff lines. The verify step checks names, not values. The design file is a Git LFS binary. | `design/exports/`; `ui/lib/theme/figcraft_tokens.g.dart`; `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`; `ui/tool/sync_tokens.dart:107-141`; `.gitattributes:37` |
| 28 | Dart already has `pickFiles` and `pickSaveFile`. They turn a missing host method into the same empty result as a cancel. macOS and Windows runners implement both. The Linux runner implements neither and answers "not implemented" to unknown methods. | `ui/lib/runtime/window/desktop_window_service.dart:303-354`; `ui/macos/Runner/AppDelegate.swift:564-578`, `:726-790`; `ui/windows/runner/flutter_window.cpp:416`, `:465`; `ui/linux/runner/my_application.cc:738-1153` |
| 29 | The only Dart caller of the pickers is the ArtCraft viewport. It sends the chosen path to the kernel and asks for a folder lease, so it assumes client and kernel share a disk. | `ui/lib/features/studios/artcraft_viewport_screen.dart:345-352`, `:357`, `:394`; `ui/lib/runtime/transport/kernel_client.dart:350-360`; `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:197`, `:307`, `:470` |
| 30 | The "browse" action of `FileDropZone` and the "attach" action of `ChatComposer` send their command with no value. Both handlers treat an empty value as "nothing chosen". | `ui/lib/runtime/host/control_view_host.dart:219-230`, `:339-341`; `software/intochat/chat/Internal/ChatScreen.cs:1638-1647`; `software/intochat/memory/Internal/BrainMemoryScreen.cs:286-296` |
| 31 | A "request native file dialog" signal exists and is sent to every subscriber of the workspace stream. Only the ArtCraft viewport handles it. | `sdk/IntoChat.Sdk.Storage/Signals/FileSignals.cs:76-84`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs:128-140`; `ui/lib/features/studios/artcraft_viewport_screen.dart:214` |
| 32 | A chunked upload session type exists (256 KiB chunks, 10 minute life). No route used by the Flutter client exposes it. | `sdk/IntoChat.Sdk.Storage/IStorageUpload.cs:3-12`; `sdk/IntoChat.Sdk.Storage/StorageUploadSessions.cs:5-6` |
| 33 | The client finds the kernel at a configured base address, by default the local machine. | `ui/lib/runtime/transport/host_env.dart:66-74` |
| 34 | `ui/macos/Runner/Info.plist` has no Local Network usage text. `ui/ios/Runner/Info.plist` has one. The release packager copies the macOS runner's file into the Mac bundle when the bundle has none. | a search for `NSLocalNetworkUsageDescription` in `ui/macos/Runner/Info.plist` finds nothing; `ui/ios/Runner/Info.plist:51-57`; `tools/IntoChat.Release/Distribution/OsBundleStage.cs:212-214` |
| 35 | The owner check that a neighbouring byte route uses is a membership check on a brain id. That route falls back to the fixed id `owner` when the request names no brain. | `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:213-214`; `sdk/IntoChat.Sdk.Identity/Http/BrainRouteGroups.cs:58-70`; `sdk/IntoChat/Software/IntoChatOSNames.cs:5` |
| 36 | The C# `ChatBubble` record has an `Actions` list and a `ModelLabel`. The chat screen fills `Actions` only on a failed send, and fills the model label on an assistant reply. The Dart parser and the host carry `actions` for every bubble. The Flutter bubble draws them only in its user branch; its assistant branch draws the copy button and the model label and no actions. Read from code; nothing was run. | `sdk/IntoChat.Sdk.UI/Controls/Display.cs:83`, `:90`; `software/intochat/chat/Internal/ChatScreen.cs:1298-1306`, `:1351-1374`; `ui/lib/wire/parsers/shell_node_parser.dart:29`; `ui/lib/runtime/host/shell_view_host.dart:32`; `ui/lib/controls/display/ic_chat_bubble.dart:193-234`, `:352-357` |

## Approach

Build the picture loop first, so each later change to a default shows up as before and after images in its pull request. Then change defaults in the Flutter host, not in the screens.

1. **Pictures.** C# specs write view fixtures from the screens as they render. Flutter renders them as goldens in the two default themes. The golden step reports only until the three default-changing steps have merged, then it becomes a gate.
2. **Layout.** The host gives text fields the rest of a line when the row's other children are small controls. Every other row is drawn as it is today. Roots get padding from the density token and a width cap. Grids stop collapsing at one fixed width.
3. **Appearance.** The server sends theme mode with the values it already sends. Every window applies them at start and on a live event, and the native title bar follows.
4. **Client text.** One view is shared by all clients of a brain, so the server sends neutral tokens for shortcut labels and device names, and Flutter resolves them. Tokens are carried only in named label properties. The client does not report its operating system.
5. **Shell.** The native title bar stays the only title bar. Titles, Pop Out, the vault prompt, the shortcut tables, the primary window class and the Local Network usage text are fixed in five separate pull requests, after the Windows and Linux runners have been read. Dock order is not among them; it is step D2's.
6. **Design truth.** The JSON is made equal to the shipped Dart values and a value gate is added; this needs no design tool. Updating the design file itself is a second step that needs the owner's yes and a running FigCraft.
7. **Copy.** An architecture test scans screen strings for a short list of internal terms, with a baseline that may not rise. The scanner under it is built once, here, in M2. Step D4 commits the list of untrue claims in M1 and proves its sweep there by a search. Step D4a runs that list on this scanner in M2, with its own baseline. Neither builds a scanner (DESIGN.md 6.9).
8. **File dialogs.** One wire record lets a control open the native dialog on the machine where the person pressed it. The result is the file's content, moved through the kernel connection, never a path.

No step needs a change in `framework/src`.

## In scope / Not in scope

**In scope**

- Row, page frame and grid defaults in the Flutter host.
- Appearance end to end: projection field, apply at start, live change in all windows, native title bar, first frame of a new window.
- Client-resolved tokens for shortcut labels and this-device names; removal of server operating system checks from screen text.
- The actions slot of the Flutter message bubble drawn on an assistant reply, where the Chat fixture shows it is not drawn (B7).
- macOS shell fixes: window titles, Pop Out, chat header text, vault prompt frame and cancel path, shortcut tables, primary window class, the Local Network usage text.
- A written reading of the Windows and Linux runners before any runner is changed.
- Kit rules enforced in one place: nested panel borders, monospace only for code and key caps, a type size floor, one font fallback list.
- Token truth: duplicate copies removed, JSON equal to Dart, a value gate; then the design file through the FigCraft MCP.
- The picture loop: view fixtures from C# specs, Flutter goldens in the two default themes.
- A copy check for C# screens with a baseline, on one string-literal scanner that step D4a also uses for step D4's list of untrue claims.
- A short written rule for how the apple-design rubric sits next to `design/DESIGN.md`.
- One generic way for a C# screen to open the native pick-file and save-file dialogs and get the result (B13), for workstreams C and G.

**Not in scope**

- Redesign of any app screen, or per-screen copy rewrites. The copy check only makes them visible.
- A `Layout.Page` helper and moving screens onto it (cut by the review; see the table below).
- A custom or transparent title bar.
- Redrawing or rebinding the seven FigCraft app pages that are not bound to tokens (DESIGN.md section 3, non-goal).
- Goldens for the ten non-default palettes or for compact and spacious density.
- Automated pixel comparison between FigCraft frames and Flutter.
- An HTML contact sheet of design against app (cut by the review).
- A frame-dump end-to-end harness for macOS.
- Linux desktop web view support.
- A user interface for custom global hotkeys.
- The Mesh Devices fixture (step E7 adds it, in B1's format) and anything in the Usage app (deleted, DESIGN.md 6.10).
- The fate of the unreachable Settings panes and the removal of dead Settings toggles (step C-S1).
- Onboarding as a flow. It gets a fixture and a golden here and nothing else.
- Drag and drop onto `FileDropZone`, a file dialog in the web client, and any change to the ArtCraft picker.
- Dock order. Step D2 fixes the collisions and step D1 adds the uniqueness test (DESIGN.md 6.9).
- The list of untrue claims (step D4), and its run and baseline on the scanner (step D4a). B11 gives D4a the scanner.
- The person-only check (step E4b) and its use in the handler of the secret prompt (step C-S1a).
- The "Worked" button, and any other action on an assistant reply (step G3). B7 only makes the slot visible.
- Each app's state and look as the app product briefs give them (`docs/plans/app-product-briefs/`, DESIGN.md section 15). Nothing in this file plans them.
- Fixtures and reference pictures for Hidden screens (Spaces, Gallery).
- A desktop app attached to a kernel on another machine (DESIGN.md section 3). Nothing here is proven for it.
- Moving a backup archive through the pick-file control. Workstream H does not use B13.

## Steps

Sixteen steps: five small (B5a, B9, B10, B11, B12), six medium (B1a, B3, B4, B5, B7, B9a) and five large (B1, B2, B6, B8, B13). B1 to B6, with B1a and B5a, are in M1. B7 to B13, with B9a, are in M2. The second reconciliation pass added no step and changed no size or milestone. Sizes come from reading code and are rough.

### B1. Real view fixtures from the existing specs

**What.**

- Add one helper to `IntoChat.Testing`: `ViewFixture.Match(name, bundle)`. With `INTOCHAT_UPDATE_VIEW_FIXTURES=1` it writes `ui/test/fixtures/views/<name>.json`. Otherwise it compares and, on a difference, fails the spec and prints the JSON diff. Line endings are normalised before comparing, because repository rules make `.json` CRLF.
- A fixture is a bundle, not a single view: app id, default and minimum window size from the screen's attribute, the root view, and child views by path. Settings panes need the child views.
- Determinism rules, applied by every spec that calls the helper:
  - a fixed `TimeProvider`, registered through the harness's service hook;
  - no text chosen by the server's operating system;
  - no machine name, core count or operating system description;
  - no random ids in the output. Screens make ids such as `task-` plus seven random characters, so a general GUID match is not enough. The spec passes the id patterns of its screen, and the helper replaces each match with a stable placeholder numbered in order of first appearance.
- First list, seven screens: settings-appearance, settings-ai-providers, onboarding, vault-prompt, tasks, calculator, notes. Notes needs a new minimal open step. Onboarding and the vault prompt are unlisted but not Hidden (DESIGN.md 6.8), so they still open and stay in the list.
- Spaces and Gallery are not in the list. Step D2 declares both Hidden, and a Hidden screen gets no fixture. If a later step hides or deletes a listed screen, that step's pull request removes the fixture. A screen that cannot meet the rules is left out, and a README in the fixtures folder names it and the rule it breaks.
- Not in this step: chat and command-center (B1a). The Mesh Devices fixture is not a B item at all: step E7 adds it when it binds that screen, by calling this helper from the mesh specs (DESIGN.md 6.9).
- The README in the fixtures folder states the bundle format, the determinism rules and the update command, so that E7, or any other step that wants a picture of a screen it binds, adds a bundle with no change to the helper.

**Reuse.** Specs that open a screen through the harness and serialise it: `software/intochat/tasks/Specs/TasksSteps.cs:133-141` (`SoftwareTestHarness`, `configureFakes`, `screen.Open()`, `ViewValidation.Serialize(screen.Render())`); the designer counted 14 such Steps files. `ViewValidation.Serialize` at `sdk/IntoChat.Sdk.UI/ViewValidation.cs:144`. Child screens at `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:135-150`. Window sizes in the screen attribute, for example `software/intochat/calculator/Internal/CalculatorScreen.cs:44`.

**Files.** `sdk/IntoChat.Testing/ViewFixture.cs` (new); the Steps files under `software/intochat/{settings,tasks,calculator,notes}/Specs/`; new folder `ui/test/fixtures/views/` with a README.

**Done when.** The listed specs pass with one bundle committed per listed screen. Running them twice on one machine gives zero diff. A run on macOS and a run on Linux CI give the same bytes after line-ending normalisation. Changing a screen's `Render` without updating its fixture fails the spec and prints the JSON diff. The README lists every excluded screen with the rule it breaks, and states the bundle format, the rules and the update command.

**Size.** L (the review raised it from M: determinism work, bundles with child views and window sizes, and four spec projects).

**Depends on.** A green trunk (A1 to A4). Nothing from workstream D: the two screens that D2 hides are already left out.

### B1a. Shortcut labels come from the client; fixtures for Chat and Command Center

Added because of the review: Chat and Command Center print shortcut labels chosen by the server's operating system, so their fixtures cannot be the same on a Mac and on Linux CI until that stops. This step carries the core of the token work. B7 finishes it.

**What.**

- C# helper `ClientText` in `IntoChat.Sdk.UI` with constants that produce neutral tokens for four shortcuts: Command Center, New Chat, Settings, Save.
- One table names the (node kind, property) pairs that may carry a token. It starts with: `trailingBadge` on list items and command catalogue rows, `shortcutHint` on the search box and the command palette, and the `label` of `KeyCap`. The table exists in C# and in Dart, and a test compares the two.
- One Dart shortcut registry: id, key per platform, label per platform. The Flutter host resolves a token where a listed property is rendered, for the platform the client runs on.
- Tokens are never looked for in `value`, `text`, `code`, `key`, `args`, titles or subtitles. Those can hold what a person typed.
- Nothing is rejected at encode time. An unknown or malformed token in a listed property is shown as written. A test proves that every token `ClientText` can produce is in the Dart registry.
- Call sites: `software/intochat/chat/Internal/ChatScreen.cs:1135` (one line; B makes the edit and workstream C's lane reviews it, because C owns that file, DESIGN.md 6.9); `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:111-113` and its uses at `:122` (the view title loses the key), `:129`, `:140-142`, `:187-189`, `:232`.
- Then capture the chat and command-center fixtures under the rules of B1.
- The chat fixture is captured with one assistant reply and one failed send in the thread. A failed send is the one place where the chat screen fills the bubble's actions list today; an assistant reply carries the model label and no actions (fact 36). The fixture therefore holds a bubble with actions, and its golden in B2 shows whether the Flutter bubble draws them. If a failed send cannot be produced under the rules of B1, the fixture is captured without it, the README says so, and the widget test of B7 carries that proof alone.
- Labels start as the strings the server prints today. B8 checks each against what is really bound.

**Reuse.** The encode point, left unchanged: `sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:18-33`. Where the host renders the listed properties: `ui/lib/runtime/host/control_view_host.dart:111-132` (search box `shortcutHint`) and the list item and key cap branches of the view hosts. Existing Flutter key bindings: `ui/lib/shell/intochat_app.dart:549-576`.

**Files.** `sdk/IntoChat.Sdk.UI/ClientText.cs` (new); `ui/lib/shell/` (new shortcut registry); `ui/lib/runtime/host/*.dart`; `software/intochat/chat/Internal/ChatScreen.cs`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs`; the Steps files under `software/intochat/chat/Specs/Steps/` and `software/intochat/ui/Specs/`; two new fixtures.

**Done when.** A Flutter test renders the command-center fixture with the platform set to macOS and to Windows and finds the Mac label in one and the Ctrl label in the other. The chat and command-center fixtures contain tokens and no platform key glyphs, and are the same bytes on macOS and Linux CI. A test renders a text box value and a chat bubble that contain the literal text of a token and finds them unchanged on screen and in the submitted command. A view with an unknown token in a listed property publishes and shows it as written. The parity test fails when a token or a table entry is added on one side only. The chat fixture holds an assistant reply with a model label and a failed send whose bubble has a non-empty actions list, or the README names the failed send as left out.

**Size.** M. Together with B7 this is the L the review gave the original token step.

**Depends on.** B1. Workstream C's lane reviews the one line in `software/intochat/chat/Internal/ChatScreen.cs`. Step D1 edits `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs` too (the Preview subtitle); whichever of the two lands second rebases and refreshes the command-center fixture.

### B2. Flutter goldens of the fixtures in the two default themes

**What.**

- Add `ui/test/goldens/flutter_test_config.dart`, in that folder only, so that loading real fonts does not change text sizes in the existing tests. It loads the four bundled families and the icon font.
- One test tagged `golden`. For each bundle, in WarmPaperLight and WarmInkDark, at the default window size from the bundle, plus the minimum size for settings, tasks and chat: parse with `UiNode.parse`, pump through `NeuronWindowScreen` with reduced motion and a fake repository that serves child views by path from the bundle, assert zero Flutter errors and `matchesGoldenFile`. Add one kit-sheet golden from the existing all-nodes tree.
- The test reads every bundle in `ui/test/fixtures/views/`. A bundle added later by another step, such as E7's Mesh Devices bundle, gets its goldens by a bless and needs no change to the test.
- CI: a step `flutter test --tags golden` on the existing Linux job. Failure and diff images are uploaded as an artifact. The job's time limit is raised above 10 minutes.
- **Report only at first.** The step uploads diffs and does not fail the job until B3, B4 and B5 have merged. One small pull request then turns it into a gate.
- **Blessing is done on Linux only.** Two ways:
  1. A documented container command, using the same image and Flutter version as CI, that an author on a Mac or Windows machine runs locally. This is the main way and needs nothing from the owner.
  2. A manually started workflow with `contents: write` that blesses on the runner and commits to the pull request branch. A push made with the workflow's own token does not start new workflow runs (GitHub Actions documentation, "Triggering a workflow from a workflow", as cited by the review; not re-read for this file), so the author then pushes an empty commit or re-runs the checks. For a pull request from a fork the job cannot push; the author uses the container command.
- Rebase rule, written in `ui/test/goldens/README.md`: never merge PNG files; on a conflict take either side and bless again.

**Reuse.** Pump pattern and fake repository from `ui/test/neuron_ui/ic_view_host_v5_all_56_nodes_test.dart:18-22` and `:257-276` (the second range per the designer). The `golden` tag in `ui/dart_test.yaml`, excluded at `.github/workflows/_ci-flutter.yaml:52`. `*.png` is binary at `.gitattributes:26`.

**Files.** `ui/test/goldens/` (new config, test, README and PNG files); `.github/workflows/_ci-flutter.yaml`; one new manual workflow.

**Done when.** The PNG set is committed: one per bundle per theme at default size, the minimum-size ones, and the kit sheet in both themes. Two CI runs with no code change produce byte-identical images. The existing non-golden Flutter tests give the same results as before this step. In report-only mode, a pull request that changes a control's padding shows diff images in the artifact and stays green. After the gate is on, the same change fails CI, and after a bless the pull request's Files tab shows old and new PNG files. A person on a Mac runs the container command once and gets the same bytes as CI (needs a person and a container runtime). The pull request that adds the chat golden states what the picture shows for the message bubble: whether the actions of the failed send are drawn, and whether the assistant reply shows its model label. Steps B7 and G3 read that statement.

**Size.** L (the review raised it from M: scoped font loading, flake work on animation and clocks, the multi-view fake repository, the bless path).

**Depends on.** B1; B1a for the chat and command-center goldens. Workflows belong to workstream A's lane (DESIGN.md section 8), so A's lane reviews the edit to `.github/workflows/_ci-flutter.yaml` and the new manual workflow.

### B3. Row default: text fields fill the line

**What.** One host function decides how to draw a row that has no `Extents` and no `Justify`. It decides by node kind and by simple arithmetic. It does not measure children and adds no render object.

- Fill kinds: `TextBox`, `SearchBox`, `PasswordBox`, `TextArea`, `TagInput`, and `Column`.
- Compact kinds: `Button`, `IconButton`, `Select`, `Toggle`, `Badge`, `StatusPill`, `KeyCap`, `BrandIcon`, and a nested `Row` that has no fill child of its own.
- The row is drawn as a Flutter `Row` with the fill children expanded when all of these hold: it has at least one fill child; every other child is a compact kind; the incoming width is bounded; and the width is at least an estimate made from counts (fill children times a minimum fill width, plus compact children times a nominal compact width, plus gaps). The two numbers live in one place with a comment.
- In every other case the row is drawn as today's `Wrap`, unchanged. A row with no fill child is therefore exactly as today.
- A row whose `Extents` count differs from its child count keeps today's wrap. A debug assertion reports it. A spec-time check fails when the counts differ; the live encode path does not throw for it.
- Widget tests: no fill child gives the same widget tree as today; one fill child shares the line; below the estimate it wraps; unbounded width does not throw; a nested row with a fill child falls back to wrap; a row with a non-compact child falls back to wrap.
- The list of rows that change is recounted from the fixtures. The designer's list is in "Calls the designer made"; the review showed one entry does not change.
- If an overflow appears in practice, the fallback is to keep the `Wrap` and give fill children a computed width inside it.

**Reuse.** The Row branch at `ui/lib/runtime/host/ic_view_host.dart:230-264`. `Layout.HStack` stays as it is (`sdk/IntoChat.Sdk.UI/Controls/Layout.cs:21-25`). `Select` takes a fixed width only when its width is unbounded, which is what a Flutter `Row` gives a non-expanded child (`ui/lib/controls/inputs/ic_select.dart:314-383`). No C# call site is edited.

**Files.** `ui/lib/runtime/host/ic_view_host.dart`; `ui/test/controls/`; `sdk/IntoChat.Sdk.UI/ViewValidation.cs` for the spec-time count check.

**Done when.** In the tasks golden the add-task text box, select and button sit on one line at the default width and wrap at the minimum width. Goldens of screens whose rows have no fill child are unchanged byte for byte. No golden or widget test reports an overflow at default or minimum window size. The pull request lists the rows that changed, recounted from the fixtures.

**Size.** M (the review: M is honest only with this simpler rule).

**Depends on.** B2.

### B4. Page frame, grid floor, and removal of the unused `Column.Extents`

**What.**

- (a) Host default for roots that are not full-viewport nodes: padding from the density sheet-pad token in place of the fixed 20 px, in both the plain path and the overlay path.
- (b) The same roots are capped at a maximum content width, starting at 1200, and centred. A root `Column` chooses otherwise with `MaxWidth`, which is already on the wire: a positive value is that screen's cap, zero means full width. The overlay path carries `maxWidth` over to the column it rebuilds. `Column` roots keep the existing lift of modal overlays and drawers to the window.
- (c) Grid: add an optional `MinItemWidth` to the C# `Grid` record and the Dart node. When it is not set, the grid keeps its declared column count as long as each item stays at least about 72 px wide, and otherwise uses as many columns as fit. This replaces the single 520 px breakpoint. When it is set, the column count is the most that fit at that width, up to the declared count. This step sets it nowhere unless a fixture golden needs it.
- (d) Delete `Column.Extents` in C#, the Dart node and the parser. The pull request names this as a breaking change of a packable SDK.
- A round-trip test covers `MinItemWidth`, because the Dart node classes are written by hand and the wire check compares only node kind names.

**Reuse.** Root handling at `ui/lib/shell/neuron_window_screen.dart:199-243`. `Column.MaxWidth` at `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:75`, honoured at `ui/lib/runtime/host/ic_view_host.dart:118-124`. `IcGrid` at `ui/lib/controls/layout/ic_panel.dart:199-230`. Sheet-pad tokens at `ui/lib/theme/figcraft_tokens.g.dart:95`, `:110`, `:125`.

**Files.** `ui/lib/shell/neuron_window_screen.dart`; `ui/lib/controls/layout/ic_panel.dart`; `sdk/IntoChat.Sdk.UI/Controls/Layout.cs`; `ui/lib/wire/parsers/ui_node_parser.dart`; `ui/lib/wire/nodes/ui_node.dart`.

**Done when.** A widget test at 1440 px wide shows root content no wider than the cap and centred, and a root `Column` with `MaxWidth` zero filling the width. A widget test shows a `Column` root with a drawer: the drawer covers the window and the content is capped. The calculator golden at 380 by 540 shows a 4-column keypad. A widget test shows the three-column Tasks board still in three columns at the 680 px minimum window. A search of C#, the Dart node and the parser for `Extents` on `Column` finds nothing. `dart run tool/generate_wire.dart --verify`, run in `ui/`, and the architecture tests pass.

**Size.** M (the review: small to medium once reduced to the host default, the grid opt-in and the removal).

**Depends on.** B2, B3. Lands after D1 (DESIGN.md 6.9): D1 changes `ScreenAttribute` and how a screen is presented. This step adds nothing to `ScreenAttribute`.

### B5. Kit rules enforced in one place

**What.**

- (a) One border per level. `IcPanel` reads its nesting depth from an inherited widget. A panel inside a panel draws no border and no shadow and uses the alternate surface tone.
- (b) Monospace only for code, key caps and numeric readouts. `StatusPill` and `TreeView` stop using the code style.
- (c) Type floor. Replace the 22 literal font sizes from 9 to 11 in `ui/lib` with tokens. The guardrail test gets a committed baseline of literal font sizes that may only go down; it starts at what remains of the 49 found today.
- (d) One `fontFamilyFallback` list per platform, set in the base text style. A unit test checks the list on the text style for each platform. One golden line with Latin, Cyrillic and the key glyphs is added. No golden claims anything about Chinese, Japanese or Korean, because no bundled font covers them.

**Reuse.** `ui/lib/controls/layout/ic_panel.dart:32-44`; `ui/lib/controls/display/ic_status_pill.dart:44`; `ui/lib/controls/navigation/ic_tree_view.dart:74`; `ui/test/architecture/design_system_guardrails_test.dart`; `ui/lib/theme/ic_typography.dart`.

**Files.** The files above, and the controls under `ui/lib/controls/` that hold the 22 literal sizes.

**Done when.** The kit-sheet golden shows a nested panel with one border. Status pills and tree rows render in Inter. The guardrail test fails on a new literal font size and when the count rises above the baseline. The unit test on the fallback list passes for each platform. By hand on a Mac, a line with Chinese, Japanese and Korean text shows glyphs, not empty boxes; the same check on Windows and Linux needs a person with those machines, and the pull request says whether it was done.

**Size.** M.

**Depends on.** B2.

### B5a. Read the Windows and Linux runners

Added because of the review: the original design did not read these runners. This step changes no code.

**What.** Read `ui/windows/runner/flutter_window.cpp`, `ui/windows/runner/win32_window.cpp` and `ui/linux/runner/my_application.cc`. For each runner record, with path and line: how a window gets its title; what close does and whether the kernel stays up; local and global shortcut handling and the default keys; how the title bar gets its light or dark look; which launch arguments a new window receives; whether file dialogs exist; how a secure window and a secondary window are created. Add the result as a table to "What is true today" in this file. Then correct B6, B8 and B13 in this file where the reading contradicts them, and list anything that can only be confirmed on a Windows or Linux machine.

Seen so far while writing this file, as a start:

| Topic | Windows | Linux |
| :--- | :--- | :--- |
| File dialogs | `pickFiles` and `pickSaveFile` present (`ui/windows/runner/flutter_window.cpp:416`, `:465`) | not present; unknown methods get "not implemented" (`ui/linux/runner/my_application.cc:1152-1153`) |
| Title | `setWindowTitle` handled (`ui/windows/runner/flutter_window.cpp:744`) | handled; some windows use a header bar (`ui/linux/runner/my_application.cc:995-1010`, `:1384-1391`) |
| Close | `WM_CLOSE` saves geometry (`ui/windows/runner/flutter_window.cpp:1729-1731`); the rest not read | `delete-event` saves geometry (`ui/linux/runner/my_application.cc:1403-1404`); the rest not read |
| Global hotkey | `RegisterHotKey` for the console (`ui/windows/runner/flutter_window.cpp:1041`) | a `setGlobalHotkey` method exists (`ui/linux/runner/my_application.cc:1065`) |
| Dark title bar | set from the system value (`ui/windows/runner/win32_window.cpp:48`, `:580`) | not read |
| New window | not read | a new process with `--into-window-*` arguments (`ui/linux/runner/my_application.cc:782-786`) |

**Reuse.** Nothing to reuse; this is reading.

**Files.** This file only.

**Done when.** The table is in this file and every cell holds a path and line or the words "not present". B6, B8 and B13 are corrected where needed. Behaviour that needs a Windows or Linux machine to confirm is listed as such.

**Size.** S.

**Depends on.** Nothing.

### B6. Appearance reaches Flutter, changes live, and the native title bar follows

**What.**

- (a) Server: add `ThemeMode` to `DesktopShellProjection` with a new serializer id and the default `auto`, filled from the same settings read as the other appearance values.
- (b) Client start: `fetchDesktopProjection` parses theme mode, style preset and reduced motion, and `_bootstrapSession` applies them to the theme controller in every engine. Density is not wired. DESIGN.md decision 9 recommends retiring it, and approving the design accepts that recommendation. The client stays at comfortable and the projection field is left as it is. If the owner changes decision 9, density is parsed and applied here in the same way.
- (c) First frame: when a runner opens a window it passes the current values as launch arguments beside the existing `--into-window-app` and `--into-window-title`. The runner keeps the last values it was given, next to the window geometry it already saves, and gives them to the first engine at the next start.
- (d) Live change: one more pump in the workspace event stream. On `UserSettingsChanged` it re-reads the settings and sends `appearance-changed` with the values. It remembers the last values it sent and stays silent when nothing changed, because the signal fires on every save.
- (e) A narrow subscription: the events route takes a filter, so a secondary window starts only the appearance pump on the kernel. The main window keeps the full stream. All engines except the orb subscribe.
- (f) After the event stream reconnects, the client reads the projection again and applies it, because missed events are not replayed.
- (g) Native title bar: one host call, `setWindowAppearance(light | dark | auto)`, on the existing host channel, applied to every window at start and on every change. macOS sets the window's appearance; Windows sets the dark title attribute it sets today from the system value; Linux sets the GTK dark preference. (The platform calls are named by the review from public platform documentation and were not re-read for this file.) The value sent is the resolved brightness when the preset forces one, otherwise the mode.
- (h) Command Center: delete the state-only Dark Mode toggle, its handler and its state field. Searching for "dark", "theme" or "appearance" shows a row that opens Settings at the Appearance pane through the existing open-settings intent. The retired state field's serializer id is not reused.
- (i) Delete the client `toggleTheme` and `toggle-theme` branches and `_toggleTheme`. A search of the Dart, Swift, C++ and C# sources found no sender.
- (j) Appearance rows. B makes this edit in `software/intochat/settings/Internal/Panes/AppearanceScreen.cs`, inside the pane structure of step C-S1, and workstream C's lane reviews it (DESIGN.md 6.9). Mode, palettes and Reduce Motion stay; Reduce Motion is an accessibility switch. The density rows are removed, following decision 9. The `warm-ink` row says that this palette is always dark.

**Reuse.** The projection and where it is filled (`software/intochat/ui/Contracts/DesktopShellProjection.cs:32-48`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:60-66`). Controller setters, which already return early when a value is unchanged (`ui/lib/theme/ic_theme.dart:119-147`). The companion-changed pump as the pattern (`software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs:141-152`). The settings signal (`sdk/IntoChat.Sdk.Settings/IUserSettings.cs:86-101`). The host channel (`ui/lib/runtime/window/desktop_window_service.dart:6`). Launch arguments (`ui/macos/Runner/AppDelegate.swift:1110-1114`; `ui/linux/runner/my_application.cc:782-786`). The open-settings intent with a pane argument (`ui/lib/shell/intochat_app.dart:414-417`). The way the Appearance pane patches settings (`software/intochat/settings/Internal/Panes/AppearanceScreen.cs:89-96`).

**Files.** `software/intochat/ui/Contracts/DesktopShellProjection.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs`; `software/intochat/ui/Internal/Shell/UiShellJsonContext.cs`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs`; `software/intochat/settings/Internal/Panes/AppearanceScreen.cs`; `ui/lib/runtime/transport/kernel_client.dart`; `ui/lib/shell/intochat_app.dart`; `ui/lib/runtime/window/desktop_window_service.dart`; `ui/lib/runtime/transport/host_env.dart`; the three runners.

**Done when.**

- A C# test shows the projection returns the saved theme mode. A settings patch that changes appearance produces exactly one `appearance-changed` event. A patch that changes only the display name produces none.
- A Flutter test feeds that event and sees the palette change; feeding it a second time changes nothing. A simulated reconnect causes one projection read.
- A test shows a filtered subscription receives `appearance-changed` and no file or companion events.
- By hand on a Mac, with screenshots in the pull request: with the system in Light, choosing Dark in Settings turns the main window and an open secondary window dark while both stay open, title bars included, with no restart. A window opened afterwards is dark from its first frame. Quitting and starting again shows no light frame. After the lid has been closed for a minute and opened again, a change still arrives.
- On Windows and Linux the title bar follows the chosen mode. This needs a person with those machines. If none is available the pull request says so and the line stays open in this file.
- The Command Center shows no toggle, and its search row opens Settings at Appearance.
- A settings spec shows the Appearance pane with mode, palettes and Reduce Motion and with no density row, and shows the always-dark note on the `warm-ink` row. The settings-appearance fixture is refreshed in the same pull request.

**Size.** L (the review raised it from M: native chrome on three platforms, the first frame, the narrow stream).

**Depends on.** B5a. Step C-S1 before item (j); C's lane reviews that edit. DESIGN.md decision 9, taken as recommended, for density.

### B7. Client-resolved text: the rest of the tokens, and device names

**What.**

- Add a this-device token to `ClientText`. It is used only for labels that describe the machine where the person sits, such as the buttons that open a native dialog. The table of B1a gains the button `label`, `tooltip` and `placeholder` and the setting row `description`.
- The kernel host's disk is not "this device". The local mount in Files is labelled with the kernel host's display name, which step E2 creates in M1 (DESIGN.md 6.2). E2 is a milestone ahead of this step, so no interim label is planned. If E2 has slipped, the mount carries a neutral label that names no operating system until E2 lands.
- Replace the remaining server operating system checks in screen text:
  - `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:289-305`: headings and row titles lose the key, the key cap carries the token, and the description is rewritten to be the same on every platform. B makes this edit and workstream C's lane reviews it (DESIGN.md 6.9).
  - `software/intochat/settings/Internal/Panes/CompanionSettingsScreen.cs:37`, `:57`: step C-S1 keeps that pane and shows it under Appearance. B makes this edit after C-S1 has landed, and C's lane reviews it.
  - `software/intochat/files/Internal/FilesViewBuilder.cs:125-126` and `software/intochat/files/Internal/FilesCatalogBuilder.cs:414`, `:422`: B makes these edits after step D4, which rewords labels a few lines away in the same two files, and workstream D's lane reviews them.
  - `software/artcraft/suite/Internal/ArtCraftHubScreen.cs:101`.
  - `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:749` builds an HTML page for a web view, not a screen view. Its hint is chosen by the page's own script from the browser platform.
- An architecture fact forbids `OperatingSystem.Is*` in files that build screens.
- **The actions slot of the message bubble.** The golden of B1's Chat fixture (captured in step B1a in B1's format, drawn in B2) shows whether the Flutter bubble draws the actions slot. By the reading of the code it draws the slot in a user bubble and not in an assistant reply (fact 36). Where the slot is not drawn, this step adds it in `ui/lib/controls/display/ic_chat_bubble.dart`, with the wrap the user branch uses. One widget test renders an assistant-role bubble that has one action and a model label, finds both on screen and sees the action's command sent once. No screen puts an action on a reply until step G3 adds "Worked", so that test is the proof for replies. Step G3 depends on this step for it. This step adds no action to any screen.
- Other readers of the view JSON, such as the Passenger tool and the Assistant's screen tool, receive the raw tokens. B7 adds one C# function in `IntoChat.Sdk.UI` that turns tokens into neutral words ("the Command Center shortcut", "this device") for such readers. Step C-A3b's screen read tool calls it.
- The five duplicate string helpers in the Dart parsers are left alone. Collapsing them was only needed for the rejected approach of resolving tokens in every string.

**Reuse.** `ClientText`, the property table and the registry from B1a. The file-scan pattern of `tests/IntoChat.Architecture.Tests.Unit/ZeroEmojiInScreenTreesFacts.cs:11-39`. The single encode point at `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:428`.

**Files.** `sdk/IntoChat.Sdk.UI/ClientText.cs`; `ui/lib/shell/` (registry); the call sites above; `tests/IntoChat.Architecture.Tests.Unit/` (new fact); `ui/lib/controls/display/ic_chat_bubble.dart` and `ui/test/controls/` (the actions slot).

**Done when.** A search for `OperatingSystem.Is` in files that build screens finds nothing, and the new fact fails when one is added. A widget test renders a button whose label holds the device token on macOS, Windows and Linux and finds a different, correct device name on each. A unit test on the ArtCraft page finds no platform key text in the served HTML and finds the script; a person checks the hint in the web view on a Mac. A unit test shows the neutral-words function replaces every token `ClientText` can produce. The view fixtures contain no platform key glyphs. A widget test shows an assistant-role bubble with one action and a model label: both are drawn, and pressing the action sends its command once. The chat golden changes only if the picture from B2 showed the failed send's actions missing.

**Size.** M.

**Depends on.** B1a. B2, for the chat golden that shows the actions slot. Steps C-S1 and D4, both in M1, have landed; C's lane and D's lane review the edits in their files. Step E2, in M1, for the device display name.

### B8. Shell fixes, mostly macOS, in five pull requests

None of this can be proven in Linux CI. Each pull request carries its own screenshots from a Mac. This step's owner owns `ui/macos/Runner` (DESIGN.md 6.9). An edit under that folder that belongs to another workstream is made by that workstream in its own pull request; this step's owner reviews it and says where it lands among the five below, so the changes do not collide. That covers step A14, which removes the dead half of the macOS launcher, and the runner edits that workstream E names in its steps E5 and E12. Step A14's change is made by workstream A, reviewed by this step's owner, and lands after pull request 1 below.

**Pull request 1: titles, Pop Out, chat header.**

- Window and docked-surface titles use the tile title the client already has. The app name appears only on the primary window. The change is in Dart, so it reaches Windows and Linux through their existing title call. Step D1 puts no "Preview" word into a title, so the native title is the tile title alone.
- Pop Out: pass the callback on desktop and not on web.
- The chat header shows "New chat" when a thread has no title, so it does not repeat the app name under the native title bar. B makes this edit in `software/intochat/chat/Internal/ChatScreen.cs:1059-1068`, and workstream C's lane reviews it, because C owns that file (DESIGN.md 6.9).
- One sentence in `design/DESIGN.md`: the screen name lives in the window chrome only; a header inside the window shows context and actions.
- Dock order is not in this pull request. Step D2 gives the four colliding screens different Dock values, and step D1 adds the test that keeps them different (DESIGN.md 6.9).

*Done when.* Tests: the window title for data-studio is "Data Studio"; the Pop Out button exists on desktop and not on web; the chat fixture header reads "New chat" for an empty thread. By hand on a Mac with screenshots: one title per window; Pop Out opens a native window.

**Pull request 2: the vault prompt's frame and Cancel.** The C# file is in the Settings package. B makes the edit and workstream C's lane reviews it (DESIGN.md 6.9). Four steps edit `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`, in this order: step D2, then steps C-S1 and C-S1a, then this pull request. This pull request fixes only the frame and Cancel.

- Cancel stays a server command. The cancel handler clears the staged secret and then asks the host to close. The host maps that request to closing the sheet when the prompt is an in-window sheet, and to the native close call when the prompt runs in its own secure window. How the screen asks is the builder's choice. It must not depend on one button carrying both a command and an intent.
- The same clear is sent when the sheet is dismissed by its close button, by Escape or by a click outside.
- Staged input is cleared on open and after a save.
- The screen root becomes plain content, because the host sheet or the secure window already draws the frame. The capture-guard indication that the `ModalOverlay` carries today moves to the host frame, and the window is still marked secure.
- The vault is called "Vault" everywhere. Step C-S1 decides that and changes this screen's titles with the rest of the Settings package. This pull request uses the same word in the text this workstream owns: the Flutter window title (`ui/lib/shell/intochat_app.dart:332`), the hint in the model picker (`ui/lib/controls/overlays/ic_provider_model_picker.dart:285`), the menu item in `ui/macos/Runner/MenuBarController.swift:95` and the product-word list at `design/DESIGN.md:55`.
- Answering the prompt is a person-only action (DESIGN.md 6.6). The handler check for it is step C-S1a's, in this same file, and it calls the check that step E4b builds. This pull request changes how the prompt is cancelled, closed and framed. It adds no check and removes none. It leaves as it finds them: C-S1a's check in the handler; the owner-surface attribute on the screen class (`software/intochat/settings/Internal/SecureVaultWindowScreen.cs:49`); the vault's refusal of a write (`:172-181`); and the mark from step C-S1, which only keeps the Assistant's screen tool away from the control and is never the check.
- The vault prompt is unlisted but not Hidden (DESIGN.md 6.8), so both ways of opening it stay.

*Done when.* Tests: the vault-prompt fixture has no `ModalOverlay` root. A spec shows the cancel command leaves no staged value and emits the close request. A Flutter test shows the sheet closes on that request, and that Escape and an outside click each send the cancel command. By hand on a Mac with screenshots, for both the in-window sheet and the separate secure window: one frame; Cancel closes it; opening it again shows an empty field; the window is still protected from screen capture as it is today. The spec that step C-S1a wrote for a refused caller gives the same result before and after this pull request. A search of the four places named above finds "Vault" and neither "PIN-Vault" nor "Secret Vault".

**Pull request 3: shortcuts.**

- The Dart registry from B1a becomes the one source for labels and for the Flutter key bindings.
- The Swift monitor stays the Mac source for Cmd+K and Cmd+comma, because the code shows it forwards those to Flutter across the per-window engines. The Dart registry does not bind those two keys on Mac and carries a comment that names the Swift file.
- Each label in the registry is checked against the key that is really bound on that platform, using the reading from B5a for Windows and Linux.

*Done when.* A test asserts that every registry entry bound by Flutter has a label that matches its key. By hand on a Mac: Cmd+K and Cmd+comma each act once, from the main window and from a secondary window; the labels shown in Chat and the Command Center are the keys that act.

**Pull request 4: the primary window class.** Apple's Window Programming Guide, "How Panels Work" (as cited by the review; not re-read for this file), says a panel can be key but not main and hides when the app is inactive unless told otherwise.

- On a Mac check three things for the primary window: main status, whether it hides when another app is activated, and its entry in the Window menu.
- Prefer setting `canBecomeMain`, `hidesOnDeactivate = false` and `isExcludedFromWindowsMenu = false` for the primary kind only. The alternative is to make the primary window a plain window subclass and keep the panel class for the orb, console and tray.
- Close keeps hiding the primary window so the kernel stays up.

*Done when.* By hand on a Mac with screenshots: the primary window is listed in the Window menu, takes part in window cycling, and stays visible when another app is activated. The orb and console behave as before.

**Pull request 5: the Local Network usage text.** Given to this step by DESIGN.md 6.9. It depends on none of the other four.

- Add `NSLocalNetworkUsageDescription` to `ui/macos/Runner/Info.plist`. The text names only what the build it ships in does on the local network. When step F7 lands, that is finding and reaching the team's cluster.
- Add `NSBonjourServices` entries only if F7's check shows that the system asks for them. F7 names the service types.
- This pull request does not depend on step E6. E6 checks the text when discovery of paired devices lands, in M3. If the sentence has to say more then, or a Bonjour entry is needed, E6's pull request makes that edit and this step's owner reviews it.
- The status that tells "local network access is off" apart from "peer offline" is E6's. Nothing for it is added here.

*Done when.* A test reads `ui/macos/Runner/Info.plist` and finds the key with non-empty text. In a packaged Mac build the bundle's `Contents/Info.plist` holds the same key. By hand on a Mac, in F7's check of a packaged build on the LAN: the system prompt shows this text the first time the app uses the local network. It needs a person on a Mac, and the pull request says whether it was done. The check at E6 is E6's own line and no part of this step.

**Reuse.** Tile titles parsed at `ui/lib/runtime/transport/kernel_client.dart:485-491`. The sheet close at `ui/lib/shell/intochat_app.dart:385-390` and the native close at `ui/lib/runtime/window/desktop_window_service.dart:292-301`. The host sheet frame at `ui/lib/shell/surface_host.dart:231-300`. The forwarders at `ui/macos/Runner/MenuBarController.swift:142-162` and the handler at `ui/lib/shell/intochat_app.dart:210-215`. The ban on an inner title bar stays valid (`tests/IntoChat.Architecture.Tests.Unit/ZeroTrashArchitectureFacts.cs:384`). The packager's copy of `ui/macos/Runner/Info.plist` into the Mac bundle (`tools/IntoChat.Release/Distribution/OsBundleStage.cs:212-214`), and the iOS usage text as a wording model (`ui/ios/Runner/Info.plist:51-57`).

**Files.** `ui/lib/shell/intochat_app.dart`; `software/intochat/chat/Internal/ChatScreen.cs:1059-1068`; `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`; `ui/lib/shell/surface_host.dart`; `ui/lib/controls/overlays/ic_provider_model_picker.dart` (one word); `ui/macos/Runner/MainFlutterWindow.swift`; `ui/macos/Runner/MenuBarController.swift`; `ui/macos/Runner/Info.plist`; `design/DESIGN.md`.

**Size.** L in total (the review raised it from M and asked for the split). Dropping the Dock values and adding the usage text does not change it.

**Depends on.** B5a. B1a for the registry. Pull request 2 lands after steps D2 and C-S1, both in M1, and after step C-S1a, which is in M2 and depends on step E4b. Workstream C's lane reviews the edits in `software/intochat/chat/Internal/ChatScreen.cs` and the vault screen. Step F7 says what the usage text must cover; there is no dependency on step E6. Step A14 is made by workstream A, reviewed by this step's owner, and lands after pull request 1; none of the five pull requests waits for it. A person with a Mac.

### B9. Make the JSON and the Dart tokens agree, with a value gate

This half needs no design tool.

**What.**

- Delete the two duplicate copies in `design/exports`. Exports go straight to the two consumed paths.
- Make the colour cells of `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json` equal to the values in `ui/lib/theme/figcraft_tokens.g.dart`, which are the values the app ships and the ones the contrast test reads. Regenerate the C# token file from the JSON.
- Add a value check to `ui/tool/sync_tokens.dart --verify`: every colour, size and type value in the JSON equals the constant in the generated Dart file.
- Correct the "zero hand-edits" wording in `design/EXPORT.md` and the design README to say what is true: one copy of each file, and the git diff is the review.

**Reuse.** The verify entry point at `ui/tool/sync_tokens.dart:107-141`. The contrast gate `ui/test/design/palette_contrast_test.dart`.

**Files.** `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`; `sdk/IntoChat.Sdk.UI/Theme/DesignTokens.g.cs`; delete `design/exports/figcraft_tokens.g.dart` and `design/exports/figcraft_variables.json`; `ui/tool/sync_tokens.dart`; `design/EXPORT.md`; `design/README.md`.

**Done when.** `ui/tool/sync_tokens.dart --verify` fails when one colour is changed by hand in either file and passes when they agree. The contrast test gives the same result as before. No golden changes. `design/exports` holds no token copy.

**Size.** S.

**Depends on.** Nothing.

### B9a. Bring the design file up to the shipped values

Split from B9 because of the review. On the first-to-cut list (DESIGN.md section 9, item 4). This half needs the owner's yes (DESIGN.md decision 9, where yes is the recommendation), the app running with `--dev`, and the FigCraft MCP reachable. The repository routes live FigCraft work to the local agent (`AGENTS.md` section 3). The design file is a Git LFS binary, so reviewers see only the re-exported text files.

**What.**

- In one FigCraft MCP session, with the design file not dirty: set the IcSemantic colour variables to the shipped values (about 75 cells in 12 modes, per the designer). Export Dart and JSON. The export must change nothing.
- Then apply the type floor of B12 (the micro, group and overline sizes to 12 in Default and Comfortable) and give the second "border/specular" variable its own name. Compact sizes are not touched, because decision 9 recommends retiring density; they are touched only if the owner keeps it. Export again.
- Watch two known side effects, both read by the designer: the focus ring in the design file is an alias of the primary accent, so a re-export could move its WarmInk Dark value; and the generated name `borderSpecular2` is used at `ui/lib/controls/layout/ic_panel.dart:33`.
- If the MCP cannot edit variables in bulk, this becomes manual work in FigCraft by a person.

**Reuse.** Export commands in `design/EXPORT.md` section 2.A. The value gate from B9.

**Files.** `design/IntoChat.figcraft` (through the MCP only); `ui/lib/theme/figcraft_tokens.g.dart`; `sdk/IntoChat.Sdk.UI/Theme/figcraft_variables.json`; `design/EXPORT.md`.

**Done when.** The first export produces no diff in the Dart or JSON file. The second export's only differences are the intended type sizes and the renamed border variable. The contrast test and `ui/tool/sync_tokens.dart --verify` pass. Goldens change only where the type floor applies.

**Size.** M, and only if the MCP can edit variables in bulk (not confirmed).

**Depends on.** B9. DESIGN.md decision 9. A person or the local agent with FigCraft running.

### B10. Reference pictures from the design file

Reduced by the review to the pictures alone. On the first-to-cut list (DESIGN.md section 9, item 4).

**What.** When B9a runs, export one PNG per reference frame through the FigCraft MCP into `design/exports/previews/`, for the screens that have a token-bound light and dark frame (Chat, Command Center, Settings panes, Notes, Tasks) and for Onboarding. Spaces has such a frame too, but step D2 declares the screen Hidden, so no picture is exported for it. File names carry the screen and the mode. `design/EXPORT.md` gets the refresh steps. Screens without a reference are listed there as "no design reference; the golden is the baseline". There is no index file, no contact-sheet tool and no CI artifact.

**Reuse.** The export call in `design/EXPORT.md` section 2.D.

**Files.** `design/exports/previews/` (new); `design/EXPORT.md`.

**Done when.** The PNG files are committed and visible in the pull request. No script in the repository opens the `.figcraft` archive.

**Size.** S.

**Depends on.** B9a.

### B11. Copy check for C# screens, on one scanner that D4a also uses

DESIGN.md 6.9 gives the scanner to this step, and the step is in M2. Step D4, in M1, removes the untrue statements, commits the list of claims and proves its sweep by a search whose output is in its pull request. D4 does not wait for this step. Step D4a, in M2, runs D4's list on this scanner with its own baseline. Nobody builds a second scanner.

**What.**

- **The scanner.** One helper in the architecture test project. It reads C# string literals, not whole files, and takes four things from its caller: a term list, a file scope, a rule for which kinds of literal to skip, and a baseline file. A baseline entry holds path, term and count, and may carry a reason. A check fails only when a count rises. When a count has fallen, a message that does not fail the test says the baseline can be lowered.
- **This step's list: internal terms.** It covers every hand-written `.cs` file under `software/` that uses `IntoChat.Sdk.UI.Controls`. Files under devtools and the telemetry probe are exempt as developer diagnostics. Literals that are arguments of a neuron id, of an attribute or of an exception are skipped; for this list they are not copy.
- Start list: Orleans, grain, silo, Ring-0, PIN-Vault, neuron (as a word in copy), pgvector, MRL, OpenMLS, SFrame, FastCDC, Iroh, QUIC, "UI v5", HardDenyList, OwnerTrusted, interface names matching `\bI[A-Z][a-z]\w+`, raw IPv4 addresses, Windows drive paths.
- **D4's list: untrue claims, run by D4a.** D4 owns the words and commits the list in M1. D4a owns the run: the file scope, the skip rule, the ceiling and the two reasons its allow-list takes, with a baseline file of its own beside this step's. The list has to read attribute arguments, because screen titles and descriptions live there; that is why the skip rule belongs to the list and not to the scanner. A list can be limited to a set of files. This step ships the scanner able to take such a list. It does not write, keep or run D4's list.
- **C-S6.** Step C-S6, in M1, proves its copy part by a search, as D4 does. Its check on the scanner arrives with this step: the run of D4's list over the Settings and Chat packages starts once the first pull request below has landed. This step writes no list for it.
- **Fixture scan.** The internal-terms list is also applied to every string value in the view fixtures of B1. This is the more accurate check, because it also sees text built at run time.
- **Two pull requests.** The first holds the scanner with this step's list and baseline, and depends on nothing. The second adds the fixture scan and depends on B1.

**Reuse.** The file enumeration of `tests/IntoChat.Architecture.Tests.Unit/ArchitectureSourceScanner.cs`, whose existing match tests a whole file's text (`:115-126`), and the pattern in `tests/IntoChat.Architecture.Tests.Unit/ZeroEmojiInScreenTreesFacts.cs:11-39`. The Dart test `ui/test/architecture/ui_copy_and_error_hygiene_test.dart` stays for Dart code.

**Files.** `tests/IntoChat.Architecture.Tests.Unit/` (the scanner helper, a new facts file for this step's list, and its baseline text file).

**Done when.** The test on this step's list passes on the tree it lands on, with its baseline committed. Adding "Orleans" to any screen string fails it. Removing a hit without touching the baseline passes and prints the message. A test of the scanner registers a second list of two sample terms, limited to a set of files, with its own baseline, its own skip rule and one entry that carries a reason, and needs no change to the scanner. A fixture that contains a listed term fails the fixture scan unless the baseline allows it.

**Size.** S. The reader is the same for every list; the list, scope, skip rule and baseline are passed in.

**Depends on.** B1 for the fixture scan. The first pull request depends on nothing. Step D4a and the scanner check of step C-S6, both in M2, depend on it. Step D4, in M1, does not.

### B12. Write down how the apple-design rubric applies

On the first-to-cut list (DESIGN.md section 9, item 4).

**What.** Add a short section to `design/DESIGN.md` and one line at the top of `.agents/skills/apple-design/SKILL.md`:

- `design/DESIGN.md` and the exported tokens are the authority. The skill's seven rules are a review checklist. Its 562-line reference file describes marketing web pages and is background only.
- Type: nothing a person must read is under 12 px. Density is retired under DESIGN.md decision 9, so there is no exception. If the owner keeps density, Compact may use 11.
- Accent: one action accent for actions, selection and focus. The names in `AccentToken` are category colours for things a person labels, such as notebooks and tags. They are not used for buttons, status or decoration. Status uses the four status tokens with an icon.
- Borders: controls keep firm visible borders. Containers get one border per level; inside a panel, grouping is done by spacing, a hairline or a sunk surface. B5 enforces this.
- The pairing of density to type is written down only if the owner keeps density against decision 9: compact with Compact, comfortable with Default (14 px body), spacious with Comfortable.

**Reuse.** `design/DESIGN.md:14-19`; `.agents/skills/apple-design/SKILL.md:10-24`; `sdk/IntoChat.Sdk.UI/Theme/Colors.cs:33-48`.

**Files.** `design/DESIGN.md`; `.agents/skills/apple-design/SKILL.md`.

**Done when.** Both files state the order of authority and the three rules in under 30 lines in total, and `DocHygieneFacts` passes.

**Size.** S.

**Depends on.** DESIGN.md decision 9, taken as recommended unless the owner changes it.

### B13. One way for a C# screen to open "pick file" and "save file"

Added by DESIGN.md 6.9. Workstreams C and G use it: step C-C2 for chat attach, step G6 to save an exported bundle, and step G7 to open a bundle for "Install from file". Workstream H does not use it.

**What.**

- **One wire record, `FileDialog`:** kind (open or save), accepted extensions, whether several files may be chosen, a suggested name for save, a size limit, and for save a reference to content the kernel holds.
- **Carried by the three controls that can start a dialog:** `Button`, `FileDropZone` (its browse action) and `ChatComposer` (attach), as an optional property. There is no new node kind. When the property is present, the host opens the native dialog on the machine where the person pressed the control, and then sends the control's command with the result as its value.
- **Why not the existing signal:** the "request native file dialog" signal goes to every client subscribed to the brain's workspace stream. With one view shared by all clients, a dialog must open only where the person pressed.
- **The result:** one of picked, saved, cancelled, unavailable or failed with a reason. For picked, a list of file name, size and a content reference. The client's folder paths are not sent.
- **Content, not paths.**
  - Open: the client reads the chosen file and uploads it to the kernel in chunks. The kernel keeps it for a short time and answers with a reference. The screen opens the reference as a stream through one SDK call.
  - Save: the screen registers the bytes or a stream with the kernel and puts the reference in the record. After the person has chosen a place, the client downloads the content, writes it there and reports the outcome.
- **Kernel side:** two routes in the UI host package, one to receive and one to serve content.
  - They use the owner check that the neighbouring byte routes use. The brain id comes from the caller's session. There is no fallback to a fixed id, because after step E2 no new home has the id `owner` (DESIGN.md 6.2; see Risks).
  - They add no check of their own on the caller's address.
  - They declare no tunnel scope, so under DESIGN.md 6.4 a request that arrives by tunnel is refused. The tunnel does not exist until step E4 in M3; the refusal is then proven by step E4a's walk over every mapped route, not by a test of this step.
  - They enforce the size limit and a total cap, and drop unclaimed content after a short time. A reference can be used once and only by the brain and session that created it.
  - The content store reuses the chunked upload sessions if the UI host can reach them; otherwise it is a folder under the one home folder of step A7.
- **Client service:** the two picker calls report "not available" as something different from "cancelled". Today both become an empty result.
- **Linux:** add `pickFiles` and `pickSaveFile` to the Linux runner with GTK's native file chooser. (`GtkFileChooserNative` is recalled from the public GTK 3 documentation; it was not looked up or run for this file, and the builder confirms it against the GTK version the runner links.) The cluster's kernel has no display and runs no client (DESIGN.md 6.13), so no dialog is ever asked for there.
- **Client and kernel on one machine.** A desktop app attached to a kernel on another machine is not supported in this iteration (DESIGN.md section 3), and no line of this step proves it. Content still moves, and not a path, because one view is shared by every client of a brain and the kernel must never read a path that a client names.
- **Web client:** the result is "unavailable", and the control is drawn disabled with a hint.
- **Only the session that pressed.** A dialog opens only when a person presses the control at a client, and a file result is accepted only with a reference the kernel issued to that session. The Assistant's screen tool refuses controls that carry a `FileDialog` (step C-A3c), so it cannot attach or import a file. Picking a file is not one of the person-only actions of DESIGN.md 6.6 and does not call step E4b's check. Consenting to a bundle import is one; that check is in step G7.
- **Size limits.** The screen sets the limit on its control. The consumers' files state 8 MB for a chat attachment (C-C2) and 1 MiB for a knowledge bundle (G6, G7). The kernel's total cap is set once from the largest of these. No backup archive moves through this control.
- **Not changed:** the ArtCraft picker and its folder leases; the Files app's own picker.

**Reuse.** The Dart picker calls at `ui/lib/runtime/window/desktop_window_service.dart:303-354`. The macOS panels at `ui/macos/Runner/AppDelegate.swift:726-790` and the Windows dialogs at `ui/windows/runner/flutter_window.cpp:416-520`. The host branches that send a command with no value today: `ui/lib/runtime/host/control_view_host.dart:219-230` and `:339-341`. How a command carries a value: `ui/lib/wire/ui_command.dart:17-18`. The C# records: `sdk/IntoChat.Sdk.UI/Controls/Inputs.cs:507-538` (`FileDropZone`) and `sdk/IntoChat.Sdk.UI/Controls/Actions.cs:31-60` (`Button`). The owner check used by a neighbouring byte route: `software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:213-214`, which calls `BrainRouteGroups.Decide` (`sdk/IntoChat.Sdk.Identity/Http/BrainRouteGroups.cs:58-70`). Chunked upload sessions: `sdk/IntoChat.Sdk.Storage/IStorageUpload.cs:3-12` and `sdk/IntoChat.Sdk.Storage/StorageUploadSessions.cs`. The dialog kind names: `sdk/IntoChat.Sdk.Storage/Signals/FileSignals.cs:9-15`.

**Files.** `sdk/IntoChat.Sdk.UI/Controls/` (the record and the three controls; a screen-side helper to open a reference and to register content); `ui/lib/wire/nodes/` and `ui/lib/wire/parsers/`; `ui/lib/runtime/host/control_view_host.dart` and the button branch of the view host; `ui/lib/runtime/window/desktop_window_service.dart`; `ui/lib/runtime/transport/kernel_client.dart`; `software/intochat/ui/` (the two routes); `ui/linux/runner/my_application.cc`.

**Done when.**

- A C# round-trip test serialises a `Button`, a `FileDropZone` and a `ChatComposer` that each carry a `FileDialog`, and a Dart test reads every field back. This guards the hand-written Dart node classes.
- A Flutter widget test with a fake window service and a fake kernel client: pressing a button with an open record calls the picker with the extensions, uploads the bytes, and sends the command once with the outcome picked, the file name and the size. A cancel sends cancelled and uploads nothing. A missing host method sends unavailable. A file over the limit sends failed with the reason and uploads nothing.
- A kernel test: upload, then open by reference, returns the same bytes. A second open is refused. A reference from another session is refused. An upload over the limit is refused. Unclaimed content is gone after the expiry, shown with a fake clock. A caller to whom the owner check gives no standing on the brain is refused. A request that names no brain is refused and gets no default brain.
- A spec with a sample screen: after a pick, the handler reads the bytes; for a save, the client test writes the same bytes to the chosen temporary path.
- By hand on a Mac: pick a file and save a file through a sample control.
- By hand on a Linux desktop and on Windows: the same. Each needs a person with that machine; the pull request says which were done.

**Size.** L. It crosses the SDK, the Dart wire, the host, the kernel routes and one native runner.

**Depends on.** B5a. Step E2, in M1, for the brain id of a session. Step A7 if the content store is a folder. Workstream E's lane reviews the two routes, because kernel HTTP security is E's (DESIGN.md 6.9); that review does not wait for E4 or E4a. It has no dependency on B6 to B12, so it can be built earlier if step C-C2 needs attach sooner.

## Review findings and how each was resolved

### Problems found by the review

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| P1 | Blocker | Tokens resolved in the shared string helper, with unknown tokens rejected at encode time, would corrupt or block screens that show user content. | Changed B1a and B7. Tokens are carried only in named label properties, resolved where those are rendered, never in `value`, `text`, `code`, `key`, `args`, titles or subtitles. Nothing is rejected at encode time. Collapsing the five string helpers is cut. |
| P2 | Major | Three fixtures cannot be the same on every machine; "fixed ids" has no seam. | Changed B1: nine machine-independent screens first, id patterns normalised by the helper, a fixed clock. Added B1a for Chat and Command Center. Mesh is left out of B: step E7 adds that fixture itself, in B1's format, and B1's README gives the format (DESIGN.md 6.9). Spaces and Gallery later left the list because step D2 declares them Hidden. |
| P3 | Major | Moving twelve roots onto `Layout.Page` breaks modals and drawers in six screens. | Changed B4: the helper and the move are cut. The page frame is a host default. `Column` roots keep the overlay lift. `Column.MaxWidth` is the per-screen choice, and the overlay path now carries it. |
| P4 | Major | Cancel as a close intent would stop clearing the staged secret, would do nothing in the secure window, and would drop the capture guard. | Changed B8, pull request 2: Cancel stays a server command that clears and then asks the host to close; both paths have a real close; the clear is also sent on dismiss; the guard moves to the host frame. |
| P5 | Major | The measured flow row needs widths the kit cannot give cheaply. | Changed B3: a rule by node kind and a width estimate inside the existing branch. No new render object. The sized-wrap fallback is named. |
| P6 | Major | Dark content under a light native title bar; new windows paint the default theme first; every window would start every pump. | Changed B6: a native appearance call on three platforms, launch arguments and a remembered last value for the first frame, a narrow subscription, a projection read after reconnect. |
| P7 | Major | The bless job cannot push or re-trigger checks; a test config at `ui/test` changes all tests; Settings panes need multi-view fixtures; fixtures hold no window size; the job limit is 10 minutes. | Changed B1 (bundle with sizes and child views) and B2 (config only in `ui/test/goldens`, two bless paths, fork behaviour stated, time limit raised). |
| P8 | Major | Fixtures and goldens would block every pull request of three other workstreams. | Changed B2: report only until B3 to B5 have merged, then a gate. The rebase rule is written down. The cost is listed under "Needs from other workstreams". |
| P9 | Minor | The Chinese, Japanese and Korean part of the glyph golden proves nothing; the font-size guardrail would hit 49 literals, not 22. | Changed B5: a unit test on the fallback list plus a hand check; the golden keeps Latin, Cyrillic and key glyphs; the guardrail uses a baseline that may only go down. |
| P10 | Minor | Done-when cited a width no golden renders; padding sent from C# cannot be the client's density token; a default minimum item width changes every grid; a fixed cap narrows boards; `Column.Extents` is public. | Changed B4: a widget test for the cap; padding is the host's; `MinItemWidth` is opt-in with a 72 px floor otherwise; `MaxWidth` zero means full width; the removal is named as a breaking change. |
| P11 | Minor | One call site is an HTML page; two are whole sentences; "this device" has two meanings in Files. | Changed B7: the page's own script chooses; sentences are rewritten neutral with the token only in the key cap; the device token is only for client dialog labels; the local mount gets the kernel host's name. |
| P12 | Minor | Apple's documentation already answers the panel question; `canBecomeMain` alone may not be enough. | Changed B8, pull request 4: three checks and the fuller fix, or a plain window subclass. |
| P13 | Minor | A repository-wide Dock uniqueness test does not fit independent packages; the Companion pane belongs to Settings. | Overruled by DESIGN.md 6.9 for the Dock part: step D2 fixes the Dock values and step D1 adds the uniqueness test, and B8 no longer touches Dock values. The Companion pane edit is made by B in B7 after step C-S1, and C's lane reviews it. |
| P14 | Minor | Treating an `Extents` mismatch as a plain row could overflow; the list of changed rows is not reliable. | Changed B3: the wrap fallback stays, with a debug assertion and a spec-time count check; the list is recounted from fixtures. |
| P15 | Minor | The token step needs a running FigCraft; the design file diff is invisible; density should be decided first. | Split into B9 (no design tool) and B9a (owner's yes and FigCraft). Compact sizes follow DESIGN.md decision 9. |
| P16 | Minor | The reference sheet is more than was asked and of low use. | Changed B10: pictures only, with B9a; the contact sheet, index file and CI artifact are cut. |
| P17 | Minor | The interface pattern matches ordinary words; non-copy literals are scanned; failing on a fall forces shared edits. | Changed B11: a tighter pattern, skipped literal kinds, fail on a rise only, the fixture scan as the accurate check. |
| P18 | Minor | The pump would fire for unrelated saves. | Changed B6: the pump remembers the last values sent and stays silent when unchanged; the client handler is idempotent. |

### Steps the review said were missing

| # | Missing step | What the design now does |
| :-- | :--- | :--- |
| M1 | Native window chrome must follow the chosen theme. | B6 (g). |
| M2 | First-frame theme for new windows. | B6 (c). |
| M3 | Overlay handling for non-Column roots, or drop the move. | The move is dropped (B4). |
| M4 | Fixture format as a bundle, and a fake repository that serves children. | B1 (bundle) and B2 (fake repository). |
| M5 | Determinism rules for fixtures and which screens are excluded. | B1. |
| M6 | The C# half of the token step before the Chat and Command Center fixtures. | Added B1a. |
| M7 | Bless workflow details. | B2. |
| M8 | Secure prompt close path. | B8, pull request 2. |
| M9 | Re-read the projection after reconnect; confirm the stream survives sleep. | B6 (f) and its hand check. |
| M10 | A narrow event subscription for secondary windows. | B6 (e). |
| M11 | Read the Windows and Linux runners. | Added B5a, before B6 and B8. |
| M12 | Say what other readers of the view JSON see. | B7: raw tokens, and one C# function that turns them into neutral words. |
| M13 | Decide density before writing Compact sizes and the pairing. | DESIGN.md decision 9 recommends retiring density. B6, B9a and B12 are written for that answer and say what changes if the owner keeps density. |
| M14 | Split the shell step into separate pull requests. | B8 is separate pull requests, each with its own done-when: the four the review asked for, and a fifth for the Local Network usage text. |

### Things the review said were oversized or unneeded

| # | Item | Outcome |
| :-- | :--- | :--- |
| U1 | Reference index, contact-sheet tool, CI artifact | Cut. B10 keeps the pictures only. |
| U2 | `Layout.Page` and moving twelve screens | Cut. Deferred until a screen is reworked. |
| U3 | The custom flow row render object | Cut. Replaced in B3. |
| U4 | Architecture fact for unique Dock values | Not a B item. Step D1 adds it (DESIGN.md 6.9). |
| U5 | Three-way theme control in Command Center | Cut. The fake toggle is deleted and the search row opens Settings. |
| U6 | Chinese, Japanese and Korean line in the golden | Cut. |
| U7 | Failing the copy check when a count falls | Cut. |
| U8 | Goldens as a merge gate from the first day | Changed: report only first. |
| U9 | Edits to the Companion pane | Made by B in B7, after step C-S1 has kept the pane, and reviewed by C's lane. |
| U10 | The FigCraft round trip as one step | Split into B9 and B9a. |

### Size corrections from the review

| Step | Original | Now | Note |
| :--- | :--- | :--- | :--- |
| B1 | M | L | as the review said |
| B2 | M | L | as the review said |
| B3 | M | M | with the simpler rule |
| B4 | M | M | reduced scope |
| B5 | M | M | with the baseline |
| B6 | M | L | as the review said |
| B7 | M | M, plus B1a at M | the review's L, split in two |
| B8 | M | L, in five pull requests | as the review said |
| B9 | M | S, plus B9a at M | the review: the first half alone is S |
| B10 | S | S | reduced; first to cut |
| B11, B12 | S | S | fair |

### Changes made to obey DESIGN.md section 6

| Section | What changed here |
| :--- | :--- |
| 6.2, identity | The kernel host's disk is labelled with the device display name from step E2, which is in M1 (B7). B13's routes take the brain id from the caller's session and have no fixed fallback. |
| 6.4, access by tunnel | B13's two routes declare no scope. That a tunnel request is refused is proven by step E4a in M3, not by a test of B13. |
| 6.6, person only | B13 accepts a file result only with a reference issued to the pressing session. Picking a file is not a person-only action and does not call step E4b's check. The vault prompt keeps its capture guard (B8). The handler check on answering the secret prompt is step C-S1a's, built on step E4b's check; B8, pull request 2, changes only the frame and Cancel. The mark from step C-S1 is never the check. |
| 6.8, readiness | Spaces and Gallery are Hidden after step D2 and have no fixture (B1) and no reference picture (B10). Onboarding and the vault prompt are unlisted, not Hidden, and keep theirs. |
| 6.9, Mesh Devices screen | The mesh fixture is not a B item. Step E7 adds it in B1's format. |
| 6.9, `software/intochat/chat/Internal/ChatScreen.cs` | The two edits there (B1a and B8) are made by B and reviewed by workstream C's lane. The "Worked" button is step G3's, after C wave 2; B7 only draws the bubble's actions slot on a reply, in Flutter. |
| 6.9, Settings package | The Appearance rows (B6), the keyboard and companion pane strings (B7) and the vault screen (B8) are edited by B inside the pane structure of step C-S1 and reviewed by C's lane. The vault screen file is edited in the order D2, C-S1 and C-S1a, then B8 pull request 2, and the label is "Vault", decided by C-S1. Removing the state-only "Minimize to Tray" toggle is C-S1's. |
| 6.9, Dock order | Removed from B8. Step D2 fixes the values and step D1 adds the uniqueness test. |
| 6.9, copy scanner | B11 builds the one scanner, in M2. Step D4 commits the list of untrue claims in M1 and proves its sweep by a search. Step D4a runs the list there in M2. Step C-S6's scanner check arrives with B11. |
| 6.9, `ScreenAttribute` | B4 lands after step D1 and adds nothing to the attribute. |
| 6.9, macOS runner | Step A14 is made by workstream A, reviewed by the owner of B8, and lands after B8's pull request 1. Workstream E's runner edits are reviewed and ordered by the owner of B8. The Local Network usage text is B8, pull request 5; it does not depend on step E6, which checks the text when discovery lands. |
| 6.9, pick-file control | Added B13. Its users are C (C-C2) and G (G6, G7). H does not use it. |
| 6.9, kernel HTTP security | The two routes of B13 are reviewed by workstream E's lane, add no address check and are closed to tunnel peers. |
| 6.10, Usage | Nothing in this workstream touches the Usage app. |
| Section 3, non-goals | B13 drops the lines that needed a client on one machine and the kernel on another. |
| Section 10 | The decisions below point at decisions 5, 9 and 10. The steps are written for the recommended answers. |
| Section 15, app product briefs | Not planned here. A fixture follows the state a screen has: a screen that is Hidden or deleted has none (B1). |

### From the cross-workstream check

| Finding | Outcome |
| :--- | :--- |
| Native open and save dialogs are assumed by C and G and owned by nobody. | B13. |
| Nobody owns the Windows and Linux shell. | B5a reads them. Fixes beyond titles, appearance and file dialogs are not taken on; B5a lists what it finds. |
| Nobody owns onboarding or a per-screen review by a person. | Not accepted into this workstream. Onboarding gets a fixture and a golden. The owner's acceptance pass at each milestone (DESIGN.md section 13) is the per-screen review. |

## Decisions for the owner

Approving DESIGN.md accepts the recommendations below (DESIGN.md section 10). The steps are written for the recommended answers; where another answer changes a step, the step says how.

| # | Question | Options | Recommendation | DESIGN.md section 10 |
| :-- | :--- | :--- | :--- | :--- |
| 1 | Which Appearance options stay visible once they are really wired? | (a) All: mode, palettes, three densities, Reduce Motion. (b) Mode, palettes and Reduce Motion; retire density. (c) Only mode and Reduce Motion. | (b), which is what decision 9 recommends. Wiring costs the same either way. Density changes every control size, and goldens cover one density only. Reduce Motion is not in question: it stays as an accessibility switch. B6, B9a and B12 are written for (b). | Decision 9 |
| 2 | May an agent edit the FigCraft file so its colours and small type sizes match what the app ships? | (a) Yes, through the MCP, then re-export (B9a). (b) No; a designer redoes the contrast work in FigCraft first. | (a). By the designer's reading, the design file's current values would not meet the contrast rule that CI applies to the shipped values. With (b), the file called the source of truth stays the stale copy until a designer redoes the work. B9 does not wait for this answer; B9a does. | Decision 9 |
| 3 | How does the apple-design skill sit next to `design/DESIGN.md`? | (a) Its rules are a review checklist; `design/DESIGN.md` wins. (b) The rubric becomes the authority. (c) Delete the long reference file. | (a). | Decision 9 |
| 4 | Deletions in this workstream. | The state-only Dark Mode toggle and its state field; the `toggleTheme` branches nothing sends; the duplicate token copies in `design/exports`; the public `Column.Extents` property of the SDK, which is a breaking change for anyone using the package. | Delete all. Everything stays in git history. | Decision 5 |
| 5 | How are goldens blessed? | (a) Authors run the container command; the manual job is a convenience and needs an empty commit afterwards. (b) Also store a token so the job's push re-runs checks by itself. | (a) to start. It needs nothing from the owner, so B2 goes ahead with it. Revisit if the friction is high. | Decision 10 covers credentials, which only option (b) would need. Section 10 does not name this question. |

Settled by DESIGN.md section 6, and no longer questions for this file: who fixes the Dock order (step D2), who builds the copy scanner (B11), who adds the Mesh Devices fixture (step E7), whether a client attached to a kernel on another machine is supported in this iteration (no), whether Reduce Motion stays (yes), what the vault is called ("Vault", step C-S1), who checks the caller of the secret prompt (step C-S1a, on step E4b's check), and when the list of untrue claims first runs on the scanner (step D4a, in M2).

## Calls the designer made

- The row change is made in the Flutter host, not in the call sites. A row with no fill child is drawn exactly as today. The designer's list of rows expected to change, to be recounted from fixtures: `software/artcraft/suite/Internal/ArtCraftHubScreen.cs:102`; `software/intochat/calculator/Internal/CalculatorScreen.cs:173`; `software/intochat/gallery/Internal/GalleryScreen.cs:157`, `:190` and `:205`; `software/intochat/marketplace/Internal/MarketplaceScreen.cs:180`; `software/intochat/memory/Internal/BrainMemoryScreen.cs:153`; `software/intochat/spaces/Internal/SpacesScreen.cs:188`; `software/intochat/tasks/Internal/TasksScreen.cs:150` and `:171`; `software/intochat/mesh/Internal/MeshDevicesScreen.cs:175` and `:188`; `software/intochat/settings/Internal/Panes/CompanionSettingsScreen.cs:78`. Gallery and Spaces are Hidden after step D2 and have no fixture, so their rows are covered by widget tests only. Headings hug, so "title left, actions right" still needs `Justify`.
- The page frame is a host default. There is no new wire node and, after the review, no page helper.
- `Column.Extents` is deleted, not implemented. Nothing sets it and `DockPanel` already fills height.
- Neutral tokens are resolved on the client, only in named label properties. The client does not report its operating system.
- The native title bar stays the only title bar. The rule becomes: the screen name appears only in window chrome.
- Close on macOS keeps hiding the primary window so the kernel stays up.
- The vault is called "Vault". Step C-S1 decides the word; this workstream uses it in the text it owns (B8, pull request 2). The other hits of "PIN-Vault" go down through the copy baseline, by the owners of those files.
- Goldens are blessed on Linux only and cover the two default themes at comfortable density. Runs on a Mac are previews, because text is drawn differently per operating system.
- The design file is compared with Flutter by a person. Flutter is compared with Flutter by goldens.
- The seven FigCraft pages that are not bound to tokens are treated as sketches (DESIGN.md section 3). For those screens the golden is the baseline.
- The duplicate token copies are deleted. The git diff of the two consumed files is the review.
- The type floor is 12 px. `AccentToken` names are category colours. Nested panels lose their border.
- The copy check lands as a ratchet, so it can merge before each workstream has cleaned its own strings.
- Appearance stays stored per brain. Two people on one brain share a theme; "Auto" still follows each device's own system.
- The result of a file dialog is content, not a path. The kernel never reads a path a client names. The cost is that a large file on the same machine is copied once over the local connection.
- The file dialog is described on the pressed control, not sent as a workspace event, so it opens on one client only.
- The Linux dialogs are added to the existing runner. No file picker package is added to `ui/pubspec.yaml`.
- Fixtures cover listed screens only. Spaces and Gallery get none while they are Hidden. Mesh Devices gets one when step E7 binds it.
- B makes its own small edits in files that workstreams C and D own, and the owning lane reviews them. DESIGN.md 6.9 says this for the Settings package; the same rule is applied here to `software/intochat/chat/Internal/ChatScreen.cs` and to the two Files builders, so that each edit has one author.
- The native window title is the tile title, with no "Preview" word in it, matching step D1.
- Another workstream's edit under `ui/macos/Runner` is made by that workstream; the owner of B8 reviews and orders it.
- The actions slot on an assistant reply is drawn by the kit (B7), so that step G3 only has to fill it.
- The file dialog is built for a client and a kernel on one machine, which is the only arrangement in this iteration. It still moves content and never a path.

## Risks

- B3 does not measure children. A compact child much wider than the nominal width, at a window width just above the estimate, can overflow. The fixtures cover a limited set of screens. Widget tests, the existing all-nodes overflow tests and the named fallback are the protection.
- Goldens can flake on animation, Lottie, clocks or fonts. Fixtures are seeded and motion is reduced; time to stabilise is part of B2's size.
- Goldens and fixtures add work to every pull request that changes a covered screen. Report-only mode softens this until B3 to B5 have merged.
- B9a and B10 need the FigCraft MCP, which answers only while the app runs with `--dev` on a local machine, and a design file with no unsaved edits. Bulk editing of variables through the MCP is not confirmed.
- A re-export may change values nobody chose (the focus ring alias and the `borderSpecular2` name).
- Dart node classes and parsers are written by hand, and the wire check compares only node kind names. A new field (theme mode, `MinItemWidth`, `FileDialog`) can be added on one side and missed on the other. Each has its own round-trip test for that reason.
- The macOS items (window class, titles, key monitor, vault sheet, live theme across windows, the Local Network prompt) cannot be proven in Linux CI. A person must check on a Mac and attach screenshots. The Windows and Linux parts of B5, B6 and B13 need people with those machines and may stay open.
- Each secondary window runs its own Flutter engine, and on Linux its own process. A live theme change arrives per engine, so windows may switch a moment apart.
- Several screens render hard-coded demo data. Their goldens prove layout, not that the screen is honest. Workstream D owns honesty.
- `warm-ink` is always dark. Once appearance is wired, choosing it with Light would look like a defect; B6 (j) writes the note on its row for that reason.
- B makes small edits in files that workstreams C and D own: `software/intochat/chat/Internal/ChatScreen.cs`, four files of the Settings package and the two Files builders. `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs` is edited by B1a, by B6 and by step D1. If these are not sequenced with C's waves and with D1 and D4, they conflict.
- B13 moves file content through the kernel. Its consumers' limits are small as their files state them (8 MB in C-C2, 1 MiB in G6 and G7), and the total cap is set from those. A larger consumer would need the chunked path looked at again.
- A client attached to a kernel on another machine is not supported in this iteration (DESIGN.md section 3). B13 never asks the kernel to read a client's path, but nothing proves it across two machines.
- Milestone order, B11 and the claims check. B11 is in M2. Step D4 is in M1 and does not wait for it: D4 proves its sweep by a search, and so does step C-S6. The run of D4's list on the scanner is step D4a, in M2, after B11's first pull request. No pull request of B11 has to land early. Between D4 and D4a nothing but review keeps a removed claim from coming back.
- Milestone order, B8 and the vault screen. Pull request 2 of B8 waits for step C-S1a, which is in M2 and depends on step E4b. If E4b is late, pull request 2 is late with it; the other four pull requests are not.
- Milestone order, B7 and G3. Both are in M2. G3 depends on B7 for the actions slot on a reply. If B7 slips, G3 slips with it.
- Milestone order, B8 and F7. B8 is in M2. Step F7 is in M1 and its check of a packaged Mac build may need the Local Network usage text. Pull request 5 of B8 depends on nothing and merges when F7 asks for it. The step stays in M2.
- Milestone order, B13 and the tunnel. B13 is in M2; the tunnel (E4) and the walk over every route (E4a) are in M3. No test of B13 can mark a request as arriving by tunnel, so that refusal is E4a's to prove.
- Code against DESIGN.md 6.2. The byte route that B13 takes its owner check from falls back to the fixed brain id `owner` when a request names none (`software/artcraft/suite/Internal/ArtCraftWebEndpoints.cs:213`; the constant is at `sdk/IntoChat/Software/IntoChatOSNames.cs:5`). After step E2 no new home has that id. B13's routes take the id from the caller's session and have no fallback. The ArtCraft route itself is not changed by this workstream.
- The vault prompt's caller check. DESIGN.md 6.6 makes answering the secret prompt person-only. Three mechanisms sit near that prompt and only the first is the check: the presence check of step E4b, which step C-S1a calls in the handler; the existing person-only attribute, which admits a loopback caller today and which E4b changes to require the presence token; and the mark from step C-S1, which only keeps the Assistant's screen tool away. The code shows two more things on this screen: an owner-surface attribute on the class and a message when the vault refuses a write (`software/intochat/settings/Internal/SecureVaultWindowScreen.cs:49`, `:172-181`). Neither is the presence-token check. B8, pull request 2, rewrites the same file's cancel path and frame after C-S1a, and a builder must not read any of the other four as the check or remove one while reframing.
- Code against the ruling on the vault's name. The label is "Vault" everywhere (step C-S1). The code and the design document show other words today: "PIN-Vault" in the screen's titles (`software/intochat/settings/Internal/SecureVaultWindowScreen.cs:50`, `:71`), in the Flutter window title (`ui/lib/shell/intochat_app.dart:332`) and in the model picker's hint (`ui/lib/controls/overlays/ic_provider_model_picker.dart:285`); "Secret Vault" in a menu item (`ui/macos/Runner/MenuBarController.swift:95`) and in the product-word list (`design/DESIGN.md:55`). C-S1 changes the Settings package. B8, pull request 2, changes the other four places.
- Code against the question of step G3. By the reading of the code the Flutter bubble draws actions only in a user bubble (`ui/lib/controls/display/ic_chat_bubble.dart:193-234`, `:352-357`), so B7 is expected to add the slot to replies. Nothing was run. If the golden of the Chat fixture shows otherwise, B7 keeps only its widget test.
- The app product briefs (DESIGN.md section 15) may change which screens are listed at M1, for example Tasks Hidden at M1. A Hidden screen has no fixture. B3's first proof line uses the tasks golden and B4 has a widget test of the Tasks board. If Tasks is Hidden at M1, B3 proves the same row on another listed fixture or in a widget test, and the tasks fixture is added by the step that lists the screen again.
- Another session was committing to this working tree while it was read (DESIGN.md section 4). Line numbers may move. Work starts from a green `master` in separate pull requests.

## Needs from other workstreams

| From | Step on their side | What |
| :--- | :--- | :--- |
| A | A1 to A4 | A green trunk before B1. |
| A | A's lane (workflows) | Review of B2's edit to `.github/workflows/_ci-flutter.yaml` (the golden step and a longer time limit) and of the manual bless workflow. |
| A | A11 | A11's boot check includes that each desktop bundle holds the four font families the goldens assume. |
| A | A14 | The launcher cleanup in `ui/macos/Runner`, made by A in its own pull request and reviewed by the owner of B8. It lands after B8's pull request 1. |
| A | A7 | The one home folder, if B13's content store is a folder. |
| C | C-S1 | The pane structure, the Companion pane kept under Appearance, the removal of the state-only "Minimize to Tray" toggle, and the label "Vault" across the Settings package. It lands before B6 (j), before B7's Settings edits and before B8, pull request 2. |
| C | C-S1a | The handler check on answering the secret prompt, in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`, built on step E4b's check (S, M2). It lands before B8, pull request 2, which adds no check. |
| C | C-S6 | Its M1 proof is a search. Its check on the scanner arrives with B11, in M2. |
| C | C's lane | Review of B's edits in C-owned files: the shortcut token line (B1a) and the chat header text (B8) in `software/intochat/chat/Internal/ChatScreen.cs`; the Appearance rows (B6); the keyboard and companion pane strings (B7); the vault screen (B8, pull request 2). |
| C | C-A3b, C-A3c | The screen read tool calls the neutral-words function of B7. The screen act tool does not act on controls that carry a `FileDialog`, or on the vault prompt. |
| C | C-C2 | Chat attach uses B13 and sets its own size limit. Say early if attach is needed before M2. |
| D | D1 | Before B4. D1 also adds the Dock uniqueness test and keeps "Preview" out of titles. |
| D | D2 | Dock order is D2's. D2 declares Spaces and Gallery Hidden, so B1 holds no fixture for them. D2's edit in the vault screen file is the first of the four there (D2, then C-S1 and C-S1a, then B8 pull request 2). |
| D | D4 | D4, in M1, removes the untrue statements, commits the list of claims and proves its sweep by a search. It does not wait for B11. D4 lands before B7's edits in the two Files builders, and D's lane reviews those edits. |
| D | D4a | D4a, in M2, runs D4's list on B11's scanner with its own baseline. It needs B11's first pull request. |
| D | D8 | D8 can read B1's calculator bundle in place of a hand copy; B1 is a milestone ahead of it. |
| D | D9 | The Memory screen's drop zone says "drop or select" while the control only has a browse button; the text should say "select" until drop exists. |
| D | any step that touches a screen | `MinItemWidth` and `Column.MaxWidth` set when a screen is touched. Own strings cleaned until B11's baseline reaches zero. |
| E | E2 | The device display name, for the kernel host's disk label (B7). The unique brain id, for the session check of B13's routes. |
| E | E4b | The person-only check that step C-S1a calls in the secret prompt's handler. B asks E4b for nothing directly; B8, pull request 2, waits for C-S1a. |
| E | E's lane, then E4a | A review of B13's two routes in M2. In M3, E4a's walk over every mapped route covers them. |
| E | E6 | Nothing before B8: pull request 5 does not depend on E6. E6 checks the Local Network usage text when discovery lands, in M3, and makes any change to the sentence or to Bonjour service types in its own pull request, which the owner of B8 reviews. The "access is off" status stays E6's. |
| E | E7 | E7 adds the Mesh Devices fixture in B1's format and blesses its goldens. |
| E | E5, E12 | Their edits under `ui/macos/Runner`, as E's file names them, reviewed and ordered by the owner of B8. |
| F | F7 | Whether the packaged Mac build needs the Local Network usage text, what the text must cover, and any Bonjour service types. |
| F | F14 | F14 adds its own cluster-card fixture state with B1's helper and blesses its goldens. B is not asked to confirm that the status pill and the row controls cover the card's states; the golden of that fixture shows it. |
| G | G3 | G3 puts "Worked" in the bubble's actions slot on an assistant reply. It depends on B7, which draws that slot where B1's Chat fixture shows it missing. |
| G | G6, G7 | Use B13 to save an exported bundle (G6) and to open one for install (G7), each with its own size limit. |
| H | none | H does not use B13 (DESIGN.md 6.9). A fixture for H's own screen rows is added by H with B1's helper. |
| All | every pull request that changes a covered screen | Refresh its fixture in the same pull request, bless the goldens on Linux, and never merge PNG files. |
| Nobody | | Nothing is needed in `framework/src`. Nothing here waits for the private cloud repository. |

## Changes in the reconciliation pass

**First pass.** Each line gives the change and the ruling (R1 to R16), consistency-report item (CR) or builder-check question (BC) behind it.

- Header: the cut list reads B9a, B10 and B12; M2 has the master's name; one sentence gives both commits. CR 2.4, CR 7.15, R12, R16.
- Steps: the count by size is stated once, at the top. 16 steps: 5 small, 6 medium, 5 large. R12, CR section 6.
- B1: the first list went from nine screens to seven. Spaces and Gallery are left out because step D2 declares them Hidden, and the wait on D1 to D5 is gone. R8, R2.
- B1, B2: step E7 adds the Mesh Devices fixture in B1's format; the README states the format and the golden test reads every bundle. R9, CR 3.12, CR 4.5.
- B1a and B8, pull request 1: the two edits in `software/intochat/chat/Internal/ChatScreen.cs` are made by B and reviewed by C's lane. R9 names the Settings edits; the same rule is applied here so that each edit has one author. CR 3.17.
- B2: workflow edits are reviewed by A's lane. DESIGN.md section 8 (lanes).
- B6: density is not wired and its rows are removed, following decision 9 as recommended; the Appearance rows are edited by B and reviewed by C's lane, with a "done when" line for the pane; the promised time in the hand check is gone. R14, R9, R12, BC 7, CR 3.17.
- B7: step E2 is named and is in M1; the keyboard and companion pane strings are made by B after step C-S1; the Files edits follow step D4; step C-A3b is named as the caller of the neutral-words function. R5, R9, CR 2.11, CR 3.17.
- B8: the Dock fix is dropped; pull request 5 adds the Local Network usage text; step A14 and workstream E's runner edits are made by their workstreams and ordered by this step's owner; the vault edit is made by B and reviewed by C's lane; the person-only check is named as step E4b's. R9, R1, CR 3.1, CR 3.13, CR 3.17, BC 1.
- B9a, B10, B12: marked as first to cut; decision numbers point at DESIGN.md decision 9; the density conditions are written for "retired". R14, R16, CR 2.4.
- B10: no reference picture for Spaces. R8.
- B11: it is the one scanner. Step D4 supplies its own list and runs it here; the skip rule belongs to the list; the step is two pull requests so that D4 can use the first. R9, CR 3.2.
- B13: its users are C and G only; the "kernel on another machine" bullet and proof line are dropped; the tunnel refusal is step E4a's proof; the brain id comes from the session; "owner only" is reworded so that it does not claim a person-only action; the cluster wording follows the one-kernel ruling; consumer size limits are stated. R9, R1, R4, R5, R7, CR 1.10, CR 2.11, CR 3.14, BC 1, BC 5.
- Review tables: P2, P13, P15, M13, M14, U4, U9 and the B8 size row are corrected; the table for DESIGN.md section 6 is rewritten. CR 4.5, CR 3.1.
- Decisions for the owner: each row names its decision in DESIGN.md section 10 (5, 9 or 10); settled questions are listed once and removed as questions. R14, BC 7, CR 7.5.
- Risks: the lines about workstream H and about an unsettled two-machine arrangement are removed. Three milestone-order lines, one code conflict with path and line, and the vault check seam are added. R16, R5, R1.
- Needs: every row names the step on the other side, and nothing waits for the private cloud repository. R9, R13.
- Facts: fact 21 says whose fix it is; facts 34 and 35 are added for the usage text and the owner check. R9, R5.
- Wording: bare file names became repository-relative paths (B1a, B5a, B6, B9, B9a, the designer's row list); no sentence promises a time. R12, CR 5.5.
- Line endings: the file was LF on disk when read and is written with CRLF, as `AGENTS.md` section 2, rule 6 asks for `.md`.

**Second pass.** Each line gives the change and the ruling (R17 to R48) or recheck-report item (RR) behind it. Where a line here differs from the first pass, this one holds.

- B8, pull request 2: it fixes only the frame and Cancel. The handler check on the secret prompt is step C-S1a's, built on step E4b's check. The order in the vault screen file is D2, then C-S1 and C-S1a, then this pull request, and "Depends on" says so. Risks names the three mechanisms of DESIGN.md 6.6 and which one is the check. R18, R23, RR 1.3, RR 3.9, RR 7.1.
- B8, pull request 2, and "Calls the designer made": the label is "Vault", decided by step C-S1. B uses it in the four places it owns. The places where the code and the design document show other words are in Risks with path and line. R23, RR 3.1.
- B8: step A14 is made by workstream A, reviewed by this step's owner, and lands after pull request 1. R27, RR 3.5.
- B8, pull request 5: no dependency on step E6, and no "again at E6" in the done-when. E6 checks the text when discovery lands. R44, RR 4.5.
- B11, Approach item 7, both scope lists, Risks and Needs: D4 (M1) commits the list, proves by a search and does not wait for B11. D4a (M2) runs the list on B11's scanner. C-S6's scanner check arrives with B11. The risk that asked for an early pull request is replaced. R22, RR 2.4, RR 3.11, RR 4.2, RR 7.4.
- Fact 36, B1a, B2, B7 and a Needs row for G3: the Chat fixture holds a bubble with actions and its golden shows whether the slot is drawn. B7 draws it on an assistant reply where it is missing, with a widget test. G3 depends on B7. R36, RR 3.17.
- Needs row A11: worded as A11's boot check of each desktop bundle. R37, RR 3.18.
- Needs row F14: F14 adds its own cluster-card fixture state. B confirms nothing about control coverage. R41, RR 3.22.
- Needs rows C-S1, C-S1a, C-S6, D2, D4, D4a, E4b, E6 and F7: restated to match the lines above. R18, R22, R23, R44.
- "Changes made to obey DESIGN.md section 6" and the list of settled questions: the rows for 6.6, the Settings package, the chat screen file, the copy scanner and the macOS runner follow the lines above. R18, R22, R23, R27, R36, R44.
- Not in scope, Risks and one table row: the app product briefs are pointed at and not planned here. One risk line says what happens to a fixture of a screen the briefs hide. R48.
- Risks: three milestone-order lines (B11 and the claims check, B8 and the vault screen, B7 and G3) and two code-against-ruling lines (the vault's name, the actions slot) are added or replaced. R16 as amended, R22, R23, R36.
- Wording: fact 24, Approach item 1 and B1's Reuse no longer use "real". R46.
- Milestones and count: unchanged. B1 to B6, with B1a and B5a, are in M1. B7 to B13, with B9a, are in M2. 16 steps: 5 small, 6 medium, 5 large. R16 as amended, R12.
- Checked and left as it was: nothing in this file names a restore screen, a peer id for the tunnel seam, a key file, the assessment, a duration in weeks or days, and no sentence identifies a teammate. R17, R19, R30, R46.
