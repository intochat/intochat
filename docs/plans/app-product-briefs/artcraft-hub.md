# ArtCraft

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Preview |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

The hub is a second launcher: every studio already has its own launcher tile (ArtCraftSuiteSoftware.cs:164-177), and the one thing only the hub has, recent files, sits behind a tab and fills only on save (ArtCraftHubScreen.cs:114; ArtCraftStudio.cs:196). Two of its 17 cards are fake: SolidCraft and Sculta are a drawn spinning cube whose commands answer ok to anything (ArtCraftWebEndpoints.cs:762-798). The page talks to engineers (craft-web-host, WASM, FastCDC) and promises a rollback that no code can perform (ArtCraftHubScreen.cs:116,120; ArtCraftStudio.cs:42-51; restore verb: not found). The real value is 15 studios that download, open and save to disk, but nobody has proven that on a packaged build: the browser tests switch ArtCraft off (tests/IntoChat.Tests.E2E/Browser/Scenarios/WebShellHost.cs:38), and a save to a storage mount drops the folder and records a broken path (ArtCraftWebEndpoints.cs:353,372-379). An agent reaches a studio through four overlapping tool sets, and none of them asks before it overwrites a file (ArtCraftLiveToolContributor.cs:23-43).

## What it is for

ArtCraft is where a person gets back to a file they worked on in a studio (design, spreadsheet, document, PDF, media) and lets the assistant read, change and save the file that is open in a studio window.

**Closest known product:** The Recent page of Microsoft 365 or Google Drive. The AI part: the assistant runs the studio's own menu commands on the open file while the person watches, and asks before it saves over the file.

**The jobs it must do for real:**

1. Get back to a recent file: one click reopens it in its studio.
2. Let the assistant read and change the file that is open in a studio window, live, with the studio's own commands.
3. Save the open file back to where it was opened from. The assistant asks first, because a save overwrites the file.

**Why these states:** M1 Preview: once the two fake studios and the untrue text are gone, everything shown is real, but no one has shown a studio open, change and save a file on a packaged build, and the hub still duplicates the launcher. M2 Ready: the hub is the recent-files page, saves are fixed and tested, the six tools ask before overwrite, and every listed studio passed a hand check. The existing plan calls ArtCraft Ready at M1 with one label fix (D-honest-apps.md:92, D4); this brief disagrees. The hub screen and the 15 studio tiles carry the same state.

## What is real and what is fake today

**Real**

- 15 studios download from GitHub releases, with pinned fallback versions (ArtCraftBundleProvisioner.cs:23-37,415). 15 studio folders exist under ~/.intochat/software/artcraft on this Mac.
- A studio opens in a native web view on macOS and Windows (ui/lib/features/studios/artcraft_embed_io.dart:30,443-450).
- Live bridge: the server asks the open window for its commands, a description or a screenshot, runs a command and saves (StudioBridgeHub.cs:230-292; host.html:191-201).
- A save to a local path writes a temp file, stores the earlier bytes, then moves the temp file over the opened file (ArtCraftWebEndpoints.cs:420-448).
- Files outside the workspace need a shared folder; a missing share answers 'lease_required' (ArtCraftWebEndpoints.cs:244-257,404-417).
- Recent list: updated after each local save, capped at 16, kept per person in hub state (ArtCraftStudio.cs:196; ArtCraftHubScreen.cs:63,260-276).
- Hub search filters studios by title, subtitle and file type, and recents by name, studio and path (ArtCraftHubScreen.cs:140-143,201-204).
- First open of a missing studio starts the download and shows progress (artcraft_install_stage.dart:39-61; ArtCraftWebEndpoints.cs:95-120).
- Open and Save dialogs inside a studio use the Files screen, with native dialogs as fallback (artcraft_viewport_screen.dart:264-340,354-417).
- Each of the 15 studios is an MCP server with 7 tools at /mcp/{studio} (ArtCraftStudioMcpServer.cs:28-42). The design token export runs on /mcp/figcraft (design/EXPORT.md:3,46-71).
- A Git LFS pointer file is reported, not opened as a document (ArtCraftWebEndpoints.cs:288-297).
- An open hub already shows a save: the studio grain calls the hub screen, which redraws and pushes the view (ArtCraftStudio.cs:200-215; ArtCraftHubScreen.cs:257-276; sdk/IntoChat.Sdk.UI/Screens/Screen.cs:53-76).

**Fake or untrue**

- SolidCraft and Sculta: the hub shows a green 'Built-in · 3D Codec' pill; the page is a canvas cube and 'execute' returns ok for anything (ArtCraftHubScreen.cs:167-168; ArtCraftWebEndpoints.cs:762-798).
- 'sculta.generateGlb' writes a GLB with one node named Box and no mesh (ArtCraftCodecs.cs:46-68).
- Offline 'sheet.recalculate' invents demo rows for an empty file, and its spec passes by finding them (ArtCraftCodecs.cs:75; Specs/ArtCraftSteps.cs:57).
- The green pill 'craft-web-host · Direct ⌘S' is always Done; it reports nothing (ArtCraftHubScreen.cs:116).
- '17' is typed into five hub strings and one settings string; the package says 18; 15 studios are real (ArtCraftHubScreen.cs:85,109,114,120,151; ArtCraftSettingsContributor.cs:22; ArtCraftSuiteSoftware.cs:101).
- The ArtCraftLaunchStudio handler sets a 'Launched x.' banner, but no code sends that signal (ArtCraftHubScreen.cs:48-49,278-284; sender: not found).
- Four contributed settings are read by no code (ArtCraftSettingsContributor.cs:13-32). Settings has four more ArtCraft toggles that only flip screen state (SettingsScreen.cs:457-460).
- 'FastCDC rollback' is promised in UI and tool text; up to 32 earlier copies are stored, but nothing can restore one (ArtCraftHubScreen.cs:120; ArtCraftLiveToolContributor.cs:37; ArtCraftStudio.cs:42-51).
- Every ArtCraft tool sets RequiresApproval false, and no production code reads the flag (ArtCraftLiveToolContributor.cs:23-43; sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8).
- The empty recent tab says 'No matching recent files' and offers 'Clear Search' even when nothing was searched (ArtCraftHubScreen.cs:208-216).
- A recent row's status is the fixed string 'Saved via craft-web-host', not a state (ArtCraftHubScreen.cs:46,233; ArtCraftStudio.cs:196).
- A save to a storage mount answers 'saved' but writes the bare file name into the mount's first folder and records a broken path (ArtCraftWebEndpoints.cs:353,372-379; ArtCraftStudio.cs:153).
- Catalog row 'artcraft' poses as a studio with a CLI and a tool, then is skipped in four places (IArtCraftStudio.cs:98; ArtCraftSuiteSoftware.cs:155; ArtCraftWebEndpoints.cs:41,59,102).

