# Gallery (removed as an app; its job becomes the Pictures view inside Files)

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Deleted |
| **State when the core jobs are real (M2)** | Deleted |
| **Size of this app's own work** | S |

## Verdict

Nobody could use Gallery today. Its screen shows four hardcoded files with mascot icons as thumbnails and invented "OCR" text (GalleryScreen.cs:72-114), and the only caller of its one real part, a grain that scans storage for media, is a spec (GallerySteps.cs:24). On a local install this fake screen is listed by default, because developer mode is on unless the topology is cloud (AppVisibilityPolicy.cs:15,40). Files already lists the same files and opens them in the right studio with the file loaded (FilesViewBuilder.cs:326-327,427), so Gallery has no job of its own. Delete it in the first honest build. Real thumbnails are a later Files feature, not a reason to keep this package.

## What it is for

Gallery was meant to let a person see their pictures and videos as thumbnails, look at one large, and open it in the right studio. That job belongs inside Files, so Gallery has no purpose as a separate app and is deleted.

**Closest known product:** Closest to the gallery view in macOS Finder or large icons in the Windows Pictures folder: a way of looking at files, not a photo library. Not Apple Photos: no albums, faces or edits. The AI part is small: a picture the assistant makes in chat is an ordinary file the person can find in Files.

**The jobs it must do for real:**

1. See pictures and videos as real thumbnails, including ones the assistant made in chat. Delivered later, inside Files. Not at M1 or M2.
2. Look at one picture large with plain facts: name, size, dimensions, date, folder. Delivered later, inside Files.
3. Open a picture in the right studio with the file loaded. Already real in Files today (FilesViewBuilder.cs:326-327,427). Gallery never did it.

**Why these states:** Every visible part of Gallery is fake and its one real grain has no production caller, so there is nothing to mark Ready or Preview. The existing plan hides it (D2) and cuts the bind (D15). Hiding keeps 788 lines, a spec that passes on an invented OCR string (GallerySteps.cs:104) and a kit control only Gallery uses, and it forces the same test edits as deleting, because two E2E tests assert that 'gallery' is listed and readable (KernelFullSystemDurabilityFacts.cs:15,51-58; McpScreenUserJourneysFacts.cs:91-92). Unlike Mesh or Spaces, no later step binds it. The cross-app ruling gives pictures to Files, list only through M2 and a thumbnail view later, so the package has no future and goes at M1.

## What is real and what is fake today

**Real**

- MediaGallery grain walks every folder of every storage location and keeps files with media extensions (MediaGallery.cs:36-60,106-141,149-171). Only the spec calls it (GallerySteps.cs:24,44).
- The grain updates its list when told a file changed (MediaGallery.cs:71-104). No production caller found; only GallerySteps.cs:57 calls it.
- Search box, filter chips and the lightbox open and close do change screen state (GalleryScreen.cs:225-242), but only over the four demo rows.
- 'Open in <studio>' does open a studio window (GalleryScreen.cs:211), but passes no file, so the studio opens empty.
- Files, not Gallery, does the real work: it browses folders, has a list and an icon grid, a detail pane, and opens a file in its studio with the path (FilesViewBuilder.cs:67-82,326-327).
- The assistant's generate_image shows the picture in chat from a kernel address and tries to save a PNG into 'Generated Images' (DigitalBrainToolFunctions.cs:273,280,329-350).
- The kernel already serves picture bytes over HTTP on two routes (GeneratedMediaEndpoints.cs:15; ArtCraftWebEndpoints.cs:597), whole files only, the second up to 32 MB (line 629).
- Flutter can already draw a picture from an address with sign-in headers, in the chat image card (ic_image_gallery_card.dart:52-53,99-103). The gallery grid cannot.

**Fake or untrue**

