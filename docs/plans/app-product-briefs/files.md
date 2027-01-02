# Files

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Browsing local folders, opening a file in its app, and the open/save picker that ArtCraft calls are real in code. Around them the screen states things that are not true: a fixed 'Used In' value, made-up custody labels, a SHA that is wrong above 64 MB, a search box that only filters rows already loaded, four locations listed whether or not they are connected, and two settings toggles nothing reads. Basic jobs are missing or broken: there is no rename, move or delete on screen, and New folder returns silently on a local folder. The assistant's three tools bypass the app's own contract, and its search sees only the top level of each location. None of this was seen on a running build; every point is read from code.

## What it is for

Files is where a person, and the assistant on their behalf, finds, reads, opens and tidies the files in the folders IntoChat may use. Other apps ask it for a file to open or a place to save.

**Closest known product:** macOS Finder cut down to one window, limited to the folders IntoChat is allowed to use. The AI-native part: the assistant uses the same list, search, read, move and delete verbs as the person, and asks before it reads or deletes.

**The jobs it must do for real:**

1. Find a file in an allowed folder, by browsing or by search, see what it is, and open it in the app that edits it.
2. Answer another app's request for a file to open or a place to save (the picker the ArtCraft studios already call).
3. Keep folders tidy: new folder, rename, move, copy, delete. Done by the person, or by the assistant with approval where the rules ask for it.

**Why these states:** M1: workstream D already lists Files as Ready (D-honest-apps.md:84). That is honest only after the M1 deletions in this brief, because today the screen states untrue things. Browse, open and the picker are real in code, and missing features are not fake features. Nothing here was run: if the owner's M1 acceptance pass on a packaged build finds browse or open broken, ship it as Preview instead. M2: Ready, with the three core jobs real on local folders, the screen rebuilt from controls that exist, and six typed tools behind the approval loop.

## What is real and what is fake today

**Real**

- Browsing local folders through the local disk grain, with a deny list for .ssh, .aws, .gnupg and .intochat (LocalDiskStorage.cs:161-200; HardDenyList.cs:5; FilesSoftware.cs:26).
- Back, Up and breadcrumbs (FilesScreen.cs:445-502).
- Opening a file in its app through an open-window intent that carries the path (FilesViewBuilder.cs:326-327; ui/lib/shell/intochat_app.dart:309-316).
- File type to app mapping for 14 apps (sdk/IntoChat.Sdk.Storage/FileAssociationCatalog.cs:60-73).
- Open and Save picker called by ArtCraft studios; the answer reaches the client (FilesScreen.cs:288-363; artcraft_viewport_screen.dart:282,322; WorkspaceEventStream.cs:91-108).
- Hand-off to the system file dialog (FilesScreen.cs:382-401; WorkspaceEventStream.cs:130-134).
- The local disk grain can create folders, write, rename, move, copy and delete (LocalDiskStorage.cs:251-367). Nothing on screen calls rename, move, copy or delete.
- Name filter over the loaded rows, three type chips, and a list/grid toggle (FilesCatalogBuilder.cs:252-294; FilesScreen.cs:514-572).
- Copy between locations exists in the explorer grain; only a spec calls it (FilesExplorer.cs:51-83; Specs/FilesSteps.cs:122).
- The Refresh button re-lists the open folder (FilesScreen.cs:504-505).
- Last location and folder are kept in grain state (FilesScreen.cs:133,254-266). Saved through grain state (A6).

**Fake or untrue**

- 'Used In' is always the text 'Workspace Index' (FilesCatalogBuilder.cs:401).
- 'Custody' is a fixed string per location, e.g. 'Encrypted ShardCid (storage://cloud/)' or 'Sovereign Brain Custody' (FilesCatalogBuilder.cs:416-427).
- SHA-256 for a file above 64 MB hashes only the first 64 MB, so the digest shown is wrong (LocalDiskStorage.cs:219; FilesCatalogBuilder.cs:333-339).
- Search placeholder promises every source. It filters rows already loaded, at most 120 (FilesViewBuilder.cs:219; FilesCatalogBuilder.cs:283-293).
- Tree always lists IntoChat Workspace, Google Drive, IntoChat Cloud and Shared via Mesh (FilesViewBuilder.cs:313-320). Local disk is the only one Files adds itself (FilesCatalogBuilder.cs:74-77).
- New folder on a local folder returns silently: the handler reads a list that does not hold the local location (FilesScreen.cs:687-692). The kernel asks for a grain not found (KernelCapabilityConnections.cs:50).
- Writes use a folder list that is empty unless configured; reads use the access broker's list (LocalDiskStorage.cs:31,163,472-484; IFilesExplorer.cs:10). Only a spec fills it (FilesSteps.cs:67).
- 'New > Note (.md)' and five more entries create no file. They open an app window and ignore the folder (FilesScreen.cs:711-733).
- Two settings toggles have no reader anywhere: files.direct_save_lease and files.hard_deny_enforced (FilesSettingsContributor.cs:14,19).
- 'Manage Custody' asks for settings pane 'local-access', which does not exist, so Settings opens on General (FilesViewBuilder.cs:448; SettingsScreen.cs:1090-1103).
- Picker Open with nothing selected returns the first file in the list (FilesScreen.cs:349-350). AllowMultiple is accepted but one file comes back (FilesScreen.cs:297,361).
- Storage errors are swallowed, so a location that failed looks like an empty folder (FilesCatalogBuilder.cs:68-71,95-98,181-184,239-242).
- Lists are cut at 200 loaded and 120 shown with no message; the status bar counts only what is shown (FilesCatalogBuilder.cs:41,156,293; FilesViewBuilder.cs:84-88).
- Modified time is printed in UTC with no zone label; a missing date reads 'Recently synced' (LocalDiskStorage.cs:516,526; FilesCatalogBuilder.cs:388-390).
- An empty folder shows 'No matching files' and 'Reset Filters' (FilesViewBuilder.cs:451-457).
- 'HardDenyList Active' is a fixed badge, not a reading of any state (FilesViewBuilder.cs:89).
- Only direct writes announce a change; streamed writes do not (LocalDiskStorage.cs:365,450-463,546-552). No production code listens for the announcement: not found.