## Design frame against the real screen

- How read. Design: document.json inside design/IntoChat.figcraft, parsed in memory, page 4455. Code: ArtCraftHubScreen.cs and the Dart studio files. The live screen was not read.
- Page 4455 has 213 nodes and none is bound to a design variable. It has no dark frame and a drawn Windows title bar. It is a sketch (B-ui-kit.md:89,628), not a token-bound reference.
- The page title says '4 States'. It holds two hub frames (All Studios, node 11390; Recent Files, node 11397) and ten empty studio windows. No empty, loading or error frame.
- Design: 10 studio cards and 'All Apps (10)'. Code: 17 cards and 'All Apps (17)' (ArtCraftHubScreen.cs:67-73,114). Real studios: 15.
- Design card: icon, name, short subtitle, one 'Launch' pill. Code adds a version pill or 'GitHub Latest' badge, a file-type badge and 'Install Latest' (ArtCraftHubScreen.cs:167-190).
- Design has no search box. Code has one, and it writes screen state on every key (ArtCraftHubScreen.cs:104-110,254-255).
- Design subtitles are short: 'Spreadsheets & Formulas', 'Rich Documents'. Code: 'High-Performance Spreadsheet & Pivot Engine', 'Clean-Room Document & Word Processor' (IArtCraftStudio.cs:106,110).
- Design calls LightCraft 'Lighting & Shaders' (node 11459). Code calls it 'RAW Photo Development & Grading' (IArtCraftStudio.cs:102). One of the two is wrong.
- Design recent row: name, full Windows path, studio pill, live text such as 'Saved 2m ago'. No button. Code: fixed pill, no time, a primary 'Open in X' button (ArtCraftHubScreen.cs:231-234).
- Both show the pill 'craft-web-host · Direct Ctrl+S' (node 11410; ArtCraftHubScreen.cs:116). design/DESIGN.md:55 says to hide internal plumbing, so the frame breaks its own guide.
- Design hub window: 1240x740. Code declares the studio role, 1240x780 (ArtCraftHubScreen.cs:61; window_spec.dart:50-57).
- Design studio title: '• file — FigCraft'. Code builds 'Figcraft' and 'Gridcraft' from the id (artcraft_viewport_screen.dart:235,251-252).
- Design file picker over a studio: 1120x680 (node 34557 on page 4389). Code: a 960x640 box on a hardcoded 0x99000000 scrim (artcraft_viewport_screen.dart:506-511).

## Target screen at M2

```text
HUB window "ArtCraft": native title bar, B4 page frame, Column max 720
+----------------------------------------------------------------------+
| [ Search recent files                ]              [ Browse files ] |
|                                                                      |
| [fig] Landing page.figcraft                                      (x) |
|       FigCraft · design                                              |
| [grd] Q1 sales.xlsx                                              (x) |
|       GridCraft · Budget 2027                                        |
| [pdf] Contract.pdf                                               (x) |
|       PdfCraft · Downloads                                           |
|                                                                      |
| (!) Q1 sales.xlsx was moved or deleted. Nothing changed.  [ Remove ] |
+----------------------------------------------------------------------+
EMPTY     No recent files. Files you open in a studio show up here.
          [ Browse files ]
NO MATCH  Nothing matches "x".   [ Clear search ]

STUDIO WINDOW (Flutter widget today; layout unchanged in M2)
+----------------------------------------------------------------------+
| (o o o)   • Q1 sales.xlsx — GridCraft                                |
+----------------------------------------------------------------------+
|          the studio fills the whole window (web view)                |
| first open: Getting GridCraft ready... 42%         failed: [ Retry ] |
+----------------------------------------------------------------------+
```

- Root: one Column with MaxWidth 720 (sdk/IntoChat.Sdk.UI/Controls/Layout.cs:75). B4's page frame adds the padding and the centring. No Panel boxes.
- Top: one Row with a SearchBox (Controls/Inputs.cs:243) and one Button, 'Browse files', which opens the Files app with the existing open-window intent. B3 keeps the row on one line.
- List: ListItem rows (Controls/Display.cs:60). Studio icon, file name, then studio and folder name. The row opens '{studio}?doc={path}', as today (ArtCraftHubScreen.cs:221). Newest first.
- Each row has one trailing action, 'Remove from list' (ListItem.OnTrailingAction). It removes the row only, never the file.
- Empty and no-match use EmptyState (Display.cs:31) with one button. A failed open uses Banner (Display.cs:152): what happened, what did not change, one action.
- No tabs, cards, grid, pills, badges, version text or studio list. Command Center owns opening apps (critic ruling); each studio keeps its own tile there.
- Clicks map to verbs: see the list = list; type in search = list with a query; row = open-window intent; Remove = forget; Browse files = open Files. No control without a verb.
- The open hub shows an agent's change through what exists: after a change the grain calls one method on the hub screen, which redraws and pushes the view (ArtCraftStudio.cs:200-215). No new helper.
- Keys: artcraft.search, artcraft.browse, artcraft.recent.{id}, artcraft.recent.{id}.remove; id comes from the full path. Today two same-named files share a key (ArtCraftHubScreen.cs:268).
- Search drafts use ShowEphemeral, so typing does not write storage (today Show on every key, ArtCraftHubScreen.cs:110,254-255).
- Window: workspace role, minimum 680x500 (window_spec.dart:58-65). Title 'ArtCraft'. The native title bar stays (DESIGN.md section 11).
- Studio window stays the Flutter widget in M2 (artcraft_viewport_screen.dart). Only its title and its words change. The C# studio screen is Later.
- No model picker, no cluster status and no AI feature of its own in this app. The assistant reaches it through the six tools and the screen tools.
- Only the person can share a folder with IntoChat. A tool that meets an unshared path answers 'not_allowed' (today 'lease_required', ArtCraftWebEndpoints.cs:244-257,404-417).