- The four items on screen are hardcoded (GalleryScreen.cs:72-114) and shown whenever saved state is empty (GalleryScreen.cs:134). The screen never reads the grain.
- Thumbnails are mascot and app icons (GalleryScreen.cs:78,88,98,108). The grid control draws bundled assets only; anything else becomes a generic icon (ic_media_grid.dart:55-62).
- 'OCR' text, mesh counts and 'Whisper Transcript Indexed' are typed into the source (GalleryScreen.cs:82,92,102,112). No OCR or vision index found in the repo.
- 'Smart Search' is a substring match over those rows (GalleryScreen.cs:138-142), and every keystroke counts as a 'smart search' in telemetry (GalleryScreen.cs:165,228).
- 'Google Drive' and 'IntoChat Cloud' are labels on demo rows (GalleryScreen.cs:90,100), not connected locations.
- Add Tag edits a screen-local copy and leaves a green 'Added AI tag' pill that never clears (GalleryScreen.cs:178-181,257-263). No contract verb, no grain field.
- Settings row 'Max Indexed Media Items' (GalleryScreen.cs:275): the option exists (GallerySoftware.cs:19) but the scan never reads it (MediaGallery.cs:36-60).
- The spec locks the fake in: it opens the demo id 'asset-hero-psd' and expects 'OCR: IntoChat OS v1.6 Launch Keyframe' (GallerySteps.cs:94,104).
- Screen filter ids (photos, video, 3d, vector; GalleryScreen.cs:170-173) do not match the grain's categories such as 'Images & Design' (MediaGallery.cs:155-163).
- Three names for one app: 'Smart Gallery' (GalleryScreen.cs:67), 'Gallery' (GallerySoftware.cs:36), 'IntoChat Media Gallery' (package.manifest.json:7). Versions 1.0.0 and 1.6.0.
- The manifest says isolation SandboxScript; the code says HostTrusted (package.manifest.json:9; GallerySoftware.cs:40). software.json is a byte-identical copy of the manifest.
- The grain builds a file address from location plus file name only (MediaGallery.cs:131-135), so two files with one name in different folders overwrite each other in the index.
- Gallery and Tasks both claim Dock slot 8 (GalleryScreen.cs:67; TasksScreen.cs:97).

## Design frame against the real screen

- How read: design from the committed design/IntoChat.figcraft (document.json inside the zip, read in memory, nothing extracted). Code from source. The running app was not looked at.
- Frame 'Window/Smart Gallery' (node 12163) is 960x680 with a Windows-style title bar (12164). Code: a Studio window, 1240x780 by default (GalleryScreen.cs:67; window_spec.dart:50-56).
- Frame: no heading in the content. Code: heading 'Smart Gallery' plus a 13-word technical subtitle (GalleryScreen.cs:156).
- Frame search text: 'Smart Search: "sunset architecture botanical"...' (12176). Code: 'Search by scene, OCR text, AI tag, or studio...' (GalleryScreen.cs:164). Neither search exists.
- Frame: 4 pills: All Media, Photos, Vector Art, Favorites (12177-12184). Code: 5 chips: All, Photos & PSD, Video & Audio, 3D & CAD, Vector & UI (GalleryScreen.cs:169-173).
- Frame: 6 tiles of 292x260, each a 268x196 picture and a title (12185-12196, 12272-12277). Code: a 76 px box with a bundled icon, then title and subtitle (ic_media_grid.dart:48-76).
- Frame lightbox (12170) is 540x420: a 468x280 picture, one line with 'AI Tags', one Close button. Code: 560 wide, 48 px icon, 4 fact rows, tag field, 2 buttons (GalleryScreen.cs:188-219).
- Frame art is six demo pictures (design/assets/icons/gallery/). No empty, loading or error frame for Gallery found on page 4757. The frame is a demo, not a spec.
- The design also shows a Gallery tile on the Command Center page (4037: nodes 32667, 32749, 32833, 32913) and a gallery icon on pages 2902 and 27506. They go with the app.
- figcraft.connect.json:495-499 maps a component 'Media/MediaGrid'. No node of that name found in the committed design file, so removing the row loses nothing.
- No frame exists for a pictures view in Files. One must be drawn (step B9a) before the later view is built.

## Target screen at M2

```text
M2: no Gallery window. Pictures are plain rows in Files (native title bar).
+------------------------------------------------------------------------+
| Workspace > Generated Images          [Search            ]  [Refresh]  |
+---------------+--------------------------------+-----------------------+
| Workspace     | Name                     Size  | fox-logo.png          |
|  Generated    | [i] fox-logo.png       1.0 MB  | Images, 1.0 MB        |
|   Images      | [i] sunset.png         2.1 MB  |                       |
| <host name>   | [v] demo.mp4            48 MB  | [Open in PhotoCraft]  |
|  Pictures     |                                | Location  Workspace   |
|               |                                | Changed   Today 14:02 |
+---------------+--------------------------------+-----------------------+
| 0 folders, 3 files                                                     |
+------------------------------------------------------------------------+
[i] [v] = file type icon. No thumbnail at M2, and no stand-in picture.

Later, same window, a 'Pictures' chip switches the middle pane to a grid:
  +--------+ +--------+ +--------+   real thumbnails served by the kernel;
  | image  | | image  | | video  |   columns follow the window width;
  +--------+ +--------+ +--------+   the right pane gets a large preview
  fox-logo   sunset     demo         above the same facts and Open button.
Empty: 'No pictures here yet' + one sentence.  Error: what failed + Retry.
```

