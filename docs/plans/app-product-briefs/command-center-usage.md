# Command Center

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | M |

## Verdict

Command Center is a working app launcher wrapped in a few fakes. It really lists apps from the installed-apps grain, opens them, opens Settings, and hands unmatched text to chat. It also has a Dark Mode switch that changes nothing, promises file search it does not have, shows only five apps until you type, and loses its search box when the list scrolls. An agent cannot use the screen today: pressing a row through the screen tool answers "Action accepted." and opens nothing, and the search box cannot be typed into. Usage is not a product: no code records spending, so it shows $0.00 and an empty table forever; step C-S5 deletes it.

## What it is for

Command Center opens any app or Settings page from the keyboard and hands anything else you type to the assistant. Usage has no job: nothing in the repo records spending.

**Closest known product:** Closest to macOS Spotlight, Raycast or the VS Code command palette. The AI-native part: text that is not a name goes to the assistant as a question, and the assistant reads the same app list through one tool.

**The jobs it must do for real:**

1. Open any installed app by typing part of its name and pressing Enter.
2. Jump to a Settings page, or start a new chat, from the same box.
3. Send the typed text to the assistant when it is a question, not a name.

**Why these states:** Command Center: Ready at M1 and M2. What it does is real, and steps B6(h), B1a and D1 plus this brief's small M1 edits remove its fakes; D2's test lists it with no Preview mark (D-honest-apps.md:263). Usage: Deleted at M1 by step C-S5 (DESIGN.md 6.10). It needs no state of its own after that. M2 only redesigns the palette and adds one read tool.

## What is real and what is fake today

**Real**

- App rows come from the installed-apps grain, which applies the visibility policy (CommandCenterScreen.cs:151; InstalledAppCatalog.cs:39, 64-68).
- Enter or a click sends the row's intent; Flutter opens the app window or Settings (layout_view_host.dart:168-174; intochat_app.dart:415-442).
- Opening Settings on a page already works from a row: open-settings intent with a pane (CommandCenterScreen.cs:141; SettingsScreen.cs:1090-1100; intochat_app.dart:284-304).
- Filtering on title, category and keywords works, in C# (CommandCenterScreen.cs:263-272).
- Keyboard works: box focused on open, Up and Down move, Enter runs, Esc closes (ic_command_palette.dart:101-106, 152-173).
- Keys are bound: Cmd or Ctrl+K in the main window, Ctrl+/ off Mac (intochat_app.dart:550-574); Mac Cmd+K and global Option+Space (MenuBarController.swift:130-162); Windows Ctrl+/ (flutter_window.cpp:1051).
- The no-match row hands the text to chat: Flutter sends chat.screen.send to the chat screen (CommandCenterScreen.cs:274-284; intochat_app.dart:247-256).
- An open palette follows its server view over a stream, so any re-render reaches it (ui/lib/runtime/host/screen_view_model.dart:148-156).
- Tests: 3 scenarios in 2 runtime modes (command_center.feature:3-32), one widget test (ui/test/command_palette_render_test.dart:10), one unit fact (ChatHyperlinkAndCommandCenterFacts.cs:28-37).
- Usage's cloud plan read goes through a real HTTP billing client (UsageApp.cs:297-304; sdk/IntoChat.Sdk.Cloud/Compute/CloudBillingWire.cs:70). Real code, for a product that comes after GoLive.

**Fake or untrue**

- No grain implements ICompute. Only UsageApp.cs:143 and WorkspaceProjectionEndpoints.cs:40 ask for it. Searched software, sdk, os, tests, ui. Usage totals and rows can never fill.
- Nothing calls ICompute.Record and nothing emits ComputeChanged (ICompute.cs:11, 63). The only handler is UsageApp.cs:163.
- Usage shows a $50 cap nobody set (ICompute.cs:46; UsageApp.cs:56) and a 'Within Cap' pill when nothing is metered (UsageApp.cs:508-516). Its cap buttons limit nothing (:579-582).
- Usage 'Open Stripe in Browser' sends a web address as an open-window intent (UsageApp.cs:467-468). The Dart method that opens a link has no caller (desktop_window_service.dart:378).
- Palette Dark Mode switch flips a private flag only (CommandCenterScreen.cs:104-109, 254-259). Its spec only checks that a counter moved (command_center.feature:12-17).
- RecentQueries and LastAction are written and never read (CommandCenterScreen.cs:27-28, 90-101, 108). Searched software, sdk, os, tests, ui: no other user.
- The operation text promises file search (CommandCenterScreen.cs:67). Only apps and 3 hand-written rows are searched (:140-142, 263-272). The on-screen placeholder does not promise files (:128).
- Shortcut words are picked by the kernel's operating system (CommandCenterScreen.cs:111-113). Right on a Mac with a local kernel; wrong whenever the kernel and the window run on different systems.
- On a Mac the palette shows only Option+Space. The in-app key Cmd+K (MenuBarController.swift:148) is named only in a Settings description (SettingsWorkspaceAndSystemPanes.cs:304).
- The app list is read once, when the screen grain starts (CommandCenterScreen.cs:70-74). Screen.Open() only reads the view (Screen.cs:293) and nothing sends console.open. A new app shows late.
- The last query stays in the screen's memory (CommandCenterScreen.cs:101; Screen.cs:59-68), so a reopened palette starts with the old text. Read from code, not run.
- The server marks a row Selected (CommandCenterScreen.cs:296); the control ignores it and keeps its own index (ic_command_palette.dart:219).
- An empty box shows 8 rows: 3 fixed and the first 5 apps (CommandCenterScreen.cs:242). The other apps are invisible until you type.