## Changes a person will notice

- Recent files become the whole page. Today they sit behind a second tab and appear only after a save (ArtCraftHubScreen.cs:114,129; ArtCraftStudio.cs:196).
- Add a file to the list when it is opened, not only when it is saved. The open route already tells the studio grain (ArtCraftWebEndpoints.cs:299-303).
- One button on the page. Remove 17 primary 'Launch' buttons and the primary 'Open in X' on every recent row (ArtCraftHubScreen.cs:190,234).
- The row itself opens the file. Remove the full path and the status pill from the row (ArtCraftHubScreen.cs:231-233).
- The 4-column card grid cannot shrink below four columns (ArtCraftHubScreen.cs:194). B4's grid floor helps M1; the M2 page has no grid.
- Four states: loading; 'No recent files' with Browse files; 'Nothing matches' with Clear search; an error that says what happened and what did not change.
- A recent file that was moved or deleted: say so and offer Remove. Today the open answers 404 with no words (ArtCraftWebEndpoints.cs:283-286).
- Raise the list cap from 16 to 50 (ArtCraftHubScreen.cs:205,273).
- Keyboard: search focused on open, Enter opens the selected row, Esc clears the search. None is declared today. Arrow keys in lists need shared work (see needs_new_shared_work).
- Install failure shows the studio id and 'unknown error' in a blue info banner (ArtCraftHubScreen.cs:126,297-299). Say which studio by title, what did not change, and offer Retry.
- Studio window title uses the studio's real name. Today 'Gridcraft' and 'Pdfcraft' are built from the id (artcraft_viewport_screen.dart:235).
- The file picker over a studio is a hand-drawn scrim and box with a hardcoded colour (artcraft_viewport_screen.dart:504-529). Use theme tokens.
- Sculta borrows SolidCraft's icon (ArtCraftHubScreen.cs:303-306; artcraft_install_stage.dart:172-173). Gone once both are cut.

**Wording**

- 'ArtCraft Creative Suite' + '17 WASM studios with latest GitHub auto-download, Direct ⌘S disk save & FastCDC rollback.' -> no heading; the window title 'ArtCraft' is enough (ArtCraftHubScreen.cs:120)
- 'Search 17 ArtCraft studios or recent files...' -> M1 'Search studios and files'; M2 'Search recent files' (ArtCraftHubScreen.cs:109)
- 'All Apps (17)' / 'Recent Files' -> M1 'Studios' / 'Recent'; M2 no tabs (ArtCraftHubScreen.cs:114)
- 'craft-web-host · Direct ⌘S' -> removed (ArtCraftHubScreen.cs:116)
- 'GitHub Latest' -> 'Not downloaded yet'; 'Install Latest' -> 'Download'; 'Built-in · 3D Codec' -> removed (ArtCraftHubScreen.cs:168,171,188)
- 'No matching ArtCraft studios' + 'Clear your search filter to browse all 17 WASM studios.' -> 'Nothing matches "x"' + 'Clear search' (ArtCraftHubScreen.cs:150-153)
- 'No matching recent files' + 'Clear your search filter or open a file from Files Explorer.' -> 'No recent files' + 'Files you open in a studio show up here.' (ArtCraftHubScreen.cs:212-213)
- 'Saved via craft-web-host' -> removed (ArtCraftHubScreen.cs:46; IArtCraftStudio.cs:56; ArtCraftStudio.cs:196)
- 'Could not install figcraft: unknown error' -> 'FigCraft could not be downloaded. Nothing was changed.' + 'Retry' (ArtCraftHubScreen.cs:299)
- 'Installed figcraft v0.21.0 from GitHub.' -> 'FigCraft is ready.' (ArtCraftHubScreen.cs:298)
- 'ArtCraft Creative Suite · Local WASM', 'Checking local bundle…', 'Downloading from GitHub…', 'Extracting WASM bundle…' -> 'Getting FigCraft ready… 42%' (artcraft_install_stage.dart:137-140,185)
- 'Fetching the latest X WebAssembly bundle from github.com/storytold/x.' -> removed; 'Retry Download' -> 'Retry' (artcraft_install_stage.dart:147,210)
- 'craft-web-host Direct ⌘S ready (WASM bundle not installed on this host).' -> 'GridCraft is not downloaded yet.' (ArtCraftWebEndpoints.cs:754)
- '__STUDIO_TITLE__ — IntoChat craft-web-host' -> the studio title only (host.html:6)
- 'Collaborative Interface & UX Prototyping' -> 'Interface design'; 'High-Performance Spreadsheet & Pivot Engine' -> 'Spreadsheets'; 'Clean-Room Document & Word Processor' -> 'Documents' (IArtCraftStudio.cs:106,110,111)
- 'Embedded $studioId WebView is not supported on linux' + 'Use the Web workspace or…' -> 'Studios are not available on this computer yet.' (artcraft_embed_io.dart:67,71)
- Tool error 'Studio x does not have an active live window session. Open it first with window_open.' -> code 'unavailable': 'GridCraft has no open file. Open one with window_open.' (StudioBridgeHub.cs:332)
- Tool error 'craft-web-api window.gridcraft is not available.' -> code 'unavailable': 'GridCraft is still loading.' (host.html:185). ArtCraftStudioMcpServer.cs:119 matches the old words; change both.
- Package text '18 clean-room ArtCraft creative, office & CAD studios with 3-tier execution (…)' -> '15 studios for design, documents and media.' (ArtCraftSuiteSoftware.cs:101; ArtCraft.Software.Suite.csproj:6)
- Screen text 'ArtCraft Creative Suite Hub with all 17 WASM studios and craft-web-host Direct Ctrl+S recent files.' -> 'Recent files from your studios.' (ArtCraftHubScreen.cs:85)
- Tool text '…with atomic write and FastCDC rollback.' -> 'Save the open file. Asks first.' (ArtCraftLiveToolContributor.cs:37)