- There is no Gallery screen at M1 or M2. The sketch shows where the job lives: the Files window, in list mode.
- It is built from controls Files already uses: DockPanel (top, centre, status bar), two SplitPanes, TreeView, BreadcrumbBar, TextBox search, FileEntryRow, PropertyGrid, StatusBar.
- No Page, Toolbar, Inspector or lazy list node is assumed: none exists in sdk/IntoChat.Sdk.UI and workstream B adds none (its Layout.Page helper was cut, B-ui-kit.md:87).
- The title bar is the native one; B keeps it the only title bar. The sketch draws no window buttons inside the content.
- The right pane is the existing Files detail pane, not a lightbox window. Which fact rows it keeps is decided by D4, D7 and the Files brief.
- The location tree names the computer by its name, resolved on the client (step B7), not 'Local · Pictures' (GalleryScreen.cs:80).
- Later grid: FileGridCard in Layout.Grid with B4's MinItemWidth. A tile is one picture and a file name. A file with no thumbnail shows its type icon, never a stand-in picture.
- An assistant-made picture shows in an open Files window after Refresh (FilesScreen.cs:505) or at next open. That is the plan's pattern for bound screens; no push exists.

## Changes a person will notice

- After M1 nothing called Gallery appears in the tray, the Command Center or the app list. No dead tile and no 'Could not load gallery' window.
- A saved pin or tab that pointed at Gallery or the old 'uikit' id quietly disappears. It must not reopen as an empty window.
- Asked to 'open Gallery', the assistant says there is no Gallery app and that pictures are in Files. It does not open a blank window.
- In Files a picture row opens in PhotoCraft with the file loaded. Gallery's own button opened the studio empty (GalleryScreen.cs:211).
- Later view: one click selects and shows the preview in the detail pane; Enter or double click opens the studio. No modal, no second 'smart' search box.
- Later view, empty: 'No pictures here yet' and one sentence. No demo pictures as filler (GalleryScreen.cs:134).
- Later view, error: say which location failed and offer Retry. Today a missing storage service silently returns the old list (MediaGallery.cs:39-43).
- No always-green status pill (GalleryScreen.cs:178-181), no badges on tiles, no 'AI' labels. Status appears only when something is wrong.
- Later view controls get readable keys, for example 'files.filter.pictures', so the assistant's screen tools can name them. Not 'btn:add-gallery-tag' (GalleryScreen.cs:208).

**Wording**

- 'Smart Gallery' (GalleryScreen.cs:67,156,222), 'Gallery' (GallerySoftware.cs:36), 'IntoChat Media Gallery' (package.manifest.json:7) -> removed with the app.
- 'Multi-mount media library with OCR/AI Smart Search and 1-click ArtCraft Studio launch.' (GalleryScreen.cs:156) -> removed. No subtitle replaces it.
- 'Search by scene, OCR text, AI tag, or studio...' (GalleryScreen.cs:164) -> removed. Files keeps its one search field.
- 'Smart Gallery & OCR' and 'Max Indexed Media Items' in Settings (GalleryScreen.cs:271,275) -> removed.
- 'Gallery Lightbox · {file}', 'StorageUri', 'OCR / Vision', 'AI Tags', 'Add AI Tag' (GalleryScreen.cs:200-207,216) -> removed.
- 'Open in photocraft', a raw id (GalleryScreen.cs:211) -> gone. Files already says 'Open in PhotoCraft' (FilesViewBuilder.cs:427).
- Eval prompt 'Open Gallery to browse my exported renders.' (golden_50_eval_cases.json:7) -> 'Open Files to browse my exported renders.' with answer 'Files'.
- Assistant, when asked for Gallery -> 'There is no Gallery app. Your pictures are in Files.'
- 'Photos & PSD', 'Video & Audio', '3D & CAD', 'Vector & UI' (GalleryScreen.cs:170-173) -> later, one Files chip: 'Pictures'.
- generate_image description 'store it in IntoChat storage' (DigitalBrainToolFunctions.cs:297) -> 'saves a copy to Generated Images when it can'. Owned by the Assistant package.

## How an agent uses it

**Today**