## Design frame against the real screen

- How read. Design: the committed design/IntoChat.figcraft, document.json read in memory, page 4037. Real: the C# Render code and the Flutter control. No running app; the live tools answer 401.
- Frame card: 680 x 446, corner 20 (node 32365). Code: in-window overlay 640 x 420 with card corner 14 (surface_host.dart:123-124, 290); native palette windows 680 x 440 (MainFlutterWindow.swift:192; main.cpp:132).
- Frame: the search bar is the top row, with an 'Esc' pill and an 'AutoFocus [0]' pill (nodes 32370, 32657, 32658). Code: brand icon, title and the open-key cap sit above the box (ic_command_palette.dart:188-203).
- Frame: 'OS APPS · 12 INSTALLED' as a 6 x 2 tile grid (nodes 32371-32373). Code: a flat list, 8 rows on an empty box (CommandCenterScreen.cs:242).
- The frame's tiles include Gallery and Spaces, which D2 hides, plus Vault and Command Center itself (nodes 32664, 32660, 32667, 32670). The frame is out of date whatever layout is chosen.
- Frame quick actions: 'New Chat with IntoChat Auto', 'Open Vault & Secrets', 'Toggle Focus Mode' (node 32375). Code: New Chat, Settings · AI & Providers, Settings (:140-142). Focus Mode: not found in code.
- Frame placeholder: 'Type to search apps, chats, or ask IntoChat...' (node 32656). Code: 'Search apps, settings, or ask Assistant...' (CommandCenterScreen.cs:128). Chat search is not built.
- Frame group labels are 11 px uppercase mono (node 32371). Code has no group labels. Frame row 1 shows 'Enter ↵' once (node 32702); code prints 'Enter' on almost every row (:141, 232, 281).
- Frame card is see-through with a background blur (node 32365 effects). Code: a scrim, a solid card and a shadow; no blur found (surface_host.dart:283-298).
- The Dark Mode switch is in code (CommandCenterScreen.cs:250-260) and not in the frame. The frame has light and dark stages (nodes 32362, 32794).
- Usage: no frame. A text search of the design file for usage, billing, spend, quota and budget finds only unrelated sample text.

## Target screen at M2

```text
Palette surface 680 x 446 (design frame). One size for overlay and window.
+------------------------------------------------------------------------+
| (search) Search apps and settings, or ask the assistant        [ Esc ] |
+------------------------------------------------------------------------+
| Suggested                                 (only while the box is empty) |
| > (icon) New chat                                            [ Cmd N ] |
|   (icon) Settings                                            [ Cmd , ] |
| Apps                                                                   |
|   (icon) Chat                                                          |
|   (icon) Files                                                         |
|   (icon) Notes                                                 Preview |
|   (icon) Tasks                                                         |
|   (icon) Calculator                                                    |
|   ...              only this list scrolls; the search row stays put    |
| Settings                            (when the text matches a page)     |
|   (icon) AI & Providers                                                |
|   (icon) Appearance & Desktop                                          |
| Ask                                      (whenever text is typed)      |
|   (icon) Ask the assistant: "summarize Q4 margin"                      |
+------------------------------------------------------------------------+
Empty box: Suggested, then every app. Typed: matches, then the Ask row.
Apps cannot be read: Banner "Apps could not be listed." with Retry.
Usage: no screen. Cluster use per device is the F14 card in Settings.
```