## How an agent uses it

**Today**

- In-app Assistant: 5 tools, artcraft_inspect, _commands, _execute, _save, _screenshot. They fail unless the studio window is already open (ArtCraftLiveToolContributor.cs:10-14; StudioBridgeHub.cs:325-333).
- In-app Assistant: 2 gridcraft_* tools edit xlsx files with a separate C# engine and write to disk unasked (GridCraftToolContributor.cs:20-35). The chat prompt names one (TurnPipeline.cs:713).
- Outside agents: 7 tools per studio at /mcp/{studio} (ArtCraftStudioMcpServer.cs:28-42). They open the studio window themselves when it is closed (:102-108); a spec requires that (Specs/StudioMcpServerFacts.cs:32).
- The kernel adds 6 more: artcraft_studios_list, _tools_list, _tool_call, _workspace_list, _workspace_write, _workspace_read (os/IntoChat.Kernel/Mcp/Tools/ArtCraftMcpTools.cs:25-30).
- One action has three names: artcraft_execute, run_command, and artcraft_tool_call with tool=run_command (ArtCraftLiveToolContributor.cs:12; ArtCraftStudioMcpServer.cs:32; ArtCraftMcpTools.cs:100).
- Two other tools also open studio windows: files_open_in_studio and window_open (FilesToolContributor.cs:33,137; CapabilityRoutingContextProvider.cs:387).
- No approval anywhere: every flag is false and nothing reads it; the container path sets confirmation to None (ArtCraftLiveToolContributor.cs:23-43; ArtCraftStudioMcpServer.cs:155; ArtCraftStudio.cs:267).
- Results are prose or raw studio JSON. The in-app screenshot comes back as base64 inside text (ArtCraftStudioMcpServer.cs:90,98; ArtCraftLiveToolContributor.cs:69-72).
- Nobody records who acted. Studio state holds document, revision, time and copy ids only (ArtCraftStudio.cs:23-29). A tool contributor receives only the brain id (ISoftwareToolContributor.cs:15-19).
- Recent files have no typed tool. Outside agents can read the hub through the kernel's screen_read and screen_act (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:31-32). The in-app Assistant cannot yet.
- One studio has two grain keys with separate state: '{brain}/{studio}' from the kernel tool, '{studio}' from the window routes (ArtCraftMcpTools.cs:135; ArtCraftWebEndpoints.cs:299,377,449).
- The studio window is a Flutter widget with web content, not a C# screen, so screen tools cannot read or act inside it (neuron_window_screen.dart:156-162; intochat_app.dart:451-459).

**Target tools**

- artcraft_studio_list() -> {kind:'artcraft.studio_list', items:[{id,title,fileTypes,installed}]}. Read only. Says which studio opens a file type. Opening stays with window_open.
- artcraft_document_list(query?, cursor?, limit<=50) -> {kind:'artcraft.list', items:[{id,title,studio,path,updatedAt,open}], nextCursor}. Read only. Recent files, newest first.
- artcraft_document_read(id, maxChars?) -> {kind:'artcraft.document', id, title, studio, outline}. Read only. The studio's own description of the open file. 'unavailable' if it is not open.
- artcraft_command_search(id, query, cursor?, limit<=50) -> {kind:'artcraft.command_list', items:[{command,label,params}], nextCursor}. Read only.
- artcraft_command_run(id, command, params?) -> {kind:'artcraft.document', id, result}. Changes the open file in memory only, no approval. Refuses 'file.*' commands with 'not_allowed'.
- artcraft_document_save(id, path?) -> {kind:'artcraft.document', id, title, studio, path, updatedAt}. Asks first: it overwrites the file on disk. With path: 'already_exists' if the target exists.

**Example**

Person: "Add a total under column D in Q1 sales and save it."
1. artcraft_document_list({query:"Q1 sales"}) -> id "d7", studio "gridcraft", open:false.
2. window_open({appId:"gridcraft", documentPath:<path of d7>}) -> the GridCraft window opens with the file.
3. artcraft_command_search({id:"d7", query:"set cell"}) -> "cell.set".
4. artcraft_command_run({id:"d7", command:"cell.set", params:{cell:"D4", input:"=SUM(D2:D3)"}}) -> the person sees D4 fill in.
5. artcraft_document_save({id:"d7"}) -> chat shows an approval card. After Allow once the file is saved and the row moves to the top of the hub list.

## Speed and load