- No gallery tools exist. The package registers a settings contributor only, no tool contributor (GallerySoftware.cs:47-55).
- The in-app assistant can only open the window with window_open; eval case tc_06 expects exactly that (golden_50_eval_cases.json:7). It opens the fake screen.
- An outside agent on the MCP endpoint can read the screen (McpScreenUserJourneysFacts.cs:91-92 asserts screen_read works) but sees only the four demo rows.
- An outside agent can call the gallery.media contract (IMediaGallery.cs:23-28). Scan walks every folder of every location with no cap, and its result never reaches the screen.
- The screen bundle declares one operation, 'open' (GalleryScreen.cs:125-128).
- The assistant makes pictures with generate_image; the result carries the chat address and a storage path (DigitalBrainToolFunctions.cs:282-291). Gallery never shows them.
- files_search does not replace it yet: it reads only the top level of each location, so a picture inside a folder is not found (FilesToolContributor.cs:94-96; FilesCatalogBuilder.cs:217).

**Target tools**

- No gallery_* tool at any milestone. Gallery is deleted and has no core job of its own, so it gets no typed tools.
- window_open({appId:'gallery'}) -> 'not available', nothing opens. Needs step D1a widened from Hidden ids to ids that have no screen. No approval.
- window_open({appId, documentPath}) -> opens a picture in its studio. Exists today (CapabilityRoutingContextProvider.cs:370-432). No approval; only when the person asked to open it.
- screen_read({app:'files'}) and screen_act({app:'files', key, value?}) from C-A3b and C-A3c, once Files is on the screen tool list after D7. Every screen_act asks first.
- generate_image({prompt}) -> {kind:'generated_image', uri, storagePath, width, height}. Exists today; owned by the Assistant (workstream C). Not a gallery tool.
- Later, owned by the Files brief: files_search({query, location?, cursor?, limit?}) -> {kind:'files.list', items:[files.item]} and files_read({id}) -> files.item. Reads do not ask.

**Example**

After M1. Person: "Open Gallery."
1. window_open({"appId":"gallery"}) -> "not available" (no window opens, no signal is sent)
Assistant\: "There is no Gallery app. Your pictures are in Files. Shall I open Files?"
Person: "Make a fox logo and open it so I can edit it."
2. generate_image({"prompt":"fox logo"}) -> {kind:'generated_image', uri:'/brains/<id>/ai/media/cas/<cid>', storagePath:'storage://workspace/Generated Images/<stamp>-fox-logo.png', width:1024, height:1024}
3. window_open({"appId":"photocraft","documentPath":"storage://workspace/Generated Images/<stamp>-fox-logo.png"}) -> PhotoCraft window opens
Assistant\: "Here is the logo. I opened it in PhotoCraft." No approval is asked: nothing is deleted, overwritten or sent away. If storagePath comes back empty the assistant must say the picture was not saved and skip step 3. Steps 2 and 3 use tools that exist today; that PhotoCraft loads a storage:// path was not checked on a running build.

## Speed and load

- M1, by deleting: the scan that walks every folder of every location in one grain call (MediaGallery.cs:47-55,106-141) is gone. Any outside agent could start it, with no cap.
- M1, by deleting: no more storage write and telemetry count on every search keystroke (GalleryScreen.cs:165,228-229).
- M1, by deleting: no more re-sort and re-save of the whole index on each file change (MediaGallery.cs:97-103).
- Later, in Files: never put picture bytes in a view. A tile carries an address only. The one view size cap in code is 2 MB (ScreenViewCodec.cs:16).
- Later: serve small cached thumbnails. The file routes today return whole files, up to 32 MB a request (ArtCraftWebEndpoints.cs:629).
- Later: decode each thumbnail at tile size on the client. No cacheWidth use found in ui/lib today, so full-size bitmaps would stay in memory.
- Later: list one folder page at a time (BrowseAsync takes a page query, IFilesExplorer.cs:53) and load thumbnails only for tiles in view. No lazy list or grid exists in ui/lib.

## Work

**For M1**