- Built only from parts that exist: the CommandPalette node (sdk/IntoChat.Sdk.UI/Controls/Navigation.cs:126-137), ListItem rows, Text labels, KeyCap, Banner. No new node kinds.
- Group labels are Text items inside the palette's item list. The control already draws non-row items and skips them for arrow keys (layout_view_host.dart:176-177; ic_command_palette.dart:51, 92-95).
- The search row is pinned. Only the list scrolls, and the highlighted row stays in view. Today the host scrolls the whole palette, box included (neuron_window_screen.dart:239-242).
- No title row and no brand icon inside the palette. The key cap on the search row shows Esc, as the frame does (node 32658). Esc is shown once, nowhere else.
- Row = icon, title, optional key cap (New chat, Settings). The subtitle is used only for 'Preview' (step D1). No 'Enter' word on rows; the highlight shows what Enter will run.
- Empty box: Suggested (New chat, Settings), then every app in IInstalledApps.List() order (Dock, then title). Typed: matching apps and Settings pages, then the Ask row, always last.
- Settings rows carry the labels Settings itself shows, after C-S1 renames them. The palette does not invent page names.
- Size and corner come from the frame and the tokens: 680 x 446, radiusPanel (ui/lib/theme/figcraft_tokens.g.dart:31). One constant replaces three hand-set sizes.
- Key caps carry B1a tokens; Flutter draws Cmd or Ctrl for the machine the person sits at.
- Loading: show the rows from the last read and swap when the new read lands. Error: Banner with what failed and Retry. No empty state: the Ask row is there whenever text is typed.
- The palette saves nothing. After the M1 cleanup its state is the query, kept in memory only. Nothing here depends on the storage step (A6).

## Changes a person will notice

- Keep the search box on screen. The host wraps the whole palette in one scroll view, so the box scrolls away with the rows (neuron_window_screen.dart:239-242).
- Keep the highlighted row in view when arrows move it. Nothing scrolls to it today (ic_command_palette.dart:133-140).
- Show every app on an empty box. Today 3 fixed rows and the first 5 apps (CommandCenterScreen.cs:242).
- Start empty on every open. Today the last query stays (CommandCenterScreen.cs:101) and the app list is never re-read (:70-74).
- Offer the Ask row whenever text is typed, not only on zero matches (CommandCenterScreen.cs:274). A question that contains an app name must still be askable.
- After Ask, show the chat window. The code only sends the message (intochat_app.dart:247-256); nothing brings chat forward when the palette is its own window. Read from code, not run.
- Enter must act on the text as typed. If the list on screen is for older text, wait for the matching list before running a row (ic_command_palette.dart:111-124, 142-150).
- List Settings pages as rows under 'Settings', not one hand-written 'Settings · AI & Providers' row (CommandCenterScreen.cs:141). The ten pages live in SettingsScreen.cs:177-189.
- Mouse hover should move the highlight so mouse and keyboard agree. Today hover and the keyboard highlight are separate states (ic_command_palette.dart:219, 231-234).
- One name everywhere. The screen says 'Command Center'; the Mac menu and native windows say 'Console' (MenuBarController.swift:72; MainFlutterWindow.swift:129); the icon is a terminal (:43).
- Show the key that works where the person is: Cmd+K in the app, Option+Space as the Mac global key. B1a and B8 pull request 3 own this; the palette only carries the tokens.
- When apps cannot be read, say so with Retry. Today the error is thrown away and a fallback list appears with no word (CommandCenterScreen.cs:163-178).
- Keep one door from Chat: its 'Command Center' row (ChatScreen.cs:1131-1137) stays as the single entry, per the cross-app ruling. The Chat brief owns that row.

**Wording**

- 'Search apps, settings, or ask Assistant...' (CommandCenterScreen.cs:128; Navigation.cs:131; ic_command_palette.dart:63; layout_node_parser.dart:376) -> 'Search apps and settings, or ask the assistant'
- Operation text 'Search apps, files, settings, or ask Assistant.' (CommandCenterScreen.cs:67) -> 'Search apps and settings, or ask the assistant.'
- Bundle text 'Command Center (Ctrl + /) launcher, settings search, and Ask Assistant dispatch.' (:63) -> 'Open apps and settings, or ask the assistant.'
- 'Ask Assistant: "{text}"' with subtitle 'Default Assistant Action' (:278-279) -> 'Ask the assistant: "{text}"', no subtitle
- Trailing 'Enter' on rows (:141, :232, :281) -> nothing. The field stays; it carries the New chat and Settings key caps (:140, :142).
- Row subtitles 'Command', 'Setting', 'App', 'Studio' (:140-142, :230) -> empty, except 'Preview' for a Preview app (step D1)
- 'Settings · AI & Providers' (:141) -> 'AI & Providers' under the group label 'Settings'
- 'New Chat' (:140) -> 'New chat'
- View title 'Command Center (⌥Space)' or '(Ctrl + /)' (:122) -> 'Command Center' (done by B1a)
- Mac menu 'Open Console (⌥Space)' (MenuBarController.swift:72) -> 'Open Command Center (⌥Space)'; window title 'IntoChat Console' (MainFlutterWindow.swift:129; my_application.cc:1334) -> 'Command Center'
- Feature title 'Command Center (Ctrl + /) & Bounded Neuron Window Shell' (command_center.feature:1) -> 'Command Center'
- docs/specs/product-spec.md:21-22 promises chat history, file search, '/' summon, inline math and Cmd+Enter -> cut to what ships. Hand to A15, which corrects the documents once.
- Chat 'Raise cap' (ChatScreen.cs:1553-1558) -> removed; Settings 'Manage spend cap' (AiProvidersScreen.cs:1630) -> points at the billing action in Settings. Both are in C-S5.
- design/DESIGN.md:55 lists 'Console' as the product word -> 'Command Center', if the owner agrees. Memory holds no decision on this name.