- Search writes screen state to storage on every key: LiveChange plus Show (ArtCraftHubScreen.cs:110,254-255). Use ShowEphemeral for the draft.
- Every hub render scans the disk once per studio for the installed version (ArtCraftHubScreen.cs:160-165; IArtCraftStudio.cs:240-305). Gone in M2: the hub no longer lists studios.
- Install from the hub holds the screen grain for the whole download, up to a 5 minute timeout, with no progress (ArtCraftHubScreen.cs:296; ArtCraftSuiteSoftware.cs:136). Start it in the background.
- Each local save reads the old file and then the new file whole into memory; the limit is 256 MB (ArtCraftWebEndpoints.cs:322,440,447). Hash while streaming.
- Saves to a storage mount buffer the whole upload in memory first (ArtCraftWebEndpoints.cs:359-361). Stream them.
- Opening a file reads it whole into memory: up to 64 MB from a mount, no limit from a local path (ArtCraftWebEndpoints.cs:234,266). Stream the answer.
- Every studio asset request rescans the install folders, and index.html is re-read and patched each time (ArtCraftWebEndpoints.cs:149,171-183). Cache per studio and version.
- Tools wait for a loading studio by retrying every 250 ms for up to 45 s on an error string (ArtCraftStudioMcpServer.cs:24-25,112-122). Use one 'ready' message.
- The kernel lists a studio's tools before every single call (ArtCraftMcpTools.cs:115-116). Gone when the kernel tools are deleted.
- Command lists return up to 100, or every command for the in-app tool (ArtCraftStudioMcpServer.cs:19; ArtCraftLiveToolContributor.cs:64-67). Cap at 50 with a cursor.
- In-app screenshots travel as base64 text in the tool answer (ArtCraftLiveToolContributor.cs:69-72). Dropped from the typed set until tools can return a picture.
- The studio window polls install status every 450 ms (artcraft_install_stage.dart:58-61). Acceptable for M2; a pushed status comes with the C# studio screen (Later).

## Work

**For M1**

1. Remove SolidCraft and Sculta everywhere they are listed or drawn (files under delete_with). The hub then shows 15 studios, all real downloads.
2. Hub text: drop the always-green 'craft-web-host' pill, the hero line and the rollback promise; take the count from the catalog (ArtCraftHubScreen.cs:85,109,114,116,120,151). Goes further than D4.
3. Recent rows: drop the fixed 'Saved via craft-web-host' pill; an empty list says 'No recent files' when nothing was searched (ArtCraftHubScreen.cs:46,208-216,233).
4. Delete the dead code under delete_now. The four ArtCraft settings nobody reads go in the one Settings delete change (D14 list, C-S1 item 3).
5. Fix saves to a storage mount: keep the folder and record a real address (ArtCraftWebEndpoints.cs:353,372-379; ArtCraftStudio.cs:153). Add a test that sends the real PUT.
6. Stop inventing data: remove the demo rows the offline spreadsheet path adds to an empty file (ArtCraftCodecs.cs:75) and give artcraft.feature a real CSV.
7. Plain words in the studio window: install card, page title and 'not installed' text lose WASM, GitHub, craft-web-host (artcraft_install_stage.dart:137-147,185; host.html:6; ArtCraftWebEndpoints.cs:754).
8. Text the model reads: remove 'FastCDC rollback' and '18 studios' from tool and package descriptions (ArtCraftLiveToolContributor.cs:37; ArtCraftMcpTools.cs:44; ArtCraftSuiteSoftware.cs:101).
9. Hub install button: start the download in the background (provisioner StartBackgroundInstall exists) so the screen is not held for minutes (ArtCraftHubScreen.cs:296).
10. Declare Stage = Preview on the hub screen and put the Preview mark on the 15 studio tiles, which are built by hand (ArtCraftSuiteSoftware.cs:164-177). Needs D1.
11. Update the tests that pin the trash: ArtCraftHostBridge.feature:11-12, ArtCraftHostBridgeSteps.cs:141-159, ui/test/artcraft_hub_and_bridge_test.dart:31-61,120-122.
12. Linux desktop has no studio view (artcraft_embed_io.dart:30-31,67,71): show one plain sentence there, with no studio id and no OS name.
13. Hand check on a packaged Mac build: FigCraft, GridCraft and PdfCraft each open a file, change it, save and reopen. The result goes in the pull request.

**For M2**

1. Recent files get one owner: a small per-person grain with a contract (new files in software/artcraft/suite/Contracts and Internal). Verbs: list, record, forget. Saved through grain state (A6).
2. Record a file on open and on save (ArtCraftWebEndpoints.cs:299-303; ArtCraftStudio.cs:196). Key a row by its full path. Cap 50. Drop Tab, RecentFiles, StatusBanner from hub state; keep their ids reserved (A6b).
3. Rewrite ArtCraftHubScreen.cs as the recent-files page in the sketch. It reads the grain when opened and when the grain tells it a file changed. No tabs, cards, pills, versions or studio list.
4. Hub window takes the workspace role, not the 1240x780 studio role (ArtCraftHubScreen.cs:61; ui/lib/runtime/window/window_spec.dart:50-65). It must fit 680x500.
5. One ArtCraftToolContributor with the six tools replaces ArtCraftLiveToolContributor.cs and GridCraftToolContributor.cs. It calls the IWebViewBridge and recent-files contracts the screens use.
6. Same change: delete the old tool names with their users (delete_with): kernel ArtCraftMcpTools.cs, TurnPipeline.cs:713,756, eval and tool-belt fixtures, package specs.
7. Approval: RequiresApproval = true on artcraft_document_save; artcraft_command_run refuses commands whose id starts with 'file.'. Needs C-A1 and C-A2.
8. Save route (ArtCraftWebEndpoints.cs:359-361,438-448): stream mount uploads and hash while writing, so a save no longer holds the old and the new file in memory.
9. One file-type map: sdk/IntoChat.Sdk.Storage/FileAssociationCatalog.cs:60-70 and IArtCraftStudio.cs:99-113 disagree. Keep one list; the other reads it. Agree with the Files brief.
10. Install: pin each studio version, check the download against a recorded hash, stop reading GITHUB_TOKEN from the person's environment (ArtCraftBundleProvisioner.cs:23-37,415,483-484).
11. Studio window (Dart, kept): real studio title from the tile, not 'Gridcraft' built from the id (artcraft_viewport_screen.dart:235; intochat_app.dart:331-333). Lands with B8.
12. Tool waits: the host page sends one 'ready' message; remove the 250 ms retry on an error string (ArtCraftStudioMcpServer.cs:24-25,112-122; host.html:185).
13. Fixtures and goldens for the hub's ready, empty, no-match and error states (B1, B2). Add the hub to the Assistant's screen tool list (C-A3b, C-A3c).
14. Hand check of all 15 studios on a packaged build. A studio that fails leaves the catalog in the same pull request. Then set Stage = Ready.