1. Delete software/intochat/gallery (9 tracked files, 788 lines) with its entries in IntoChat.slnx:68-70 and os/IntoChat.Kernel/IntoChat.Kernel.csproj:113, in one change.
2. Same change: delete the MediaGrid control on both sides of the wire (see delete_with). Gallery is its only product user, and the rule is no unreferenced controls.
3. Same change: UiKitV5NodeRoundTripFacts.cs:18,59,83,92,104 goes from 56 to 55 nodes; remove the mediaGrid node at ic_view_host_v5_all_56_nodes_test.dart:174-181 and rename that file.
4. E2E: remove 'gallery' from KernelFullSystemDurabilityFacts.cs:15 and rename All18AppScreens (line 10); remove the gallery read at McpScreenUserJourneysFacts.cs:91-92.
5. Eval: replace case tc_06 at golden_50_eval_cases.json:7 with 'Open Files to browse my exported renders.' expecting appId 'files'. Keep the id; the fixture must hold 50 cases.
6. Routing words: remove 'gallery' from the window slot at MatryoshkaSemanticProjection.cs:16. Do not add 'files' there; it is already in the next slot (line 17).
7. AppVisibilityPolicy.cs:15: remove 'gallery' and 'uikit' from the developer list (step D1 already plans this). No widget gallery screen is left in code.
8. AppAliases.cs:16-17: keep both rows and mark 'uikit' Retired too, so an old installed entry stays hidden (InstalledAppCatalog.cs:113). Do not delete the rows yet.
9. Opening must fail politely: window_open, the open-window stream and saved pins or tabs must refuse 'gallery', 'app.gallery' and 'uikit'. Needs D1a and D2a widened (see new shared work).
10. Small leftovers: IntoChatTelemetry.cs:126 counter; ic_asset_resolver.dart:108; gallery.svg and gallery.png under ui/assets/icons; slice10_apps_v5_test.dart:24,101-125; GEMINI.md:18.
11. Stale strings: rename the unused web root 'apps/gallery/view' (WebShellHost.cs:71,113), fix the comment at BrowserDriver.cs:98-99, swap two made-up tool names at SemanticToolBeltSteps.cs:62-63.
12. Leave alone: GalleryEntry (IAppStore.cs:8) is the app store list type, ImageGalleryCard is the chat image card, and 'gallery' in GuestSurfaceFacts.cs:90 is only a sample string.
13. Plan lines that fall away: Gallery in D2 (Hidden), in D3 (its software.json), in D14 (MaxIndexedItems), in B1 (fixture) and in B8 (Dock value). Tasks keeps Dock 8 alone.
14. Add one line to the Files spec: a .png row shows the action 'Open in PhotoCraft'. It proves the one working picture job survives the delete.

**For M2**

1. No Gallery work in M2. The package is gone and no fake stands in for it.
2. Pictures at M2 are ordinary rows in Files: a type icon, name, size and 'Open in PhotoCraft' (FileAssociationCatalog.cs:66; FilesViewBuilder.cs:427). This is honest and plain.
3. Files itself is made truthful by the existing steps D4 (only real locations, untrue rows removed) and D7 (hash on request). This brief adds nothing to them.
4. The Files grid toggle (FilesViewBuilder.cs:240-242,363-391) draws icons only, two fixed columns. Whether it stays until thumbnails exist is the Files brief's call, not this one's.
5. Files view state (open folder, selection, filter) is saved through grain state (A6). Nothing of Gallery's needs saving or moving.

**Later**

- Pictures view in Files, owned by the Files brief: a 'Pictures' type chip beside the ones in FilesCatalogBuilder.cs:354-365, using catalog categories Images and Video.
- Kernel-served thumbnails: a small cached picture per file, any location, same sign-in rule as the existing file route (ArtCraftWebEndpoints.cs:597-631), with its own access test.
- A grid tile that draws a picture from an address. FileGridCard takes a bundled icon only (Display.cs:332-342). Reuse the chat card's loader (ic_image_gallery_card.dart:52-53,99-103).
- Grid columns that follow the window width, through the optional MinItemWidth that step B4 adds to Grid. Today the Files grid is fixed at two columns (FilesViewBuilder.cs:391).
- A large preview at the top of the Files detail pane, above the facts and the Open button. No lightbox window.
- Search inside folders with paging. Today search reads only the top level of each location, 48 items each, 120 in all (FilesCatalogBuilder.cs:41,217,293).
- Say truthfully where a chat-made picture went. Today the save can fall back to another location or fail silently (DigitalBrainToolFunctions.cs:317-319,352-356).
- Open Files on a given item. window_open takes appId and documentPath only (WindowSignals.cs:5-8). The cross-app ruling gives 'open at an item' to window_open, built once.
- More file types only when a studio really opens them. Gallery mapped .png to 'artcraft/pixelcraft' (MediaGallery.cs:156); no studio of that name exists in the repo.
- Video poster frames and previews for PSD, SVG and 3D files: no decoder found in the repo. Until one exists those files show their type icon.
- A Files pictures frame drawn in the design file, through step B9a, before the view is built.