## Design frame against the real screen

- How read: design from the committed file design/IntoChat.figcraft (document.json, page node 4389), unpacked in memory. Real side from code only. No running app and no live design tool was used.
- Frame is Windows only: 'Win32Titlebar' with title 'IntoChat Files · List View' (nodes 14333-14334). Code titles the view 'Files' (FilesViewBuilder.cs:115). No macOS frame exists.
- Frame toolbar is one 58 px bar: search, five pills, 'Grid View' (node 14339). Code has two rows plus Back, Up, breadcrumbs, New, New folder and Refresh (FilesViewBuilder.cs:42-46,207-258).
- Frame has no breadcrumbs and no Back or Up in the explorer. Code has both (FilesViewBuilder.cs:211-213).
- Frame tree has 4 flat locations (nodes 14357-14364). Code has 6, adding 'All Sources' and 'IntoChat Cloud', with child folders (FilesViewBuilder.cs:313-320).
- Frame rows are 54 high with an app-named button (nodes 14366-14373). Code rows are 44 high with an action button and a separate menu button (ic_file_entry_row.dart:69,164-177).
- Frame inspector subtitle reads file content: 'Excel Workbook · 12 rows × 4 cols' (node 14400). Code shows category and size only (FilesViewBuilder.cs:420).
- Frame 'Used In: 2 Chats · Q4 Forecast Space' (node 14414). Code always shows 'Workspace Index' (FilesCatalogBuilder.cs:401). Neither is backed by data.
- Frame 'Modified: Today, 14:22' (node 14412). Code prints a fixed pattern, year-month-day hour:minute, in UTC (FilesCatalogBuilder.cs:389).
- Frame context menu has 'Share via Mesh' (node 14325). Code has no share item (FilesViewBuilder.cs:441-449).
- Frame has no status bar. Code adds one with a 'HardDenyList Active' badge (FilesViewBuilder.cs:86-90).
- Frame picker shows a badge 'DigitalBrain Signal: SelectFiles (…)' and 'Open Selected File' (nodes 34560, 34586). Code has no badge and says 'Open' (FilesViewBuilder.cs:189-193).
- Frame panes are 240 / 840 / 360 wide (nodes 14356, 14365, 14398). Code uses leading extents 225 and 560 (FilesViewBuilder.cs:73,78).
- Page 14 holds five frames: header, context menu, list, grid, picker. There is no dark theme, empty, loading, error or small-window frame.
- Frame and code both show raw host paths (node 34584 'E:\intochat\…'; FilesViewBuilder.cs:177,187).
- The frame still draws Custody, SHA-256, Manage Custody and Ask Assistant (nodes 14409, 14415, 14328, 14322). This brief deletes them, so the frame is redrawn with the M2 screen.

## Target screen at M2

```text
+--------------------------------------------------------------------------+
| < ^ Mac > Downloads [Search Downloads] Sort v New folder Refresh [Open]  |
+---------------+--------------------------------------+-------------------+
| Mac           | Name               Modified     Size | Q4 targets.pdf    |
|   Desktop     | > Invoices         1 Jan           - | PDF, 612 KB       |
|   Documents   | > Reports          2 Jan           - |                   |
| * Downloads   |   Book1.xlsx       2 Jan       43 KB | Opens in PdfCraft |
|               | [ Q4 targets.pdf ] 1 Jan      612 KB | In      Downloads |
|               |   notes.md         30 Dec       2 KB | Changed 1 Jan     |
|               |                                      |                   |
|               |   ( Show 100 more )                  | Rename            |
|               |                                      | Move to...        |
|               |                                      | Copy to...        |
|               |                                      | Delete...         |
+---------------+--------------------------------------+-------------------+
| 2 folders, 3 files                                                       |
+--------------------------------------------------------------------------+
Frame: DockPanel. Top: one Row. Left: TreeView. Middle: FileEntryRow list
in a ScrollViewer. Right: detail pane (PropertyGrid and plain Buttons).
Bottom: StatusBar. Sort is a Select. All of these controls exist today.
```