**Later**

- Move the studio window from Flutter widgets to a C# screen on the Viewport node. Waits for a shared web view control with save, file-pick and unsaved callbacks.
- Restore the last saved version. Copies are stored today with no file path and no restore verb (ArtCraftStudio.cs:28,44-50). Person only when built.
- Agent install of a studio. Owner: Marketplace (critic ruling). It asks first. Until then a studio installs when the person first opens it.
- 'Changed by Assistant' on a recent row, once shared who-acted exists.
- Pictures in typed tool answers, so the in-app Assistant can see a studio. Contributors return text only today (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19).
- Two windows of one studio. The bridge keys a window by person plus studio, so a second window replaces the first (StudioBridgeHub.cs:116-117,161-166).
- Spreadsheet edits with no window open, on the real GridCraft engine, if the owner wants that back after gridcraft_* is deleted.
- A kernel on a Spark: window sessions live in one process (StudioBridgeHub.cs:110), so a tool call that lands on another node finds no window.
- Studios on Linux desktop. B-ui-kit.md:94 leaves the Linux web view out of this iteration.
- Move ArtCraftCatalog and its file-system code out of the Contracts folder (IArtCraftStudio.cs:92-374). No package has a separate Contracts project today (0 found under software/).
- A 'New file' choice on the hub, only if recent files alone prove too thin in use.

## What gets deleted

**Safe to delete in M1**

- ArtCraftHubScreen.cs:48-49,278-284 ArtCraftLaunchStudio signal and handler. Searched software, sdk, os, tests, ui, tools: no sender, no other reader.
- ArtCraftHubScreen.cs:75 DefaultRecentFiles (always empty, used only inside this file) and :93-96 the OnActivateAsync override that only calls base.
- ArtCraftHubScreen.cs:101,116,120 the server-OS save hint, the always-green pill and the hero line. Deleted with it: the 'craft-web-host' check in ArtCraftHostBridge.feature:11 and ArtCraftHostBridgeSteps.cs:146.
- ArtCraftSettingsContributor.cs (whole file) and its registration ArtCraftSuiteSoftware.cs:179. No code reads its four keys. Deleted with it: ArtCraftHostBridgeSteps.cs:152-159, feature line 12.
- IArtCraftStudio.cs:13-14 AccentColor and CliBinary on the studio descriptor, and the two values in each catalog row. Searched software, sdk, os, tests, ui: no reader.
- ArtCraftStudio.cs:195 '_ = saveAs;', a line that only hides an unused argument.
- Sculta's empty GLB writer: ArtCraftCodecs.cs:23,26,40,46-68. Deleted with it: the Sculta half of Specs/artcraft.feature:7-8 and ArtCraftSteps.cs:61-72.
- ArtCraftCodecs.cs:75 demo rows for an empty sheet. Changed with it: artcraft.feature:5-6 gets a real CSV, because ArtCraftSteps.cs:57 asserts 'Total,30' from the demo rows.

**Delete only together with its replacement**

- SolidCraft and Sculta catalog rows (IArtCraftStudio.cs:114-115): with ArtCraftHubScreen.cs:72,159-168,303-306, the cube page ArtCraftWebEndpoints.cs:64-76,752-753,762-802 and host.html:44,62-63.
- Same change, other packages: MarketplaceStoreCatalog.cs:385-410, MediaGallery.cs:160, GalleryScreen.cs:86-93, gallery.feature:6, CommandCenterScreen.cs:224.
- Same change, Dart, tests, assets: artcraft_viewport_screen.dart:58-59,435-436; artcraft_install_stage.dart:172-173; ArtCraftOptionsFacts.cs:19; ArtCraftBundleProvisionerFacts.cs:112-113; solidcraft.png.
- ArtCraftLiveToolContributor.cs and GridCraftToolContributor.cs: with the new contributor, TurnPipeline.cs:713,756, golden_50_eval_cases.json:12-16, SemanticToolBelt.feature:3,5, OnnxPerceptionSteps.cs:72.
- Codecs/GridCraftWorkbook.cs: with GridCraftExcelWorkflow.feature, GridCraftExcelSteps.cs and StudioBridgeAndLeaseFacts.cs:34-43,63-96, after the owner accepts losing windowless xlsx edits.
- os/IntoChat.Kernel/Mcp/Tools/ArtCraftMcpTools.cs: with McpHosting.cs:128, KernelMcpJsonContext.cs:102-111, SoftwareMcpProxyFacts.cs:121 and InternalsVisibleTo (ArtCraft.Software.Suite.csproj:30).
- Its artcraft_workspace_list, _read, _write: only once Files offers read and write tools to outside agents. Files has list, search and open only today (FilesToolContributor.cs:31-33).
- Offline tier and InvokeToolAsync (ArtCraftStudio.cs:217-310; rest of ArtCraftCodecs.cs; IArtCraftStudio.cs:82-86): after the kernel tool goes. Rewrite StudioToolHonestyFacts.cs; drop ArtCraftStudio.cs:36.
- Catalog row 'artcraft' (IArtCraftStudio.cs:98): with its four skips (ArtCraftSuiteSoftware.cs:155; ArtCraftWebEndpoints.cs:41,59,102) and the kernel list that prints it.
- SaveLeasedDocumentAsync (IArtCraftStudio.cs:66-71; ArtCraftStudio.cs:63-129): only a spec calls it (ArtCraftHostBridgeSteps.cs:94). Delete after a test covers the real PUT route (ArtCraftWebEndpoints.cs:420-448).
- Hub state Tab, RecentFiles, StatusBanner and the tab and install signals (ArtCraftHubScreen.cs:28-31,36-40,51-52): with the M2 rewrite, ArtCraftHostBridgeSteps.cs:128-137 and the Dart test :48-61,127-131.
- IArtCraftHubScreen.RecordRecentFileAsync and its status text (IArtCraftStudio.cs:56; ArtCraftHubScreen.cs:45-46,257-276): replaced by the recent-files grain calling one plain 'changed' method on the hub.
- The Settings app's own ArtCraft pane, four state fields and section id (SettingsVaultAndAccessPanes.cs:110-141; SettingsScreen.cs:46-49,253,457-460): by C-S1 item 3, ids reserved.
- artcraft_install_stage.dart and the Dart studio list (artcraft_viewport_screen.dart:42-60,419-438): only with the later C# studio screen. Callers: neuron_window_screen.dart:56-157; intochat_app.dart:325,451.
- 'videocraft' alias, written twice (IArtCraftStudio.cs:130; ArtCraftSuiteSoftware.cs:41): keep one copy. Specs assert it (ArtCraftOptionsFacts.cs:18; StudioBridgeAndLeaseFacts.cs:49).
- Keep, do not delete: ArtCraftStudioMcpServer.cs, its 'request' tool and ArtCraftMcpSeedProvider.cs. design/EXPORT.md:46-111 and Specs/StudioMcpServerFacts.cs depend on them.