## What gets deleted

**Safe to delete in M1**

- software/intochat/gallery/ (9 tracked files, 788 lines). Only outside references: IntoChat.slnx:68-70 and IntoChat.Kernel.csproj:113, removed in the same change.
- Inside it: GalleryScreen.cs, MediaGallery.cs, IMediaGallery.cs, GallerySoftware.cs (GalleryOptions, validator). No user of these types found in software/, sdk/, os/, tests/ or ui/.
- Specs/gallery.feature and Specs/GallerySteps.cs are deleted with it. They test only the unused grain and the invented OCR string (GallerySteps.cs:104).
- software.json and package.manifest.json in the package: byte-identical, and both contradict the code on isolation. Nothing reads them (step D3 already deletes the first).
- IntoChatTelemetry.cs:126 GallerySmartSearches. Only users: GalleryScreen.cs:228 and GallerySteps.cs:79-105, both deleted above.
- ui/test/slice10_apps_v5_test.dart:101-125, the hand-written gallery fixture, and the word 'Gallery' in the test title at line 24.
- ui/lib/theme/ic_asset_resolver.dart:108 'gallery', ui/assets/icons/svg/gallery.svg and ui/assets/icons/apps/gallery.png. Used only for a tile whose id is gallery.
- ui/lib/theme/ic_icon.dart:221: the 'gallery' alias of the images icon. No caller passes that name in software/, sdk/, os/ or ui/. Keep 'images'.
- 'gallery' in MatryoshkaSemanticProjection.cs:16, and the mention of gallery as a package in GEMINI.md:18.
- The unread web root string 'apps/gallery/view' (WebShellHost.cs:71,113): no Dart code reads INTOCHATOS_ROOT. Rename it; keep the build stamp logic.

**Delete only together with its replacement**

- MediaGrid and MediaGridItem (Media.cs:5,27-39; Node.cs:56): only together with the Dart side and both tests below. The wire check compares node kinds on both sides.
- Dart side of MediaGrid, same commit: ic_media_grid.dart, controls.dart:71, ui_models.dart:30, data_nodes.dart:115, layout_node_parser.dart:240-254, layout_view_host.dart:256.
- UiKitV5NodeRoundTripFacts.cs:83 MediaGrid case: only with the counts at lines 59, 92 and 104 changed to 55 and the test name at line 18 renamed.
- ic_view_host_v5_all_56_nodes_test.dart:174-181 mediaGrid node: with the Dart parser entry, and rename the file so it no longer says 56.
- design/figcraft.connect.json:495-499 'Media/MediaGrid' row: with ic_media_grid.dart. No test reads this file and the design file has no such component.
- KernelFullSystemDurabilityFacts.cs:15 and McpScreenUserJourneysFacts.cs:91-92: with step D2's same edit for 'spaces' and 'mesh', so the shared list is edited once.
- golden_50_eval_cases.json:7 (tc_06): replace, never delete. DefaultModelAdmissionEvalFacts.cs:32-33 needs 50 cases with 50 distinct ids.
- AppAliases.cs:16-17 ('widgetbook', 'uikit'): delete only with a test showing no installed entry, pin or tab can carry those ids. Until then keep both, marked Retired.
- AppVisibilityPolicy.cs:15 'gallery' and 'uikit': with step D1, which already plans it.
- Design frames 12163 and 12170 (page 4757), the Gallery tiles on page 4037, the gallery icons on pages 2902 and 27506, and design/assets/icons/gallery/: with step B9a.
- Gallery lines in the plan's steps D2, D3, D14, B1 and B8: drop them when this delete is accepted, so no step edits a package that no longer exists.

## Done when