## How an agent uses it

**Today**

- The ui package offers no typed tools: no ISoftwareToolContributor in software/intochat/ui (searched).
- The assistant opens apps with window_open. It takes any appId, does not check it against the installed list, and publishes the open signal (CapabilityRoutingContextProvider.cs:370-432).
- window_open cannot open Settings on a page: the signal is (AppId, DocumentPath, PopOut) (sdk/IntoChat.Sdk.UI/Signals/WindowSignals.cs:5-8). A missing id is answered with a plain sentence (:407).
- The assistant has no way to ask which apps exist. window_open's text names six examples by hand (CapabilityRoutingContextProvider.cs:381).
- Outside agents on the MCP endpoint have screen_list, screen_read, screen_act (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:29-49). The built-in assistant does not have them until C-A3b and C-A3c.
- screen_list reads the app store and open windows (ScreenDirectory.cs:72-86; ScreenDirectory.ReadHelpers.cs:40-54), not the installed-apps list the palette uses. The two can disagree.
- Pressing a palette row through screen act does nothing: rows are intents, and for an intent nothing is dispatched, yet the answer is 'Action accepted.' (ScreenDirectory.cs:120-131, 156).
- Typing into the palette through screen act is refused: its search command (onQueryChanged) is not one the command lookup knows (sdk/IntoChat.Sdk.UI/Runtime/ViewNodes.cs:100-130).
- The bundle declares operations open and search (CommandCenterScreen.cs:64-68); Usage adds set-budget, start-upgrade and open-billing-portal (UsageApp.cs:149-156). None carries an approval flag.

**Target tools**

- apps_list({limit?, cursor?}) -> {kind:'apps.list', items:[{id,title,category,preview}], total}. Read only, no approval. Calls IInstalledApps.List(), the same call the palette makes.
- window_open({appId, documentPath?}) -> {kind:'window_open', appId}. Exists today in the assistant package. No approval. M2: an unknown id returns {error:{code:'not_found'}}; a Hidden id is refused by D1a.
- screen_read('console') -> rows with keys row:app-<id>, row:new-chat, row:settings-<page>, row:ask-assistant. Generic tool (C-A3b). Works only while the palette is open.
- screen_act('console', key) -> opens that row. Asks first on every press (C-A3c). Needs the intent gap fixed. Slower than window_open, so it is the fallback, not the main path.
- Later: apps_search({query, limit?}) -> same shape as apps_list, if the list passes 50 rows. Later: window_open with a Settings page id.
- No Usage tools. No tool here deletes, overwrites, spends, sends data out, installs code or uses the microphone. Nothing in this app is person-only.

**Example**

User: "open my notes"
1. apps_list() -> {kind:'apps.list', items:[..., {id:'notes', title:'Notes', preview:true}, ...], total:n}
2. window_open({appId:'notes'}) -> {kind:'window_open', appId:'notes'}
Reply: "Opened Notes. It is marked Preview."
No approval card: nothing is deleted, overwritten, spent or sent out. The palette itself never opens. The Notes window opens through the same Flutter function a palette row ends in (intochat_app.dart:207, 442).

## Speed and load