## Done when

1. M1: a test renders the hub view and the studio host page and finds none of: craft-web-host, WASM, GitHub, FastCDC, rollback, codec, 17, 18. It fails when one is put back.
2. M1: a search of software/, sdk/, os/, ui/lib and ui/assets for 'solidcraft' and 'sculta', any case, finds nothing. The tile test lists exactly 15 studio tiles, each with the Preview mark.
3. M1: an endpoint test PUTs bytes to 'storage://<mount>/a/b/x.csv'. The file is at a/b/x.csv in that mount and the recorded address is the same. A second test PUTs to a shared local path.
4. M2: a screen test with three recent files finds three rows and no tabs, grid, pill or badge; with none it finds the empty state and one button. Goldens at 680x500 in both themes show no overflow.
5. M2: a spec opens a file through the open route with the hub open. The next view the hub publishes has that file as its first row, and artcraft_document_list returns it first.
6. M2: in the integration host, artcraft_document_save shows an approval card and the file bytes are unchanged until Allow once; Deny leaves them unchanged. 'file.saveAs' through artcraft_command_run is refused.
7. M2: the tool catalog holds exactly six artcraft_* names. A search finds no gridcraft_*, artcraft_execute, artcraft_tool_call or artcraft_workspace_*. /mcp/figcraft still lists its 7 tools.
8. M2, by hand on a packaged Mac build: each listed studio opens a file, changes it, saves, reopens and shows the change. The table is in the pull request; a failing studio is not in the catalog.

## Depends on

**Steps of the existing plan**

- A6, A6b: recent files are saved through grain state; state fields removed from the hub keep their ids.
- D1, D1a: the Stage property, the Preview mark on tiles, refusal of hidden screens. The 15 studio tiles are hand-built and need the mark too.
- D4: the copy check and its word list. Add craft-web-host, WASM and rollback for this package's strings.
- D14 and C-S1 item 3: the one Settings delete change removes the four contributed ArtCraft fields and the Settings app's own ArtCraft pane.
- D11: Marketplace drops the SolidCraft and Sculta cards in the same change as the catalog rows.
- B3 (row default) and B4 (page frame): the M2 hub is one capped column with one row that must not wrap.
- B1, B2: view fixtures and goldens for the hub's states, before and after the rewrite.
- B7: server-OS wording. Both ArtCraft lines it lists are deleted in M1 here, so B7 only needs its architecture fact to keep them out.
- B8: window titles come from the tile title, not the app id (intochat_app.dart:331-333).
- C-A1, C-A2: the approval card and the wrapper that honours RequiresApproval on contributed tools. Without them artcraft_document_save must not ship.
- C-A3b, C-A3c: screen_read and screen_act. The hub joins their app list after the M2 rewrite.
- A15 and B9: the document pass for studio counts and names, and design/EXPORT.md:88,98, which names figcraft:get_node and figcraft:export; the built-in server's 7 tools do not include them.

**Where the existing plan already covers this app, and where this brief differs**

- D-honest-apps.md:92 and D4 (line 391): ArtCraft is Ready; one label is derived from the count. Disagree: two fake studios, a broken mount save and untrue text. Preview at M1.
- D2 done-when (line 263) lists 'ArtCraft and the studio tiles it registers' with no Preview. It becomes Preview, and 15 tiles.
- C-S1 items 2-3 (C-core-loop.md:157-158): shows contributed ArtCraft rows as labels and deletes the Settings ArtCraft pane. Further: the contributor has no read key, so the file goes.
- D14 names six dead keys. The four ArtCraft keys are not on its list. Add them there; the critic ruling gives the delete to the one Settings change.
- D11 (lines 607, 620): 'ArtCraft studios keep their real download path'. Agreed. Only the two fake cards go.
- B7 (B-ui-kit.md:307-308,317) plans a client-side shortcut hint for the ArtCraft page. This brief deletes the hint, so B7's page test only checks that no key text is served.
- B13 (line 488) and B's out-of-scope list (line 99): the ArtCraft picker and folder shares stay unchanged. Agreed. 'Browse files' opens the Files app.
- B-ui-kit.md:94 leaves the Linux desktop web view out. So studios do not work on Linux desktop at M2; this brief only fixes the message.
- C-A3b's default screen list is Settings and Calculator. The hub joins after M2. The studio window cannot join: it is not a C# screen.
- DESIGN.md section 11: three fixed Assistant tools, typed tools for high-value actions. Six tools here replace seven in-app and six kernel tools.
- Critic ruling listed seven tool names; decision 2 allows six. artcraft_document_open is dropped because the critic gives opening to window_open.

**Shared work no step covers yet**