1. 'git ls-files software/intochat/gallery' prints nothing. IntoChat.slnx and IntoChat.Kernel.csproj name no Gallery project. Release build, architecture tests and the AOT kernel publish pass.
2. Step D2's list test passes with no tile whose id is gallery, and KernelFullSystemDurabilityFacts passes with 'gallery' gone from its list.
3. git grep for 'app.gallery', 'IMediaGallery', 'MediaGrid', 'mediaGrid', 'GallerySmartSearches', 'Smart Gallery', 'apps/gallery/view' finds nothing outside docs/ and the design file.
4. UiKitV5NodeRoundTripFacts asserts 55 nodes and 55 kinds and passes. 'dart run tool/generate_wire.dart --verify', flutter analyze and flutter test pass.
5. An assistant spec calls window_open with 'gallery', 'app.gallery' and 'uikit'. Each answers 'not available' and publishes no open signal. With 'files' one signal is published.
6. A projection test with saved pins and tabs for 'gallery' and 'uikit' returns neither (same test shape as step D2a's for 'spaces' and 'mesh').
7. The eval fixture still has 50 cases with 50 distinct ids, and tc_06 expects window_open with appId 'files'.
8. A Files spec shows a .png row whose action reads 'Open in PhotoCraft' and whose open intent carries the file's path.

## Depends on

**Steps of the existing plan**

- D1: the readiness property and the one tile filter. It also removes 'gallery' and 'uikit' from the developer list, which ends the id collision.
- D1a: every opener refuses a screen that must not open. Gallery needs the same refusal for an id that no longer exists.
- D2: the M1 pass that sets every package's state. Its list test ('Gallery is absent') is the proof for this brief too; only the means changes from Hidden to Deleted.
- D2a: saved pins and restored tabs that point at a removed screen are left out of the shell.
- D3: deletes the 16 software.json files and adds the manifest test. Gallery's two manifest files go with the package.
- D4 and D7: make Files truthful and stop hashing on every click. Files is where picture rows live at M2.
- B1: a screen that D deletes leaves the fixture list in the same pull request. Gallery is on that first list of nine.
- B4: the grid floor and MinItemWidth. Needed only later, for the pictures grid in Files.
- B7: device names resolved on the client. Needed for the location tree in Files, not for the delete.
- B9a: editing the design file. Needed to retire the Gallery frames and tiles, and later to draw a Files pictures frame.
- C-A3b and C-A3c: the assistant's screen read and screen act. Files joins their list only after D binds it; that is how an agent reaches pictures before typed tools exist.
- C-A1 and C-A2: the approval loop. Not needed for the delete; needed later before any tool may delete or overwrite a picture.
- A6: saved grain state. Gallery has nothing to keep. The later Files view state is saved through grain state (A6).

**Where the existing plan already covers this app, and where this brief differs**

- D2 (D-honest-apps.md:90,246) sets Gallery to Hidden. This brief goes further: Deleted at M1. D2's done-when (Gallery absent from the list) is met either way.
- D15 and owner decision D-l offer 'keep hidden' or 'commission a bind'. This brief gives a third answer: delete the app; thumbnails become a later Files feature.
- D15 says the bind needs 'a way for the kernel to serve thumbnails'. Part exists: two routes already serve picture bytes. Missing: resizing, and a grid tile that draws from an address.
- D3 (software.json), D14 (MaxIndexedItems row), B1 (fixture) and B8 (Dock value) each carry a Gallery line. All four fall away with the delete.
- D1 already removes 'gallery' and 'uikit' from AppVisibilityPolicy.cs:15. Agreed; this brief adds that the alias rows in AppAliases.cs:16-17 stay, marked Retired.
- Gap in D2: its file list omits the two E2E tests that require 'gallery', 'spaces' and 'mesh' to be listed and readable. Hiding breaks them just as deleting does.
- Gap in D1a and D2a: both handle Hidden ids only. window_open publishes an open request for any id it is given (CapabilityRoutingContextProvider.cs:426).
- DESIGN.md:58 lists 'rebuilding Gallery into a full product' as a non-goal, and section 9 cut 3 drops its bind. This brief agrees with both.
- D's rule 'live push is not designed; bound screens reload on attach and on Refresh' (D-honest-apps.md:863) is kept for the later pictures view. No new live-update design here.
- Cross-app ruling applied: Files owns pictures, list only through M2, grid later; window_open is the one open tool; result names follow Files ('files.item', 'location').

**Shared work no step covers yet**

- Widen D1a: window_open and the open-window stream must answer 'not available' for an id with no screen, not only for a Hidden one. Small; same files as D1a.
- Widen D2a: leave out saved pins and tabs whose id has no screen (after alias lookup), not only Hidden ones (WorkspaceProjectionEndpoints.cs:244-249).
- Add to D2: edit KernelFullSystemDurabilityFacts.cs:10-16 and McpScreenUserJourneysFacts.cs:91-92 once, for Gallery, Spaces and Mesh together. One owner for that shared list.
- Later, no step covers it: a thumbnail route with an owning package and an access test. The existing file route lives in the ArtCraft package and serves the workspace only.
- Later, no step covers it: picture resizing that builds under Native AOT. No image library is in Directory.Packages.props. Or downscale on the client and say so.
- Later, no step covers it: a grid tile that draws a picture from an address, and a lazy list or grid in the Flutter kit. Workstream B adds neither.
- Later, no step covers it: push update of an open screen. The only live follow in code is Chat's hand-written observer (ChatScreen.cs:195-200,762-775). Refresh is the fallback.
- Later, owned by the Assistant package: generate_image must report when its save failed or went to another location (DigitalBrainToolFunctions.cs:317-319,352-356).

## Size and risks

The delete is S: 788 lines in 9 files, the MediaGrid control on both sides of the wire, two node-count tests, two E2E tests, one eval case and about a dozen one-line references. It can land before or with D2 and needs no other step first, except the widened refusal in D1a and D2a for a clean 'not available'. The pictures view in Files is L and is not counted here: it needs a thumbnail route, a resize library that is not in the repo, a new grid tile, a lazy grid and folder search. It is sized in the Files brief and scheduled after M2.

- The owner asked to polish 'all apps'; this brief removes one. It changes his pending decision D-l from 'keep hidden' to 'delete' and needs his yes.
- Until the later Files view exists, pictures are plain rows with type icons. That is honest but plain. A person who looks for 'Gallery' or 'Photos' finds nothing by that name.
- The wire changes on both sides. If the C# node goes and the Dart parser stays, or the reverse, generate_wire --verify fails. Both must be in one commit.
- Shared files are edited by several app removals at once (the E2E app list, AppVisibilityPolicy.cs, IntoChat.slnx, Kernel.csproj). Other sessions work in this tree. One owner, one change.
- The model was taught the word: an eval case and a routing word name Gallery. If the widened D1a refusal is missed, 'open gallery' opens a window that cannot load.
- If the alias rows are deleted too early, an old installed 'widgetbook' entry can reappear as a tile (InstalledAppCatalog.cs:113), and an old 'uikit' pin points at nothing.
- Existing installs with a database keep orphan state named 'gallery-screen-v5' and 'media-gallery', and any IntoChatOS:Software:intochat:gallery setting is ignored. Harmless; not cleaned.
- A picture made in chat may not be in Files at all: the save picks another location when there is no workspace, and a failure is swallowed (DigitalBrainToolFunctions.cs:317-319,352-356).
- The later view has no design frame, a cloud drive costs one download per thumbnail, and nothing in the repo makes previews for PSD, SVG, 3D or video.
- Nothing was built or run for this brief. All facts are from code and the committed design file. The running screen was not seen.

## What the check changed

- Verdict split in two, as the checker asked: delete Gallery at M1 (S); 'pictures in Files' is a later Files feature and no Gallery check depends on it.
- Dropped the claim that Files 'already' finds pictures. Confirmed: search reads the top level only (FilesCatalogBuilder.cs:217) and there are no list, read or delete tools.
- State set per milestone with the plan's own property: Deleted at M1 and M2. The first brief gave no milestones; the plan said Hidden. The reason for going further is stated.
- Removed every invented kit part: Page, Toolbar, Inspector, VirtualList, ContentState, Follow helper. None exists and workstream B adds none. Sketch redrawn from controls Files uses.
- Removed wrong facts: 'every file write emits a change signal' (4 emitters, none on generate_image), a 'Files write verb' (not in IFilesExplorer.cs:52-55), a '256 KB budget' (cap is 2 MB).
- Fixed 'hidden when developer mode is off': developer mode is on by default outside cloud (AppVisibilityPolicy.cs:40), so the fake screen shows on a local install today.
- Removed all six files_* tool designs and the files_delete approval check from this brief. They belong to the Files brief. Gallery gets no typed tools.
- Made the delete list safe: node counts 56 to 55, the Dart node test, two E2E tests, eval case replaced not removed, alias rows kept Retired, routing word removed not retargeted.
- Checker was wrong on WebShellHost: nothing reads INTOCHATOS_ROOT in ui/lib, so 'apps/gallery/view' is a stale string, not a dependency. It is renamed, not a blocker.
- Checker was wrong on the design map: the committed design file has no 'Media/MediaGrid' component, so removing that row does not put code and design out of step.
- Found what the first brief missed: the kernel already serves picture bytes on two routes and Flutter already draws a picture from an address. Thumbnails are less new work than D15 says.
- done_when rewritten as checks a test can run. Dropped '1,000 pictures without stalls', 'within 1 second', 'under 256 KB' and the mp4 thumbnail promise.
- Size corrected from M to S for the delete. The L-sized pictures view is carried by the Files brief. No storage engine is assumed; saved state is 'through grain state (A6)'.