- Frame is the existing DockPanel. It fills the window (neuron_window_screen.dart:227-233), so B4's centred page width does not apply. That is right for a file manager.
- Top: one Row. Back, Up, BreadcrumbBar, SearchBox, a Select for sort, 'New folder', Refresh, and one primary button 'Open'. No second row and no second primary.
- Left: TreeView of locations that exist. Local folders sit under the kernel host's display name (B7, from workstream E). Until then the label names no operating system. 'Mac' in the sketch is an example name.
- Middle: FileEntryRow list in a ScrollViewer, 100 rows a page, then a plain 'Show 100 more' button. Above it one Row of three Text labels: Name, Modified, Size.
- Right: detail pane, shown on selection. Name, kind and size, 'Opens in', folder and modified date in a PropertyGrid; then Rename, Move to…, Copy to…, Delete… as plain buttons.
- Bottom: StatusBar with a plain count. A Banner appears only when a folder cannot be read.
- Row menu: MenuAnchor (Actions.cs:448-452) with Open, Rename, Move to…, Copy to…, Delete…. The ModalOverlay it replaces makes the host re-wrap the whole window in a padded scroll view (neuron_window_screen.dart:199-222).
- States: empty folder = EmptyState 'This folder is empty' with New folder; no results = 'No files match "budget"' with Clear search; error = Banner with Try again.
- Picker is the same frame without the detail pane: title 'Open a file' or 'Save as', a name field in the bottom Row for Save, Cancel, and one primary 'Open' or 'Save'.
- The person's actions map to contract verbs: browse = List, search = Search, details = Read, new folder = Create, rename, move or copy = Move, delete = Delete.
- Saved state keeps only: location, folder, sort and a pending picker request. Retired state slots 3 to 10 are never reused (FilesScreen.cs:27-34); a saved location 'all' falls back to the first folder.
- Stable control keys, so screen_read and screen_act can name them: files.back, files.up, files.search, files.sort, files.new-folder, files.refresh, files.open, files.row.{id}, files.rename, files.move, files.delete.
- The picker's 'Use system dialog…' button carries C-S1's person-only mark, so screen_act cannot open a native dialog on the person's screen.
- Sizes come from exported tokens. Row height is hard-coded 44 in the row control (ic_file_entry_row.dart:69); B5 removes its literal 11 px text and the nested borders.

## Changes a person will notice

- One click selects a row; 'Open' or the row's action button opens it. Today a click on a folder navigates at once and a file needs the small button (FilesViewBuilder.cs:340-342).
- One primary action. Today New, Create, inspector Open and menu Open are all primary (FilesViewBuilder.cs:52,233,424-427,445-446).
- Replace the modal of buttons with a MenuAnchor row menu (FilesViewBuilder.cs:98-113,441-449).
- Add rename, move, copy and delete, with a confirm for delete. None exists on screen today: not found in FilesViewBuilder.cs.
- Add sort by name, date or size. Order is fixed today: folders first, then name (FilesCatalogBuilder.cs:247-250).
- Search looks inside the open folder and its subfolders, runs on Enter, and the placeholder says where it looks.
- Do not widen folder access when a file is opened (FilesScreen.cs:421-437,623,644). The one agent path stays request_folder_access, which asks (DigitalBrainToolFunctions.cs:153-179).
- Remove nested frames: a framed split pane holds an elevated panel and bordered rows (FilesViewBuilder.cs:82,410-413; ic_file_entry_row.dart:71-75).
- Remove the source pill on every row; the folder is already in the breadcrumb and the detail pane (FilesViewBuilder.cs:350; ic_file_entry_row.dart:108-127).
- Remove text size overrides 15 and 12 and raw spacing numbers 6, 8, 10, 12, 14 (FilesViewBuilder.cs:55,74,79-81,94,413,419-420).
- Offer Open only for an app that is installed and not Hidden. Step D1a refuses Hidden ids, so the button would open nothing.
- Picker's bottom row says 'Saves to Downloads' in words, not a full path or a storage:// address (FilesViewBuilder.cs:177,187).
- Keep Refresh. A file changed in Finder raises no signal, so the list cannot follow it by itself.
- Keyboard: Enter in the name field saves, Esc closes the menu or the picker. Arrow keys and double-click in the list need the row control change under shared work.

**Wording**