- Who acted, person or assistant, on a write. A tool contributor gets only the brain id (ISoftwareToolContributor.cs:15-19). No step in A to F covers it.
- A shared web view control with save, file-pick and unsaved callbacks, so the studio window can become a C# screen. No step covers it (critic: ui-kit, ArtCraft as first user).
- One file-type-to-app map for Files, window_open and ArtCraft (FileAssociationCatalog.cs:60-70 against IArtCraftStudio.cs:99-113). No step covers it.
- Approval for outside agents on /mcp/{studio}: save_file and run_command write files unasked. C-A1 only records what such a caller counts as; the fix is left to workstream E.
- window_open with an item id and one 'Open in <app>' chat card (critic: shared). WindowOpenRequested carries AppId, DocumentPath, PopOut only (sdk/IntoChat.Sdk.UI/Signals/WindowSignals.cs:5-8).
- Typed tool answers with a picture and one shared result and error shape. A contributor returns a plain string today (ISoftwareToolContributor.cs:15-19).
- Read and write file tools in Files for outside agents, before the kernel's artcraft_workspace_* tools can be deleted.
- Arrow-key movement in lists. Not found in workstream B's steps.

## Size and risks

The package is 7,356 lines (1,959 of them specs), plus 1,579 Dart lines for the studio window and a 462-line kernel tool file. M1 is small to medium: deletions, wording, one save fix, tile marks. M2 is large: one small grain, a hub rewrite, one tool contributor, a save-route rewrite, and deletions that reach the kernel, the assistant, Files, Marketplace, Gallery and four test suites outside the package. The checker's XL was for the first brief. Moving the studio window to C#, a separate Contracts project, restore, agent install and who-acted labels are now Later, which brings the own slice down to L.

- Nothing was built or run, and no studio was seen to open and save. The 15 studios are 0.x builds pulled from GitHub 'latest' with no hash check (ArtCraftBundleProvisioner.cs:23-37,415). The hand check decides Ready.
- Until C-A1 and C-A2 land, artcraft_save and the gridcraft_* tools overwrite files without asking. M1 ships with that gap unless the owner takes them off the Assistant's belt.
- Studio MCP servers are not marked local-only although save_file writes files (ISoftwareMcpServer.cs:14 defaults to false; ArtCraftStudioMcpServer.cs has no override). Workstream E should decide.
- The host page and studio assets are served without sign-in, and the host page posts messages to any parent origin (ArtCraftWebEndpoints.cs:31,36,52,195; host.html:79). Needs workstream E's review.
- Deleting gridcraft_* removes the only way to edit a spreadsheet with no window open. The owner should confirm before M2.
- Studio commands carry no 'writes to disk' flag this package can read. The 'file.' prefix rule in artcraft_command_run is a guess about studio naming and may miss an export command.
- A studio window can hold several files, but the bridge knows only person plus studio (StudioBridgeHub.cs:116-117). A tool keyed by document id can act only on the active file.
- The design page is an unbound sketch with no dark, empty or error frame. The M2 layout follows design/DESIGN.md and existing controls, not a drawn reference.
- If M1 work slips, hide the hub screen (D1 Hidden) and keep the studio tiles. The two fake studios must still be removed first.
- Earlier copies of saved files pile up in the content store with no way to use or clear them (ArtCraftStudio.cs:44-50,97-104; ArtCraftWebEndpoints.cs:438-443).
- DESIGN.md:23 records that the Chat-and-Settings-only scope of 2026-12-20 was lifted on 2027-01-02. ArtCraft M2 still comes after the daily loop (critic wave 4).
- Other sessions are editing this tree. Line numbers are from commit c12f420992 on branch mac-optimizations.

## What the check changed

- Kept the 15 per-studio MCP servers and the raw 'request' tool. The first brief deleted them; the design token and icon export runs on /mcp/figcraft (design/EXPORT.md:3,46-71).
- Tools cut from 8 to 6. Dropped artcraft_studio_install (critic: Marketplace owns install; the person installs on first open) and artcraft_document_open (window_open owns opening).
- Removed every invented kit part: Page, Toolbar, Section, InlineStatus, ContentState, Follow. The layout uses Column.MaxWidth, Row, SearchBox, ListItem, EmptyState and Banner, which exist.
- The M2 hub no longer lists studios. Critic ruling: Command Center owns opening apps; the hub keeps recent files only.
- Live update needs no new helper. The studio grain already calls the hub screen, which redraws for the open window (ArtCraftStudio.cs:200-215).
- Split by milestone: M1 Preview (deletions, truth, one save fix), M2 Ready. The first brief was one 'ship_reduced' block sized L that the checker showed was XL.
- Moved to Later: the studio window as a C# screen, restore, a separate Contracts project, who-acted labels, agent install. Each waits on shared work no step covers.
- Deletion list corrected. Nine of seventeen items had live users; they moved to delete_with with their callers (TurnPipeline.cs:713, McpHosting.cs:128, Marketplace, Gallery, specs).
- Added the mount-save bug the first brief missed: the folder is lost and a broken path is recorded (ArtCraftWebEndpoints.cs:353,372-379).
- Approval corrected. IToolExecutionGate is unused and C-A1 deletes it; approval comes from C-A2's wrapper. Save asks first because it overwrites. 'file.*' commands are refused.
- Facts fixed: '17' is in five hub strings, not three; the fake studios show a pill, not a version; a second window of a studio replaces the first; Settings has four more dead toggles.
- design_vs_real now comes from the committed design file (page 4455, read in memory): 10 cards drawn against 17 coded, no search, no states, no token bindings.
- One small recent-files grain replaces the first brief's one big merged grain. Storage is 'saved through grain state (A6)'. The second grain key dies with the kernel tool.
- Error codes follow the critic's fixed list (unavailable, not_allowed, already_exists, not_found), not not_open, not_ready, not_shared.
- Dropped the claim that agents must not open windows unasked: no source was found, and Specs/StudioMcpServerFacts.cs:32 specifies the opposite for /mcp tools.
- Dropped 'the core already works' as a verdict reason. It was read from code, not seen; the browser tests switch ArtCraft off (WebShellHost.cs:38).