- Every keystroke is a command and a full view push (ic_command_palette.dart:211; layout_view_host.dart:183-185; CommandCenterScreen.cs:84-101). Keep filtering in C#; send only the latest text, one request in flight.
- Enter must not run a row from a stale list. Compare the view's query with the typed text before running (ic_command_palette.dart:111-124, 142-150).
- Delete the per-keystroke recent-query rebuild (CommandCenterScreen.cs:90-99). It allocates on every key for data nobody reads.
- Re-read the app list on each open, not once per grain start (CommandCenterScreen.cs:70-81). Show the previous rows at once and swap when the read lands.
- Match on id and title first, short keywords second. Today each app's whole description is in the match text (CommandCenterScreen.cs:234), so two letters match almost everything.
- Keep row keys stable (row:app-<id>). An unchanged view is already not re-sent (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:63-66).
- Usage read the cloud plan on every open through a client with a 10 s timeout (UsageApp.cs:166-170, 297-304; UiHostPackage.cs:61). Gone with the app.
- No speed test for the palette exists in ui/test. Gate with a widget test that counts commands sent while typing, not with a millisecond figure nobody can measure.

## Work

**For M1**

1. Usage is deleted by C-S5. Add what its file list misses: ComputeQuotaPropagationFacts.cs:15, :160, :185, :241, :275; ShellUiModels.cs:25-38; UiShellJsonContext.cs:36-37; UiHostPackage.cs:11, :61-62.
2. The Dark Mode switch is deleted by B6(h). Add to that change: rewrite command_center.feature:12-17 and CommandCenterSteps.cs:77-86 to expect a row that opens Settings on Appearance; regenerate the feature file.
3. Delete LastAction and RecentQueries and the per-keystroke list rebuild (CommandCenterScreen.cs:27-28, 90-101). Leave serializer ids 2 and 3 unused, as B6(h) does for id 1.
4. Truth in text: the operation text drops 'files' (CommandCenterScreen.cs:67); the bundle text drops '(Ctrl + /)' (:63); the feature title drops it too (command_center.feature:1).
5. Shortcut labels come from the client (B1a): CommandCenterScreen.cs:111-113 and the Chat row at ChatScreen.cs:1135. No own work here beyond reviewing the new fixture.
6. The palette's fallback app list gets the shared visibility filter from D1. Keep the fallback. Log the read failure instead of discarding it (CommandCenterScreen.cs:163-166).
7. The Settings switch 'Enabled' for the palette key saves a flag nothing reads (SettingsWorkspaceAndSystemPanes.cs:300-309; SettingsScreen.cs:60, 472). C-S1 removes such toggles; confirm this one is on its list.
8. No hide is needed: Usage is already off the launcher through the folded list (AppVisibilityPolicy.cs:16) until C-S5 deletes it. Command Center stays listed as Ready.

**For M2**