- 'Search This Mac, Workspace, Drive & Mesh...' -> M1: 'Filter this folder'. M2: 'Search Downloads' (the open folder's name) (FilesViewBuilder.cs:219)
- 'This Mac' / 'This PC' / 'This Computer' -> the kernel host's display name; until workstream E gives one, 'Local folders' (FilesCatalogBuilder.cs:413-414)
- 'All Sources' -> removed at M2; the window opens on the last folder (FilesViewBuilder.cs:314)
- 'Metadata Inspector' and 'Select a file to inspect its Source, Custody lease, and SHA-256 digest.' -> removed (FilesViewBuilder.cs:400-403)
- 'All mounted folders enforce HardDenyList confinement.' and 'HardDenyList Active' -> removed (FilesViewBuilder.cs:403,89)
- 'No matching files' + 'Reset Filters' -> empty folder: 'This folder is empty'. No results: 'No files match "budget"' + 'Clear search' (FilesViewBuilder.cs:451-457)
- 'Could not load mounts: {exception text}' -> 'Files could not open this folder. Nothing was changed.' + 'Try again' (FilesScreen.cs:182)
- 'Save {Caller} Document' -> 'Save as'; 'Open in {Caller}' -> 'Open a file'; 'Save Here' -> 'Save' (FilesViewBuilder.cs:129,179)
- 'Browse This PC (Windows Dialog)…' / 'Save on This Mac…' -> 'Use system dialog…' (FilesViewBuilder.cs:124-126)
- 'Studio Filter' / 'All Files' -> 'Matching files' / 'All files' (FilesViewBuilder.cs:149)
- Placeholder 'Untitled.figcraft' -> the caller's suggested name, else 'Untitled' (FilesViewBuilder.cs:172; FilesScreen.cs:205)
- 'Open Folder' -> 'Open' (FilesViewBuilder.cs:424,445)
- 'Refresh mounts' -> 'Refresh' (FilesViewBuilder.cs:243)
- '3 folders · 12 files' -> '3 folders, 12 files' (FilesViewBuilder.cs:88)
- 'Recently synced' -> blank (FilesCatalogBuilder.cs:390)
- 'IntoChat Workspace' -> 'Workspace', shown only when that location exists (FilesViewBuilder.cs:316,462)
- Package title 'IntoChat Files' -> 'Files'; description 'OS File Manager and confined LocalDiskStorage IStorage provider…' -> 'Browse, open and tidy files.' (FilesSoftware.cs:31-32)
- Operation text 'Refresh mounted storage providers.' -> 'Reload the open folder.' (FilesScreen.cs:169)

## How an agent uses it

**Today**

- Three tools exist: files_list_mounts, files_search, files_open_in_studio (FilesToolContributor.cs:31-52). No read, list-folder, create, rename, move or delete tool: not found.
- files_search lists the top level of each location, 48 items at most. With two or more local folders it returns only the folder names (FilesToolContributor.cs:95; FilesCatalogBuilder.cs:203-211,217).
- Tools skip the contract. They call the view helper and the mounts service directly; IFilesExplorer is used only to build an id (FilesToolContributor.cs:80-96,136).
- The screen skips the contract too. No call to IFilesExplorer in FilesScreen.cs: not found. Only specs call it (Specs/FilesSteps.cs:41).
- files_open_in_studio duplicates the built-in window_open; both publish the same open request with a host path (FilesToolContributor.cs:133-140; CapabilityRoutingContextProvider.cs:370-432).
- No code reads RequiresApproval; contributed tools are added with no approval wrapper (ISoftwareToolContributor.cs:8; CapabilityRoutingContextProvider.cs:249-254). Step C-A2 fixes this.
- Errors come back as normal results: ok:false with 'Parameter 'uri' is required.' or 'lease_required' (FilesToolContributor.cs:108-110,126-128).
- Search results carry full host paths and the internal source label (FilesToolContributor.cs:99; FilesCatalogBuilder.cs:404).
- The open screen does not follow file changes. No handler for storage.item.changed in FilesScreen.cs, and no production listener anywhere: not found. Only Refresh re-lists.
- The built-in Assistant cannot read or act on app screens yet (DESIGN.md:35). Steps C-A3b and C-A3c add that; their default list is Settings and Calculator, not Files.
- Default folder access is the whole disk, and one agent tool, request_folder_access, can widen a narrower setting (HostAccessNeuron.cs:28,65-67; DigitalBrainToolFunctions.cs:153-179).

**Target tools**

- files_list(id?: folder, omit to list locations; cursor?; limit?: 50 at most) -> {kind:'files.list', items, nextCursor}. No approval.
- files_search(query; id?: folder to search inside, with subfolders; cursor?; limit?) -> files.list. No approval.
- files_read(id; maxChars?) -> files.item plus text and truncated. Text types only. Asks first: the text goes to whichever model answers, which may be off this computer.
- files_create(id: parent folder; name; kind: 'folder' or 'file'; text?) -> files.item. Never overwrites; fails with already_exists. No approval.
- files_move(id; to?: folder; name?: new name; copy?: keep the original) -> files.item. Rename is a new name in the same folder. Never overwrites. Asks first if 'to' is off this computer.
- files_delete(id) -> {kind:'files.deleted', id}. Asks first. The card says the delete cannot be undone.

**Example**

Person: "Find the Q4 targets PDF, put a copy in Reports, and delete the old draft."
1. files_search({query:"Q4 targets"}) -> files.list with 'Q4 targets.pdf' and 'Q4 targets draft.pdf' in Downloads.
2. files_search({query:"Reports"}) -> files.list with the folder Reports in Documents.
3. files_move({id: pdf, to: reports, copy: true}) -> files.item. No card: nothing is overwritten and nothing leaves this computer.
4. files_delete({id: draft}) -> chat shows a card: "Delete 'Q4 targets draft.pdf'? This cannot be undone." with Allow once and Deny. The person presses Allow once; the tool returns files.deleted.
5. After each write the Files grain asks the open Files window to re-list. The copy appears in Reports and the draft leaves Downloads without reopening the window.

## Speed and load

- Stop hashing on select. It reads up to 64 MB into memory on every click (FilesScreen.cs:583-604; FilesCatalogBuilder.cs:333-339; LocalDiskStorage.cs:219). M1.
- Local listing stats and sorts the whole folder before taking a page, and returns no cursor (LocalDiskStorage.cs:172-199). Add a real cursor; 100 rows a page.
- Each navigation lists every location and the local roots again (FilesCatalogBuilder.cs:61-99). Keep the list in the explorer grain; reload it on Refresh.
- Search sends every keystroke to the grain and re-renders up to 120 rows (FilesViewBuilder.cs:214-220; FilesScreen.cs:507-512). Run it on Enter.
- Local search walks every subfolder inside the grain's turn with no time limit, and one unreadable folder ends it with an error (LocalDiskStorage.cs:376-405). Add a time limit; skip errors.
- Copy between locations reads the whole file into memory (FilesExplorer.cs:60). On local folders use the storage Copy plan (LocalDiskStorage.cs:350-360). Across locations use ranged reads, as D7 found.
- Blocking disk calls run inside the grain's turn: folder scan, recursive delete, move (LocalDiskStorage.cs:172,298,318,338). Run them off the turn, without ConfigureAwait(false) (rule DB0050).
- Back history grows without limit in memory (FilesScreen.cs:142). Cap it at 50.
- The list is not virtual: every loaded row is a widget (FilesViewBuilder.cs:336-360). Paging at 100 keeps it bounded and replaces the silent caps of 200 and 120.
- The view-mode toggle saves state on every press (FilesScreen.cs:571). After M2 only folder and sort are saved, on change.

## Work

**For M1**

1. Delete the Custody, Used In and SHA-256 rows and the hashing on every select (FilesViewBuilder.cs:433,435-436; FilesScreen.cs:583-604). This replaces step D7; see overlaps.
2. Delete the 'HardDenyList Active' badge, the 'Metadata Inspector' text and the whole settings section with its two unread toggles (FilesViewBuilder.cs:89,400-403; FilesSettingsContributor.cs; FilesSoftware.cs:59).
3. Sidebar lists only locations that exist (step D4). Remove the 'Source:' chip that cycles through Drive, Cloud and Mesh (FilesViewBuilder.cs:256; FilesScreen.cs:518-530).
4. Delete the 'New' document menu, 'Ask Assistant' and 'Manage Custody'. None does what its label says (FilesViewBuilder.cs:221-236,428,447-448; FilesScreen.cs:710-733).
5. Search box says 'Filter this folder'. The status bar says when the list is cut, e.g. 'Showing the first 120' (FilesViewBuilder.cs:219,84-88; FilesCatalogBuilder.cs:41,293).
6. Stop hiding storage errors. A folder that failed shows 'Files could not open this folder' and Try again, not an empty list (FilesCatalogBuilder.cs:68-71,181-184).
7. Hide New folder until M2. It returns silently today because the handler cannot find the local location (FilesScreen.cs:687-692).
8. Picker: never choose a file for the person. Open stays disabled until they select one (FilesScreen.cs:249,349-350; FilesViewBuilder.cs:31-33).
9. Picker: start in a real folder. Opened at the top level, Save returns a storage://workspace/ address for a location Files does not list (FilesScreen.cs:206-208).
10. Delete the three tools files_list_mounts, files_search and files_open_in_studio. At M1 the assistant can only open the Files window with window_open (FilesToolContributor.cs:31-52).
11. Print the modified time in the host's local time. Today it is UTC with no label (LocalDiskStorage.cs:516,526; FilesCatalogBuilder.cs:389). 'Recently synced' for a missing date becomes blank.
12. Package title becomes 'Files'; reword both descriptions and the two operation texts, keeping the operation entries (FilesSoftware.cs:31-32; FilesScreen.cs:165-169).
13. Delete dead code with no caller: ResolveOpenIntentAsync, AppLaunchIntent, FilesOptions.DefaultPageSize, FilesOpenInApp (FilesExplorer.cs:85-117; IFilesExplorer.cs:12-13,27-32; FilesScreen.cs:635-653).
14. Rewrite, in the same change, the specs that pass by finding the deleted strings (files.feature:19-29; FilesSteps.cs:209-239; FilesPickerAndOpenIntentFacts.cs:53-55,101-118).
15. Confirm on a packaged Mac build: browse a local folder, open a file in its app, and open and save from one ArtCraft studio. This needs a person.

**For M2**

1. LocalDiskStorage.cs: one folder list for reads and writes (lines 163 vs 472-484); List honours cursor and sort; Search honours the folder, skips unreadable folders; creating never overwrites.
2. Contracts/IFilesExplorer.cs and FilesExplorer.cs become the one contract: ListLocations, List, Search, Read, Create, Move (also rename and copy), Delete. Screen and tools both call it.
3. FilesExplorer.cs owns the list of locations; remove the hand-made local insert from the view helper (FilesCatalogBuilder.cs:74-77). M2 covers local folders only.
4. FilesExplorer.cs: after each write, ask the open screen to re-list through IScreen.Request and the existing files.refresh handler (IScreen.cs:26-27; FilesScreen.cs:504-505). Prove it in C-A0a's host.
5. FilesScreen.cs: every handler calls a contract verb, then re-lists; write errors are shown. Also re-list when a window attaches (Screen.cs:211).
6. FilesScreen.cs: move the pending picker request from private fields into saved state (lines 146-153); honour InitialFolder (FileSignals.cs:30,39). Remove the folder grant on open (lines 623,644).
7. FilesViewBuilder.cs: rebuild to the sketch with existing controls: one toolbar Row, TreeView, FileEntryRow list with 'Show 100 more', detail pane, StatusBar. MenuAnchor replaces the modal menu.
8. Add rename, move, copy and delete for the person. Delete asks in a ContentDialog and says it cannot be undone (LocalDiskStorage.cs:292-303; Overlays.cs:30).
9. Delete the grid view, type chips and 'All Sources' with their signals and tests. FileGridCard leaves the sdk and Flutter in the same change, agreed with workstream B.
10. FilesToolContributor.cs: six tools, one per contract verb. Item: {kind:'files.item', id, title, isFolder, size, updatedAt, location}. files_read and files_delete ask first. Errors use the shared codes.
11. Switch the write tools on only after the owner decides the default folder access. Today the default is the whole disk (HostAccessNeuron.cs:28).
12. Apply B7 in FilesViewBuilder.cs:124-126 and FilesCatalogBuilder.cs:413-414,422: no text chosen by the server's operating system; the local location carries the host's display name.
13. Specs/: tool write shows on the open screen; the person's new folder is returned by files_list; files_delete waits for Allow once; picker; paging; search depth. Keep the deny-list scenario (files.feature:8-11).
14. Declare default and minimum window size on the screen attribute (FilesScreen.cs:131 has none). Add a Files bundle to B1's fixtures and B2's goldens in both themes.
15. Redraw the Files frames on FigCraft page 14 to the sketch, with dark theme, empty, error and minimum-size frames. Needs owner decision 9 and a person or agent allowed to edit the file.
16. Ask workstream C to add 'files' to the screen tool list once the specs pass (C-A3c), so screen_read and screen_act work on the real screen.

**Later**

- System Trash for delete on macOS, Windows and Linux. It needs native calls inside the Native AOT kernel with no suppressions.
- Other locations: Workspace, Google Drive, Mesh. Kernel ids are opaque (ConnectionStorage.cs:21-23) while Files splits ids as paths (FilesScreen.cs:470); one id plan must come first.
- Register local disk as a normal kernel storage connection and route writes through the kernel's write pipeline (KernelCapabilityConnections.cs:50,80-96; StorageWriteHandler.cs:13-45).
- files_write (replace a file's content) and overwrite on move or copy. Both ask first.
- Pictures as a thumbnail grid. Critic ruling: Files shows pictures in the list only until the kernel can serve thumbnails (D15).
- 'Ask about this file' from the detail pane, once chat can take a file reference instead of a raw path in the prompt.
- 'Changed by Assistant' mark. It needs a who-acted field on the shared storage signal (sdk/IntoChat.Sdk.Storage/StorageRef.cs:37-43).
- A virtual list for folders with thousands of items. No such control exists and workstream B adds none.
- 'Add folder…' with a folder dialog and a Settings list of allowed folders, if the owner makes 'chosen folders' the default.
- Picker: choose several files, or remove AllowMultiple from the shared signal (FileSignals.cs:29). Move the picker's system-dialog button to B13's FileDialog record.
- Compute SHA-256 on request (the rest of D7), only if someone asks for it.
- Opening a note found in Files goes to Notes by item id (critic ruling). It waits for the shared 'open an app at an item' work.

## What gets deleted

**Safe to delete in M1**

- ResolveOpenIntentAsync, AppLaunchIntent and FilesExplorer.GuessMediaType (FilesExplorer.cs:85-117; IFilesExplorer.cs:27-32,55): no caller in software, sdk, os, tests or ui.
- FilesOptions.DefaultPageSize (IFilesExplorer.cs:12-13): no reader in the repository. The Drive package has its own option of the same name.
- FilesSettingsContributor.cs and its registration (FilesSoftware.cs:59): neither key has a reader and no test names them.
- FilesToolContributor.cs, its registration (FilesSoftware.cs:60) and HydrateAsync (FilesCatalogBuilder.cs:43-51). Deleted with its one test: FilesPickerAndOpenIntentFacts.cs:107-118.
- FilesCreateNew, the CreateNewDocument handler and the 'New' menu (FilesScreen.cs:99-100,710-733; FilesViewBuilder.cs:221-236). Deleted with the asserts at FilesPickerAndOpenIntentFacts.cs:101-102.
- _shaCache, ComputeSha256Async, Sha256Short, FullSha256, CustodyLabel, UsedInLabel (FilesScreen.cs:141,583-604; FilesCatalogBuilder.cs:17,20-22,296-345). With files.feature:25-29 and FilesSteps.cs:226-239.
- FilesOpenInApp signal and handler (FilesScreen.cs:66-67,635-653): only a spec sends it. Deleted with the line FilesSteps.cs:221.
- 'HardDenyList Active' badge and the inspector placeholder text (FilesViewBuilder.cs:89,400-403). With the hand-written JSON line at ui/test/files_explorer_render_test.dart:65.
- 'Ask Assistant' and 'Manage Custody' buttons (FilesViewBuilder.cs:428,447-448): no test or spec names them for Files.
- The 'source-cycle' branch and its chip (FilesScreen.cs:518-530; FilesViewBuilder.cs:256): no test sends it.

**Delete only together with its replacement**

- Grid view: RenderThumbnailGrid, FilesToggleViewMode, FileGridCard (Display.cs:332; Node.cs:104), ic_file_grid_card.dart, its parser and host entries. With the M2 list and the six test sites named under risks.
- FilesToggleFilter, the type chips, FilesResetFilters and the 'All Sources' overview. With the M2 toolbar; rewrite FilesParallelismFacts.cs:12-34 and FilesSteps.cs:217.
- ContextMenuFileId, FilesOpenContextMenu, FilesCloseContextMenu and the ModalOverlay (FilesScreen.cs:31,60-64,609-615; FilesViewBuilder.cs:98-113). With the MenuAnchor row menu.
- FilesScreenState.Entries and LeasedFolders: only ever set to null (FilesScreen.cs:32,34,258,260). With the assert at FilesSteps.cs:219. Slots 8 and 10 are never reused.
- MachineDisplayName and the OS switches (FilesCatalogBuilder.cs:413-414,422; FilesViewBuilder.cs:124-126). With step B7; rewrite the asserts at FilesPickerAndOpenIntentFacts.cs:25-31.
- SourceBadge and DescribeSource. They also feed the name filter and two spec steps (FilesCatalogBuilder.cs:288; FilesSteps.cs:198,209; files.feature:22-23). With the M2 list and a rewritten scenario.
- FilesOpen (files.explorer.open): no production sender found, but three test sites send it (FilesSteps.cs:188; FilesPickerAndOpenIntentFacts.cs:97,134). Change those first, then delete.
- The sdk signal CreateNewDocument (FileSignals.cs:53-57,91): a public SDK type. Delete after the Files handler is gone and the private cloud repository has been searched.
- FilesExplorerState.LastBrowsedUri (FilesExplorer.cs:11,47): set, never read. With the contract rework; slot 0 is not reused.
- CopyAcrossMountsAsync (FilesExplorer.cs:51-83): replaced by the Move verb. It hard-codes Overwrite (line 73). With the copy scenario rewritten (files.feature:13-17).
- The hand-made local location insert (FilesCatalogBuilder.cs:74-77). With the explorer grain owning the list of locations.
- Seven of the eight HardDenyList.RegisterSegments('.intochat') calls (FilesSoftware.cs:26,55; LocalDiskStorage.cs:40,94,254,371,467,477). Keep one, with the deny-list scenario still green.
- ui/test/files_explorer_render_test.dart and ui/test/files_v5_explorer_test.dart: hand-written JSON of the old screen. Replace with B1's Files fixture and B2's goldens.
- Keep, do not delete: LocalDiskStorage.GuessMediaType (used at lines 248 and 444), FileEntryRow (the M2 list uses it), and the bundle operations 'open' and 'refresh' (checked at App.cs:117-122).

## Done when

1. M1 test: with no cloud location connected, the rendered Files view contains none of: Custody, Used In, SHA-256, HardDenyList, Workspace Index, Google Drive, IntoChat Cloud, Shared via Mesh.
2. M1 test: picker Confirm with nothing selected publishes no FilesSelected signal; after the person selects a file, Confirm publishes that file and no other.
3. M1 test: the Assistant's tool list, built with the Files package loaded, holds no tool whose name starts with files_.
4. M2 spec on a temporary local folder: the person's New folder, rename, move, copy and delete each change the disk. Delete shows a confirm first, and Cancel leaves the item in place.
5. M2 spec: a folder of 250 items lists 100; 'Show 100 more' adds the next 100 in the same order. Search from the open folder finds a file three folders down.
6. M2 spec in C-A0a's host: files_create makes a file, and the next read of the already open Files view lists it, with no Refresh press and no reopen.
7. M2 spec: the first files_delete call stops with an approval request. On Deny the file is still on disk and the tool returns an error. A turn with no reply sink is offered no files_delete.
8. M2: goldens for the Files bundle exist in both default themes at the declared default and minimum sizes with zero Flutter errors; B11's scan of the Files fixture finds no listed term and no host path in a label.

## Depends on

**Steps of the existing plan**

- D1, D1a, D2: the readiness property and the list that shows Files as Ready. D1a also refuses window_open for Hidden apps that a file type may point at.
- D4: sidebar built from real locations and the untrue Files labels, with the check that keeps them out. The M1 work here extends it to the whole inspector.
- D14 with C-S1: one combined list of dead settings keys. Files' two toggles are on it.
- A6: saved grain state, so the last folder, the sort and a pending picker request survive a restart.
- B7, with workstream E's identity step: a label for the local location that no server OS check picks. Covers FilesViewBuilder.cs:125-126 and FilesCatalogBuilder.cs:414,422.
- B1, B2: view fixture and goldens. Files is not in B1's first list of nine screens; its bundle is added with the M2 screen.
- B3, B5: the toolbar row keeps the search box on one line; one border per level and the type floor fix the nested frames and the 11 px pill in the file row.
- B11: copy check. Its start list names HardDenyList, OwnerTrusted, PIN-Vault, FastCDC and Windows drive paths, all present in Files today.
- C-A1, C-A2: the approval card and the approval flag made real. files_read and files_delete do not ship before both pass.
- C-A3b, C-A3c: screen_read and screen_act. Files joins the screen tool list only after its screen calls the contract (C-core-loop.md:291).
- C-A0a: the integration host, for the spec that a tool write shows on the open screen.
- B13: leaves the Files picker unchanged. Files needs only that B13 does not break the files.select and files.save path ArtCraft uses.

**Where the existing plan already covers this app, and where this brief differs**

- D's table (D-honest-apps.md:84) says 'Ready (already real)', steps D4 and D7, size M. This brief agrees on Ready and disagrees on 'already real': New folder, search and the tools are not.
- D4 covers three location labels, one settings row, one tool description and the sidebar. This brief goes further at M1: inspector rows, badge, menus, picker default and all three tools.
- D7 builds a 'Compute SHA-256' action (size M). This brief stops the hashing, deletes the row at M1 and does not build the action: no core job needs a hash. The owner can keep D7.
- D14 removes unread settings fields one by one. This brief deletes the whole Files contributor, because both of its fields are unread.
- D puts live update of an open screen out of scope, and D6 uses Refresh for Tasks. This brief tries one existing typed call to the screen first and falls back to D6's pattern if its spec fails.
- C-A3b's default screen tool list is Settings and Calculator. This brief asks for Files to be added after M2. C owns that list.
- DESIGN.md:221 and :254 give three fixed tools and keep typed tools for high-value actions. Six Files tools stay inside the limit of twelve only through tool search (C-A3a).
- B13 says the Files picker is not changed. This brief agrees for M1 and M2, and moves only the picker's system-dialog button to B13 later.
- DESIGN.md:59 makes a redesign of every screen a non-goal. This brief asks for the Files frames to be redrawn at M2, because the current frame draws the rows being deleted.
- Critic file says 'Files owns pictures' and 'Files deletes files_open_in_studio'. Both are applied: list only now, grid later; the tool goes at M1.
- Critic naming rule asked for files_rename in place of files_update. This brief has neither: rename is part of files_move, to stay within six tools.

**Shared work no step covers yet**

- Prove the nudge: a backend grain asking an open owner-surface screen to re-list through IScreen.Request (IScreen.cs:26-27). Whether a call that starts in a tool turn passes the caller check is not known.
- Owner decision and an os change: the default folder access. Today it is the whole disk (HostAccessNeuron.cs:28). The write tools should not ship on that default.
- File row control: an open command for double-click and Enter, and arrow-key movement. FileEntryRow has select, action and menu only (Display.cs:316-330). No B step covers it.
- Open an app at an item by id, not by host path. WindowOpenRequested carries DocumentPath only (WindowSignals.cs:5-8); window_open checks File.Exists (CapabilityRoutingContextProvider.cs:414).
- Times in the person's own time zone. No control formats a timestamp on the client; B1a and B7 cover shortcut and device names only.
- One rule for confirming a person's own delete click in every app. ContentDialog exists (Overlays.cs:30); no step sets the pattern.
- ArtCraft's three kernel file tools overlap Files (os/IntoChat.Kernel/Mcp/Tools/ArtCraftMcpTools.cs:28-30). Critic ruling: they go. No step in A to F deletes them.
- Two orphan contracts outside the package, no implementer found: ILocalDisk (os/IntoChat.Kernel/Contracts/Infrastructure/LocalDisk/ILocalDisk.cs:9-17) and sdk IFiles (sdk/IntoChat.Sdk.AI/Ino/IFiles.cs:21-37).
- A 'choose a folder' kind for B13's FileDialog, only if the owner makes chosen folders the default and 'Add folder…' is built.

## Size and risks

The package is 3,699 lines, 987 of them specs. M1 is small: deletions and about eight truth fixes, one to three days of agent work. M2 is the large part: contract verbs, local disk fixes, a rebuilt screen, six tools, four spec files and two Dart tests rewritten, one design page. It stays L only because system Trash, other locations, one id format and kernel registration are left for later, and the approval loop and screen tools come from workstream C. With those added it would be XL, as the checker said.

- Nothing was run. Every finding is read from code. The first M1 task is to confirm browse, open and the picker on a packaged Mac build.
- Default folder access is the whole disk with a four-name deny list (HostAccessNeuron.cs:28,65-67; HardDenyList.cs:5). With list and search tools the assistant can see every file name.
- files_read sends file text to whichever model answers. It asks every time, and C-A1 offers only Allow once and Deny, so reading ten files means ten cards.
- Local delete is permanent and recursive (LocalDiskStorage.cs:292-303). Until Trash exists, the confirm and the approval card must say so.
- Giving reads and writes one folder list widens writes to wherever reads reach. On today's default that is the whole disk.
- The kernel asks for a local-disk grain that was not found (KernelCapabilityConnections.cs:50). This comes from search, not from a running host.
- Local ids are full host paths (LocalDiskStorage.cs:512) while change signals carry relative paths (line 266). Tools return paths until the shared id work is done.
- When the kernel runs on another machine, Files shows that machine's folders, not the person's. B7 fixes the label, not the fact.
- The nudge to the open screen may be refused by the owner-surface check (FilesScreen.cs:130). Then M2 ships D6's pattern: re-list on window attach and on Refresh.
- FigCraft page 14 needs a redraw. The plan makes screen redesign a non-goal (DESIGN.md:59), and editing the design file needs owner decision 9.
- Grid removal crosses into sdk/IntoChat.Sdk.UI and ui/. Test sites: ViewValidationEmojiTofuFacts.cs:69, FilesPickerAndOpenIntentFacts.cs:139-142, FilesSteps.cs:222, files.feature:25-29, two Dart tests.
- Another session is editing this tree (data-studio, sqlite, postgres, clickhouse). Files work stays out of those packages.
- A file type can point at an app that is Hidden or missing (FileAssociationCatalog.cs:60-73). What Flutter shows for a refused open was not read.
- The picker's storage://workspace/ save address is resolved by ArtCraft's own code (ArtCraftWebEndpoints.cs:698-702). Whether that file then shows in Files was not verified.
- Two public types change: FileGridCard leaves the SDK and the Files contract gains verbs. The private cloud repository was not available to search for users.

## What the check changed

- One GoLive verdict became a state per milestone: Ready at M1 after deletions, Ready at M2 with the core jobs real. This matches D's table instead of 'ship reduced'.
- Removed invented kit parts: Page, Toolbar, VirtualList, Inspector, InlineStatus, Follow. None is in sdk/IntoChat.Sdk.UI/Controls. The sketch now uses DockPanel, Row, TreeView, FileEntryRow, PropertyGrid, StatusBar.
- FileEntryRow is kept. The first brief deleted it for a kit list row that does not exist. DataTable sorting and MenuAnchor do exist (DataViz.cs:7-15; Actions.cs:448-452); they were listed as gaps.
- Eight tools became six: files_list, files_search, files_read, files_create, files_move, files_delete. files_update is gone and files_write moved to Later.
- Approval wording follows the real plan: Allow once and Deny (C-A1). The gate with 'Allow for session / Always allow' has no caller and C-A1 deletes it.
- 'The storage layer is real' is narrowed to local disk. Workspace storage has no folders, rename or delete (CloudDriveStorage.cs:39-45,79-93) and no Workspace grain was found. M2 covers local folders only.
- No new IFiles contract: that name already exists in the sdk (sdk/IntoChat.Sdk.AI/Ino/IFiles.cs:21-22). The existing IFilesExplorer is extended instead.
- Live update no longer assumes Follow<StorageItemChanged>; no screen can follow a signal today. It uses the existing one-way IScreen.Request to the screen's own refresh handler, with a stated fallback.
- Dropped false 'real today' claims: memory and gallery do not listen for file changes in production (only specs call them), and streamed writes emit no signal (LocalDiskStorage.cs:450-463).
- Fixed unsafe deletions: LocalDiskStorage.GuessMediaType is in use (lines 248, 444); the bundle operations are checked by the app host (App.cs:117-122); grid, filters and FilesOpen moved to delete_with.
- Moved out of M2: system Trash, storage:// ids everywhere, kernel registration of local disk, 'Changed by Assistant', Add folder. Each needs shared or os work that no step covers.
- Refresh is kept. Changes made outside IntoChat raise no signal, so 'the list follows changes by itself' could not be true.
- 'Untitled.figcraft' is a placeholder and a path preview, not a default name. Save is disabled on a blank name (FilesViewBuilder.cs:172,179; FilesScreen.cs:330-333).
- Added findings the first brief missed: times print in UTC with no label; the picker's top-level save address points at a location Files does not list; write folders are empty unless configured.
- The hash: existing step D7 builds a Compute action. The brief now names that conflict and recommends deleting the row instead.
- Size stays L for the package slice. The checker's XL counted kit parts, Trash, os and id work, which are now out of M2 or owned by existing steps.