1. Rows, CommandCenterScreen.cs:136-297: one row builder. Groups Suggested, Apps, Settings, Ask as Text labels inside the palette items. All apps on an empty box (drop the cap at :242). No 'Enter' word.
2. Ask row whenever text is typed, last in the list (today only on zero matches, :274). Keep the client 'ask:' route; Files uses it too (FilesViewBuilder.cs:428, 447).
3. Settings rows from the pane list Settings publishes (new shared item, after C-S1). Rows use the open-settings intent that already works (intochat_app.dart:415-418).
4. Control, ui/lib/controls/navigation/ic_command_palette.dart: pin the search row, scroll only the list, keep the highlighted row in view, hover moves the highlight, remove the title row (:188-203).
5. Host, ui/lib/shell/neuron_window_screen.dart:227-243: stop wrapping the palette in the page scroll view. Land after B4, which edits the same function.
6. Open and typing: Flutter sends console.open when the palette is shown; the handler clears the query and re-reads apps (CommandCenterScreen.cs:76-81). Send only the latest text; Enter waits for its list.
7. Error state: when apps cannot be read, show a Banner with Retry (Retry sends console.open) above the fallback rows.
8. Agent: add one tool contributor in software/intochat/ui with apps_list, calling IInstalledApps.List(). Pattern: TasksToolContributor.cs:9-37, registered as in TasksSoftware.cs:56.
9. window_open (assistant package, CapabilityRoutingContextProvider.cs:370-432, after D1a's edit): an unknown app id returns an error object, not a silent open. Workstream C owns the file.
10. One palette size, 680 x 446 from the frame, in one place (surface_host.dart:123-124; MainFlutterWindow.swift:192; ui/windows/runner/main.cpp:132). Through B8's owner for the runners.
11. One name in native menus and window titles (MenuBarController.swift:72; MainFlutterWindow.swift:129; my_application.cc:1334), once the owner picks it.
12. Tests: update command_center.feature:5 and :27, ui/test/command_palette_render_test.dart:19-21, the command-center fixture and golden (B1a, B2). Add the apps_list spec.
13. Update the FigCraft frame (nodes 32365, 32795) to the list layout, so the next design sync does not bring the tile grid back. Needs owner decision 9.

**Later**

- apps_search, only if the app list grows past 50 rows. Until then apps_list returns everything in one page.
- window_open to a Settings page. Needs a page field on the open signal (WindowSignals.cs:5-8) and a Flutter route (intochat_app.dart:196-207).
- Chat and file results in the palette, when Chat and Files each have a search verb the ui package can call. Cross-app recall stays with Memory.
- Ask handled on the server: the screen calls chat's send verb and the client 'ask:' route is deleted. Needs a chat send contract in the sdk and Files moved first.
- Recently opened apps under Suggested, if people ask for it. Built from real opens, not from typed text.
- A spend or plan read-out, only after a real meter exists, and then as a Settings pane, not an app. Cloud billing is Settings' job after GoLive.

## What gets deleted

**Safe to delete in M1**

- software/intochat/ui/Runtime/Shell/Usage/UsageApp.cs and UsageApp.spec.md. Users: UiHostPackage.cs:11, 34, 69. Goes with Specs/UsageCloudBillingFacts.cs and the fact at ComputeQuotaPropagationFacts.cs:219-243 (C-S5).
- tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs:15, the import of the Usage namespace. Without this edit the whole test file stops compiling when UsageApp goes.
- software/intochat/ui/Contracts/ICompute.cs (ICompute, ComputeState, ComputeRow, ComputeLimits, ComputeChanged). No implementing grain, no Record caller, no emitter in software, sdk, os, tests, ui.
- GET /compute and ReadComputeSummary (WorkspaceProjectionEndpoints.cs:30-43) and openapi/openapi.json:1973. No Dart caller in ui/lib. The grain type it reads does not exist.
- ComputeSummaryResponse and EnclaveAttestationProofWire (ShellUiModels.cs:25-38) and their JSON entries (UiShellJsonContext.cs:36-37). Used only by the /compute route.
- The billing client registration in the ui package (UiHostPackage.cs:61-62). Only UsageApp used it there; Settings registers its own (software/intochat/settings/Software.cs:73-74).
- CommandCenterState.LastAction and RecentQueries with the rebuild code (CommandCenterScreen.cs:27-28, 90-101). No reader in software, sdk, os, tests, ui. Keep ids 2 and 3 unused.

**Delete only together with its replacement**

- Dark Mode signal, handler, state field and row (CommandCenterScreen.cs:20-21, 26, 104-109, 250-260): with B6(h)'s Settings row, plus command_center.feature:12-17 and CommandCenterSteps.cs:77-86 rewritten.
- 'usage' in FoldedApps (AppVisibilityPolicy.cs:16): only in the change that deletes the app (C-S5). D1 keeps it until then, or the app is listed again.
- 'Raise cap' (ChatScreen.cs:1553-1558) and 'Manage spend cap' to Usage (AiProvidersScreen.cs:1630): with the test lines that assert them (ComputeQuotaPropagationFacts.cs:160, 185, 275). C-S5.
- Server-OS shortcut strings (CommandCenterScreen.cs:111-113, 122, 129): with B1a's client tokens and the new fixture.
- The word 'Enter' in TrailingBadge (CommandCenterScreen.cs:141, 232, 281): with the M2 row rebuild. Keep the field itself.
- The duplicate seed rows (CommandCenterScreen.cs:138-143 and 185-190): fold into one builder in M2. Keep the registry fallback; D1 filters it and two test paths need it.
- Palette title and brand icon (ic_command_palette.dart:188-198; Navigation.cs:128, 133; layout_node_parser.dart:371, 379): with command_palette_render_test.dart:19-21. Keep ShortcutHint; B1a uses it.
- The 8-row cap (CommandCenterScreen.cs:242): with the pinned search row and scrolling list, or the box scrolls off screen.
- Client 'ask:' route (intochat_app.dart:247-256, 437-438): not before Files' two 'Ask Assistant' buttons move (FilesViewBuilder.cs:428, 447) and a server-side send path exists. Later.
- Settings 'Enabled' switch for the palette key and its flag (SettingsWorkspaceAndSystemPanes.cs:300-309; SettingsScreen.cs:60, 472): with C-S1's removal of state-only toggles.
- Three hand-set palette sizes (surface_host.dart:123-124; MainFlutterWindow.swift:192; ui/windows/runner/main.cpp:132): with the one shared size in M2.
- English defaults baked into the client (ic_command_palette.dart:63; layout_node_parser.dart:371, 374-377) and the C# default (Navigation.cs:131): with the new placeholder text.

## Done when

1. M1: a search of software, sdk, os, tests and ui finds no UsageApp, no ICompute type, no ComputeChanged and no intent that opens 'usage'; openapi/openapi.json has no /compute path.
2. M1: the spec searches 'dark' and finds one row whose intent opens Settings on appearance, and no toggle. The view JSON has no RecentQueries or LastAction.
3. M1: the command-center fixture holds shortcut tokens and no key glyphs; a Flutter test draws the Mac label on macOS and the Ctrl label on Windows (B1a's check).
4. M2: spec: on an empty query the Apps rows are exactly the ids IInstalledApps.List() returns, minus console and settings, in the same order. A Hidden screen is in neither.
5. M2: spec: any typed query ends with row:ask-assistant; after console.open the query is empty and a newly registered app is in the list.
6. M2: widget test with 30 rows at 680 x 446: after 29 presses of Down the search box is still on screen and the highlighted row is visible.
7. M2: widget test: typing 10 characters within 100 ms sends at most 2 console.search commands, and Enter runs the row that matches the final text.
8. M2: spec: apps_list returns the same ids as the palette's Apps group for the same brain; window_open with an unknown id returns an error object and publishes no open signal.

## Depends on

**Steps of the existing plan**

- C-S5 (M1): deletes the Usage app, ICompute, the /compute route and repoints its two buttons. Gated on owner decision C-D4.
- B6(h) (M1): deletes the palette's Dark Mode switch and adds the row that opens Settings on Appearance.
- B1a (M1), then B7 and B8 pull request 3 (M2): shortcut labels come from the client, and each label is checked against the key that is really bound.
- D1 (M1): one visibility filter for all three app lists, including the palette's fallback; 'Preview' shown in the palette row subtitle. D1a: window_open refuses Hidden ids.
- C-S1 (M1): settles the Settings page names and removes state-only toggles, including the palette key switch. The palette lists pages only after this.
- B4 (M1): edits the host function that wraps a screen root in padding and a scroll view (neuron_window_screen.dart:199-243). The pinned-search fix lands after it.
- B2 (M1) and B10 (M2): the command-center golden and the frame's reference picture gate the redesign.
- C-A3b and C-A3c (M2): the assistant's screen read and screen act. Needed for rule 2(a); the palette is not on their default list and does not need to be.
- C-C1 (M1): makes Chat ask for the Settings window on a pane from the server side. window_open to a Settings page should reuse that path, not add a second one.
- F13 and F14 (M2): use per device, recorded on the cluster and shown in the Settings cluster card. This is what replaces the need behind Usage.
- B9a and owner decision 9: an agent may edit the FigCraft file. Needed before the Command Center frame can be brought in line.

**Where the existing plan already covers this app, and where this brief differs**

- C-S5 already deletes Usage. This brief only adds files its list misses (tests at ComputeQuotaPropagationFacts.cs:15, 160, 185, 275; two JSON types; the billing client line) and agrees with the rest.
- C-S5 keeps the plan panel in Settings. The cross-app ruling says no billing is shown at GoLive. That is the Settings brief's call; this brief takes no side.
- B6(h) already removes the Dark Mode switch. This brief adds the spec rewrite and removes the two other dead state fields in the same pass.
- B1a already replaces the palette's shortcut strings. This brief goes further in M2: the word 'Enter' is not a shortcut and leaves the rows.
- D1 keeps and filters the palette's fallback list. The first brief deleted the fallback; this one follows D1, because the ui spec harness loads no apps grain (CommandCenterSteps.cs:47-59).
- D1 shows 'Preview' in the row subtitle. The first brief removed all subtitles; this one keeps the subtitle for that one word.
- DESIGN.md section 11 gives the assistant three fixed tools. apps_list is one typed read tool on top, found through the search tool; window_open already exists outside the three.
- DESIGN.md lists a redesign of every screen as a non-goal. The M2 work here stays inside one node and one Flutter control; it adds no kit parts.
- B8 pull request 1 fixes window titles in Dart. The Mac menu item 'Open Console' and the native palette window titles are not in it; this brief adds them to B8's owner.

**Shared work no step covers yet**

- Screen act on an intent control. Today it dispatches nothing and answers 'Action accepted.' (ScreenDirectory.cs:131, 156). C-A3c must perform open-window and open-settings intents, or refuse them.
- A Settings page list other packages can read (id, label, search words), published in the sdk. Today it is a private table (SettingsScreen.cs:177-189) and ui may not reference the Settings package.
- Open Settings on a page from the server side. The open signal has no page (WindowSignals.cs:5-8) and the Flutter handler reads none (intochat_app.dart:196-207). C-C1 needs the same; build it once.
- A FigCraft update of the Command Center frame (nodes 32365, 32795): list layout, current apps, no 'AutoFocus [0]' pill. B9a covers colour values only.
- One palette size and one name across the three native runners (macOS, Windows, Linux). B5a reads the runners and B8 fixes titles; neither covers the palette size or the Mac menu text.
- A chat send contract in the sdk, so a screen in another package can hand text to chat on the server. Until then 'Ask' stays a client route. Later, not M2.
- Not needed: an apps-changed signal. The palette re-reads on open through its existing console.open handler and the existing view stream.

## Size and risks

M1 is small: two dead state fields, three text lines and one scenario rewrite; the big deletions are done by C-S5, B6(h), B1a and D1. M2 is medium: one C# row builder (about 160 lines), one Flutter control (244 lines), one host function, one tool contributor with a spec, and a size constant and a name in three native runners. The first brief's plan was large because it added a new contract and grain, a wire change to the open signal, four kit nodes and client-side filtering. All of that is cut or moved to later.

- Nothing was built or run. The stale query on reopen and the late app list are read from code and should be confirmed in a running app first.
- The live screen and the live FigCraft file were not readable (401). The design side comes from the committed file, which may lag.
- C-S5 waits on owner decision C-D4 (licence to delete). If that slips, Usage stays unlisted but alive, with two buttons that open it.
- Sending only the latest text can open the wrong app if Enter does not wait for the matching list. The widget test in done-when is the guard.
- Three native hosts. The Windows and Linux palette windows and global keys can only be confirmed by a person with those machines (B5a says the same).
- Screen act does nothing for intents in every app, not only here. Until that shared gap is closed, rule 2(a) is not true for this screen.
- Name: design/DESIGN.md:55 says 'Console', the screen and the frame say 'Command Center'. The owner must pick one before any copy work. Memory has no decision on it.
- Two doors to apps: the owner wants Chat to be the place everything is called from (memory, 2026-12-18). The palette must stay a shortcut, not a second home screen.
- Settings shows 'Within Cap' from two spend fields nothing in the Settings package assigns (AiProvidersScreen.cs:86-87, 1573-1591). It outlives Usage; the Settings brief must cut or feed it.
- Installs that used a Postgres connection may hold old 'command-center' and 'app-usage' records. Removed fields keep their ids unused; the Usage record is left behind, harmless.
- Other sessions are editing this tree. Line numbers here were read on 2027-01-02 on branch mac-optimizations and may drift.

## What the check changed

- Cut the new ICommands contract, grain and ui_command_* tools. One read tool, apps_list (the cross-app ruling's name), calls the existing IInstalledApps.List() the palette already calls.
- Cut kit parts that do not exist (Page, Toolbar, Section, VirtualList, skeleton, footer bar). The sketch uses the existing CommandPalette node, ListItem, Text, KeyCap and Banner.
- Filtering stays in C#. The first brief moved it to Dart, which breaks the rule that the C# screen drives the surface. The keystroke cost is cut by sending only the latest text.
- Kept the registry fallback. D1 filters it, and the ui spec harness and a unit fact depend on it (CommandCenterSteps.cs:47-59; ChatHyperlinkAndCommandCenterFacts.cs:28-37).
- Kept the client 'ask:' route. The checker was right: Files has two buttons on it (FilesViewBuilder.cs:428, 447).
- Dropped the apps-changed signal. The smallest existing mechanism is enough: re-read on open (console.open handler) plus the view stream the open palette already follows.
- 'The list cannot scroll' was wrong. The host scrolls the whole palette, so the real fault is the search box scrolling away (neuron_window_screen.dart:239-242).
- Size and corner now come from the design frame and tokens (680 x 446, radiusPanel), not from the invented '640 wide, radius 16'.
- Added three faults nobody listed: screen act does nothing on palette rows, the palette's search cannot be typed by an agent, and a reopened palette keeps the old query and an old app list.
- Checker overstated one point: 'every Mac user sees Ctrl + /'. The label follows the kernel's system; a default Mac install runs its kernel on the Mac, so it shows Option+Space.
- Checker's screen_list point is half right: it exists, but only on the MCP endpoint for outside agents, and it reads the app store, not the installed list.
- Settings can already be opened on a page from a palette row. Only the agent path (window_open) lacks a page, so that moved to later as shared work.
- Split the work by milestone. M1 is done almost entirely by existing steps C-S5, B6(h), B1a, D1. The own slice is M, not the L rebuild the checker sized.
- Extended the Usage deletion list: the test file breaks at its import line (:15) and at three asserts, not only at the one fact C-S5 names.
