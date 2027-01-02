# Markdraw

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Nobody can use Markdraw today. The window shows a seeded three-box demo as chips and a 120-pixel thumbnail; you cannot select, rename or remove a box, the five tool tabs only store a word, and Export only prints a sentence (MarkdrawScreen.cs:66-77,119-129,245-247). The assistant's one tool returns the same three boxes whatever is asked and saves nothing (MarkdrawToolContributor.cs:40-59). A working storage grain sits underneath, but neither the screen nor the tool calls it. Hide it in the first honest build and delete the fakes; bring it back at M2 as a small diagram app the assistant draws into, or keep it hidden if M2 has no room.

## What it is for

Markdraw keeps boxes-and-arrows diagrams that the assistant draws from a sentence and a person corrects, for people who need to explain a system or a process.

**Closest known product:** Closest to Mermaid: a diagram is a list of boxes and links, and the layout is automatic. The AI-native part: the assistant writes and edits the same saved diagram through tools, so there is no syntax to learn. Drawing by hand is not this app; the cross-app ruling gives that to VectorCraft.

**The jobs it must do for real:**

1. Get a diagram from a sentence: ask the assistant, it creates the boxes and links, and the layout is automatic (markdraw_create).
2. Correct it: add, rename or remove a box or a link, in the window or by asking (markdraw_update, markdraw_part_delete).
3. Take it out: save the diagram as an SVG file on this computer, to paste into a document (markdraw_export).

**Why these states:** M1 Hidden: every control on the screen is fake, and the plan's own review says a Preview over seeded boxes is not honest (D-honest-apps.md, U11). Hidden uses steps D1 and D1a; the canned tool is deleted. M2 Ready: step D13 binds the screen and the tools to the grain, built to this brief. If M2 has no room (owner decision D-d; DESIGN.md section 9, third cut) it stays Hidden and the M2 list moves to Later unchanged. It is never Preview: the plan offers no half-state.

## What is real and what is fake today

**Real**

- One storage grain per diagram keeps boxes, links and a revision number in grain state (MarkdrawCanvas.cs:13-18,75-78).
- Removing a box also removes its links (MarkdrawCanvas.cs:61-69). A spec proves this and a reload of the grain (markdraw.feature:3-8).
- The grain has a stale-write check: a batch write with an old revision is rejected (MarkdrawCanvas.cs:125-138). Nothing calls it and no spec tests it.
- Grain export renders SVG and writes a file to a storage mount (MarkdrawCanvas.cs:168-189). It is tested only against a fake mount inside the spec file (MarkdrawSteps.cs:149-197).
- The SVG renderer escapes labels (MarkdrawSvgRenderer.cs:39,48,53). It draws every box as a rectangle and links as plain lines with no arrowheads (lines 24,47).
- Each grain write emits markdraw.changed, published only when a signal sink is registered (MarkdrawCanvas.cs:80-90,102). No spec checks it.
- The Flutter card can draw an SVG string (ic_markdraw_card.dart:53-55). Mesh uses the same card for its pairing QR (MeshDevicesScreen.cs:255).
- The package is loaded by the Kernel (IntoChat.Kernel.csproj:111) and the screen is marked as an owner surface (MarkdrawScreen.cs:60).

**Fake or untrue**

- The screen never calls the grain. Boxes and links live in screen state (MarkdrawScreen.cs:26-27,224-243). Only the spec uses the grain (MarkdrawSteps.cs:41-66).
- A demo diagram (IntoChat Kernel, Orleans Grains, DigitalBrain) is seeded on first open and whenever the list is empty (MarkdrawScreen.cs:66-77,95-102,106-107).
- The 'canvas' is a wrapped row of chips with a count line (ic_graph_canvas.dart:36-54) plus a 120-pixel thumbnail (ic_markdraw_card.dart:47). Positions are not drawn.
- The five tool tabs only store a word (MarkdrawScreen.cs:119-129,197-199).
- '+ Add Node' invents an id from the list length, uses one of 4 fixed spots and links the box to the previous one with the word 'calls' (MarkdrawScreen.cs:228-231).
- The 5th box you add lands exactly on the 1st one you added: x repeats every 4 and y is always 260 (MarkdrawScreen.cs:230).
- Export SVG only changes a status line; no file is written (MarkdrawScreen.cs:245-247).
- The 'Revision #N · Synced' pill is always shown and nothing is synced to anything (MarkdrawScreen.cs:135).
- The stale-write check on the screen compares with the screen's own counter (MarkdrawScreen.cs:216-222). Any sender of markdraw.ui.add-node can trigger it (lines 43-44).
- markdraw_compose ignores the request and returns three fixed boxes. It never touches the grain (MarkdrawToolContributor.cs:33-59).
- Chat has a 'markdraw' card branch (ChatScreen.cs:1409-1413) that nothing feeds: tool results become only image or link cards (TurnPipeline.cs:736-767).
- The Settings row 'Max Nodes Per Board' is read by nothing (MarkdrawSettingsContributor.cs:13; MarkdrawSoftware.cs:20).
- The manifest names a script and an alias that do not exist and says SandboxScript; the code says HostTrusted (package.manifest.json:9,14-21; MarkdrawSoftware.cs:41).
- Three version sources disagree: screen bundle and Marketplace say 1.6.0, the package says 1.0.0 (MarkdrawScreen.cs:86; MarketplaceStoreCatalog.cs:419; MarkdrawSoftware.cs:26).
- The Marketplace tile promises sync with chat cards, live chat previews and PNG export. None exists (MarketplaceStoreCatalog.cs:421,428-430).
- Files 'New > Markdraw Diagram (.markdraw)' only opens the window; no file is made (FilesViewBuilder.cs:230; FilesScreen.cs:720-732). No code reads or writes a .markdraw file.
- Gallery lists a seeded file 'system-topology.markdraw' (GalleryScreen.cs:104-113).
- Spec scenario 2 passes by testing the screen's fake counter and the fixed tool output (markdraw.feature:10-13; MarkdrawSteps.cs:79-139).

## Design frame against the real screen

- Design side: read from the committed file design/IntoChat.figcraft (document.json), frame 12197 'Window/Markdraw — Revision #42 · Synced', 760x680, page 4757. The live FigCraft tools were not used.
- Code side: read from MarkdrawScreen.Render (MarkdrawScreen.cs:104-186) and the two Flutter widgets. The app was not run.
- Frame: four boxes (User, Chat, DigitalBrain, Orleans Grains) placed on an open canvas. Code: a row of chips plus a 120-pixel thumbnail (ic_graph_canvas.dart:36-54; ic_markdraw_card.dart:47).
- Frame: a floating bar with five icon tools (hand, grid, text, link, sparkles). Code: five text tabs plus '+ Add Node' and 'Export SVG' buttons (MarkdrawScreen.cs:119-131).
- Frame: no side panel. Code: a 'Diagram Inspector' panel with a label field and a Board/Revision/Nodes/Edges grid (MarkdrawScreen.cs:148-168).
- Frame: no lines between the boxes, and no Add or Export control. The frame is not a full design of this app either.
- Both show 'Revision #42 · Synced' (frame title and pill; MarkdrawScreen.cs:135). The untrue text is in the design too and has to be removed there.
- Frame colours are fixed values (white boxes, one blue outline), not token-bound. Under B10 this screen has no design reference; the golden is the baseline.
- Frame not found for: a list of diagrams, an empty state, an error state, editing a box. This brief designs them.
- Frame has a Windows-style title bar. Workstream B keeps the native title bar.

## Target screen at M2

```text
Markdraw window. Native title bar. Page frame from B4, full width.
+------------------------------------------------------------------------+
| [New diagram]  Login flow            [Add box] [Export SVG] [More v]   |
+-----------------+--------------------------------+---------------------+
| [Search      ]  |                                | Boxes (5)           |
| Login flow   <  |  +---------+     +---------+   |  Visitor            |
|   5 boxes       |  | Visitor |---->| Sign in |   |  Sign in          < |
| Order pipeline  |  +---------+     +----+----+   |  Valid?             |
|   12 boxes      |                       v        |  Home               |
| Team map        |                   < Valid? >   |  Error              |
|   8 boxes       |                 yes /    \ no  |---------------------|
|                 |           +------+   +-------+ | Label [Sign in] Save|
|                 |           | Home |   | Error | | Shape (Box|Decision)|
|                 |           +------+   +-------+ | Links from this box |
|                 |                                |  to Valid?    [x]   |
|                 | Picture made by the server.    | [Add link to... v]  |
|                 | Fits the pane. Not clickable.  | [Remove box]        |
+-----------------+--------------------------------+---------------------+
No diagrams:   No diagrams yet / Make one here, or ask the assistant.
               [New diagram]
Empty diagram: This diagram has no boxes yet. [Add box]
Load error:    Could not load diagrams. Nothing was changed. [Try again]
```

- Root: a Column with MaxWidth 0, so the page frame gives the full width (B4). One toolbar row: CommandBar (Navigation.cs:51).
- Left: MasterDetail with its built-in search and ListItem rows for the diagrams (Layout.cs:140-148; Display.cs:60). The row subtitle is the box count.
- Middle: the picture. A server-made SVG in the existing MarkdrawCard node (Media.cs:11), at the full height of the pane. It is a picture, not a drawing surface.
- Right: the trailing side of a SplitPane (Layout.cs:120). A Boxes list of ListItem rows, then the editor for the selected box: InlineSave label, SegmentedControl, link rows, Select, Button.
- Selection is by the Boxes list. The server draws the selected box with an accent outline in the picture.
- One primary action: New diagram. Add box and Export SVG are plain buttons. More (DropDownButton) holds Rename, Delete diagram and Refresh.
- Delete diagram opens a ContentDialog (Overlays.cs:30) that names the diagram and its box count. Remove box and a link's [x] act at once.
- States use existing nodes: EmptyState (Display.cs:31) for no diagrams and for an empty diagram; Banner (Display.cs:152) with Try again for a load error; ProgressRing while loading.
- Gone: revision number, 'Synced' pill, Board/Revision grid, tool tabs. No AI button, model picker or cluster status: drawing by AI happens in Chat.
- Named controls for the screen tools: btn:markdraw-new, btn:markdraw-add-box, btn:markdraw-export, list:markdraw-diagrams, box:<id>, save:markdraw-label, btn:markdraw-remove-box.
- screen_read must get the diagram as text: each Boxes row carries the label and, as subtitle, where its links go ('to Valid?').
- Window role changes from Studio to Workspace (MarkdrawScreen.cs:61): it is a list-and-detail app. No fixed size.
- Picture lines and text use the SVG current colour, set by the card from theme tokens, so it follows WarmPaper and WarmInk. The exported file is dark on white.
- No kit part is assumed beyond B3 (row default), B4 (page frame) and B5 (one border per level).
- Nothing on this screen is person-only. Approval cards are answered in Chat by the person (C-A1); the screen tools cannot answer them.

## Changes a person will notice

- Show a real picture of the saved diagram. Today the person sees chips and a thumbnail of seeded data (MarkdrawScreen.cs:140-145).
- Let the person select a box and edit that box. Today the label field only names the next new box (MarkdrawScreen.cs:153-158,226).
- Let the person choose what links to what. Today every new box is linked to the previous one with the word 'calls' (MarkdrawScreen.cs:229-231).
- Lay boxes out automatically after each change, so boxes never overlap (today: MarkdrawScreen.cs:230).
- Keep several diagrams with a searchable list. Today there is one hard-coded board 'arch-v1' (MarkdrawScreen.cs:22).
- Remove the five tool tabs. A control that does nothing is worse than no control (MarkdrawScreen.cs:119-129).
- After Export, name the file and the folder it went to. Today the message names a revision (MarkdrawScreen.cs:247).
- The label saves on Enter and has a visible Save (InlineSave, as step C-S2 does in Settings). No save on every keystroke.
- If a save fails, keep the typed text and show the error by the field. Never show a box that was not saved.
- Remove nested frames: a framed split pane around a bordered card around a filled box (MarkdrawScreen.cs:180-183; ic_markdraw_card.dart:27-31,49-52).
- When the assistant changes the open diagram, the picture updates in place and the selection is kept. A diagram the assistant creates becomes the selected one.
- Keyboard: search is focused on open, Enter saves the label, Esc clears the box selection. Shortcut labels come from the client (B1a, B7).

**Wording**

- '+ Add Node' -> 'Add box' (MarkdrawScreen.cs:130)
- 'Node Label' -> 'Label'; placeholder 'Service or component name...' -> 'Name this box'; default text 'New Service' -> empty (MarkdrawScreen.cs:25,155,157)
- 'Diagram Inspector' -> 'Boxes' (MarkdrawScreen.cs:168)
- 'Revision #3 · Synced' -> removed (MarkdrawScreen.cs:135)
- 'Board: arch-v1 (Revision #3)' -> the diagram's title, for example 'Login flow' (MarkdrawScreen.cs:142)
- 'Rejected stale update (baseRevision 40 != Revision #42).' -> 'This diagram changed while you were editing. Your change was not saved.' with a 'Reload' button (MarkdrawScreen.cs:220)
- 'Committed Revision #4 (New Service).' -> removed; the new box in the picture is the feedback (MarkdrawScreen.cs:241)
- 'Exported SVG snapshot at Revision #3.' -> 'Saved Login flow.svg to <folder name>.' (MarkdrawScreen.cs:247)
- Tabs 'Select / Rectangle / Decision / Connector / Text' -> removed; shape is a choice 'Box / Decision' in the box editor (MarkdrawScreen.cs:123-127)
- 'Rev #42' badge on the card -> removed (ic_markdraw_card.dart:42)
- Card fallback 'Markdraw diagram' -> 'No picture yet' (ic_markdraw_card.dart:55)
- 'UI v5 Markdraw vector diagram canvas with monotonic Revision #N optimistic concurrency and SVG export.' -> 'Diagrams the assistant draws and you correct.' (MarkdrawScreen.cs:87)
- 'Persistent vector diagram canvas with cascading edge cleanup and SVG export to Storage.' -> 'Boxes-and-arrows diagrams, laid out automatically.' (MarkdrawSoftware.cs:38)
- 'Open Markdraw diagram canvas.' -> 'Open Markdraw.' (MarkdrawScreen.cs:90)
- 'Declarative IntoChat.UI diagramming studio built on IMarkdrawCanvas.' -> regenerated from the descriptor (package.manifest.json:8)
- Versions '1.6.0' and '1.0.0' -> one version, taken from the package (MarkdrawScreen.cs:86; MarkdrawSoftware.cs:26)

## How an agent uses it

**Today**

- The in-app Assistant has one typed tool, markdraw_compose, with no parameter schema (MarkdrawToolContributor.cs:15-18). It returns the same three boxes; 'title' only renames the middle one (lines 36-54).
- The tool never reads or writes the grain, so nothing it 'draws' is saved or shown in the window (MarkdrawToolContributor.cs:40-59).
- Its result has no 'kind' field, so Chat makes no card from it (TurnPipeline.cs:730-733). Chat's 'markdraw' card branch has no producer (ChatScreen.cs:1409-1413).
- The in-app Assistant cannot read or press app screens today (DESIGN.md section 2, Assistant row). Steps C-A3b and C-A3c add that.
- An outside agent on the MCP endpoint can press '+ Add Node' with screen_act (ScreenTools.cs:30-32). That edits the screen's private copy, not the grain (MarkdrawScreen.cs:213-243).
- The grain has real verbs: read, add box, link, remove box, export (IMarkdrawCanvas.cs:46-53,67). No product code calls them; only the spec does (MarkdrawSteps.cs:41-66).
- There is no list of diagrams, and no author or time is stored (MarkdrawCanvas.cs:14-18). An agent cannot find out which diagrams exist.

**Target tools**

- markdraw_list(query?, cursor?, limit?) -> {kind:'markdraw.list', items:[{id,title,boxCount,linkCount,updatedAt}], nextCursor}. 50 at most. Query matches titles and box labels. No approval.
- markdraw_read(id) -> {kind:'markdraw.diagram', id, title, revision, boxes:[{id,label,shape}], links:[{from,to,label}], updatedAt}. No approval.
- markdraw_create(title, boxes, links) -> the new diagram, shaped as markdraw_read. Layout is automatic, no coordinates. It becomes the selected diagram. No approval: nothing is overwritten.
- markdraw_update(id, title?, boxes?, links?, expectedRevision?) -> the diagram. Adds or changes boxes and links by id; never removes. 'conflict' on an old revision. No approval.
- markdraw_part_delete(id, boxIds?, links?) -> the diagram. Removes the named boxes, with their links, and the named links. Asks first; the card names each one. No undo.
- markdraw_export(id) -> {kind:'markdraw.export', id, fileName, location}. Writes a new SVG file on this computer; never overwrites, never a cloud folder. No approval.

**Example**

Person: "Draw how an order moves from checkout to delivery, then add a fraud check before payment."
1. markdraw_create({title:"Order flow", boxes:[checkout, payment, warehouse, delivery], links:[3 arrows]}) -> {kind:"markdraw.diagram", id:"d_7k2", revision:1, ...}. An open Markdraw window now shows Order flow.
2. markdraw_update({id:"d_7k2", boxes:[{id:"fraud", label:"Fraud check", shape:"decision"}], links:[checkout->fraud, fraud->payment], expectedRevision:1}) -> revision 2. No card; the picture updates.
3. markdraw_part_delete({id:"d_7k2", links:[checkout->payment]}) -> Chat shows an approval card: "Remove 1 link from Order flow: Checkout to Payment". The person presses Allow once; the link goes.
4. The reply says what was drawn. At M2 there is no picture in the chat; the person sees it in the Markdraw window.

## Speed and load

- Stop saving and re-rendering on every keystroke: the label box is LiveChange and its handler calls Show, which writes state (MarkdrawScreen.cs:158,202-203; Screen.cs:355-374).
- Render must not build the SVG. Today every Render builds it (MarkdrawScreen.cs:108-113). Build it once when a diagram is loaded or changed, and reuse it.
- Send the diagram once. Today it goes twice, as chips and as SVG text (MarkdrawScreen.cs:140-145). Send the SVG and the Boxes rows only.
- Compute the layout in the grain on write and store the positions. Reads and renders compute nothing.
- Enforce 200 boxes and 400 links per diagram in the grain. The limit of 500 in the options is never checked (MarkdrawSoftware.cs:19-20).
- SVG: look boxes up by id in a dictionary. Today each link scans the box list twice (MarkdrawSvgRenderer.cs:15-16).
- Keep one grain per diagram plus a small index, so saving one diagram never rewrites the others. List rows hold counts only, 50 per page.
- Add one test that measures a 200-box view against the 2 MiB view cap (ScreenViewCodec.cs:16).
- The grain's refresh request to the screen is one-way and skipped when no window is open, so an agent's write never waits on the screen (IScreen.cs:27-28; Screen.cs:209).
- Screen state holds ids and search text only, so each state write is small. Loaded diagram data stays in memory, not in screen state.

## Work

**For M1**

1. Set the screen to Hidden in step D2 (needs D1, D1a), not Preview as D2 plans. D2's tile test then expects Markdraw absent (D-honest-apps.md:248,263).
2. Delete the canned tool: MarkdrawToolContributor.cs, its registration (MarkdrawSoftware.cs:55), its payload record (MarkdrawScreen.cs:18,56) and the spec lines that call it (MarkdrawSteps.cs:131-136).
3. Remove the ways into a hidden app (D2a): Files 'New > Markdraw Diagram' (FilesViewBuilder.cs:230), the Marketplace tile (MarketplaceStoreCatalog.cs:415-432), the .markdraw type (FileAssociationCatalog.cs:72).
4. Delete the Settings row 'Max Nodes Per Board' (MarkdrawSettingsContributor.cs; MarkdrawSoftware.cs:56). Nothing reads it. Keep the MarkdrawOptions class: it is a type argument (MarkdrawSoftware.cs:27).
5. Replace spec scenario 2, which tests the screen's own counter, with a grain scenario: a write with an old revision is rejected (MarkdrawCanvas.cs:125-138). Then delete the seed-revision signal.
6. Delete SeedRevisionAsync from the contract and the grain (IMarkdrawCanvas.cs:61-65; MarkdrawCanvas.cs:151-166). No caller found.
7. Step D3: delete software.json and regenerate package.manifest.json from the descriptor. It names a missing script, an unknown alias and the wrong isolation (lines 9,14-21).
8. Tests that expect the app: take 'markdraw' out of the E2E list (KernelFullSystemDurabilityFacts.cs:13) in the same change as D2's other hidden apps; reword eval case jc_06 (golden_50_eval_cases.json:23).
9. Ask workstream C to delete Chat's 'markdraw' card branch (ChatScreen.cs:1409-1413). Nothing produces that card.
10. Leave alone at M1: the grain, the SVG renderer, the MarkdrawCard node (Mesh draws its QR with it, MeshDevicesScreen.cs:255) and GraphCanvas (Data Studio uses it).

**For M2**

1. Contracts/IMarkdrawCanvas.cs: add a title and a changed-time to a diagram, a verb to remove a link, and one batch update with an optional expected revision. Keep one grain per diagram.
2. New small index in the same package: one grain per brain that lists diagrams (id, title, counts, changed-time) with list, create and delete. Saved through grain state (A6).
3. Internal/MarkdrawCanvas.cs: enforce MaxNodesPerBoard (default 200) so the key is real; clear errors for missing ids (KeyNotFoundException today, lines 43,48); time from TimeProvider.
4. New Internal/MarkdrawLayout.cs: positions are computed on each write and stored. Rank boxes by link direction, handle loops, put unlinked boxes in a last row. Callers never send coordinates.
5. Internal/MarkdrawSvgRenderer.cs: size to content (fixed 1000x600, line 12), arrowheads, decision shape (Shape is ignored, line 47), wrapped labels, box lookup by id (lines 15-16).
6. Rewrite Internal/MarkdrawScreen.cs to the sketch. State keeps only selected diagram, selected box and search text. Every handler calls a contract verb, then reloads. Old stored state is ignored (D13).
7. Live change: after each save the grain sends the screen one refresh request (IScreen.Request, IScreen.cs:27-28); the screen reloads and shows. Skipped when no window is open (Screen.cs:209).
8. New Internal/MarkdrawToolContributor.cs: the six tools, each with a parameter schema, calling the same verbs as the screen. markdraw_part_delete is registered only after C-A2 has landed.
9. Export: write to the first mount on this computer, with ConflictPolicy.Rename (WritePlan.cs:25) in place of Overwrite (MarkdrawCanvas.cs:185). Show the real file name and folder.
10. ui/lib/controls/media/ic_markdraw_card.dart: fill the pane height (fixed 120, line 47), drop the 'Rev #' badge (line 42) and the inner filled box. Update the Mesh call and three tests.
11. Specs: tool changes data; open screen shows it; a click is seen by the tool; removal waits for the person; restart; export. Add a B1 fixture and B2 goldens in both themes.
12. Set the stage to Ready (D13). Ask C to add 'markdraw' to the Assistant's screen tool list (C-A3b, C-A3c). Fix descriptions and versions; regenerate the manifest (D3 test).

**Later**

- Move boxes by hand. This needs a real drawing control; none exists and no B step adds one.
- Click a box in the picture to select it. The SVG picture is not clickable; until a drawing control exists, selection is by the Boxes list.
- Choose where an export is saved, through the save-file control (B13). A cloud folder counts as sending data off the computer and asks first.
- A 'Changed by Assistant' line (updatedBy), once the shared who-acted rule exists.
- An 'Open in Markdraw' card in Chat, and a picture of the diagram in the reply, once a shared card from a tool result exists.
- Tell Memory that a diagram exists, through the helper the Memory brief owns.
- Undo for box and link removal.
- Whole-diagram delete as a typed tool. At M2 the person deletes on the screen; the agent can only press that button through screen_act, which always asks (C-A3c).
- PNG export and import from Mermaid text. Not built, and not promised anywhere once the Marketplace tile is gone.
- Update or retire FigCraft frame 12197 (B9a). It still shows the revision pill and five tools.

## What gets deleted

**Safe to delete in M1**

- Internal/MarkdrawToolContributor.cs and its registration (MarkdrawSoftware.cs:55). Only other user is the spec (MarkdrawSteps.cs:131-136), deleted with it. Searched software, sdk, os, tests, ui.
- MarkdrawComposeCardPayload (MarkdrawScreen.cs:18,56). Its only user is the tool above.
- Spec scenario 2 (markdraw.feature:10-13; MarkdrawSteps.cs:79-139; regenerate markdraw.feature.cs). It tests the screen's own counter and the fixed tool. A grain scenario replaces it.
- MarkdrawSeedRevision signal and handler (MarkdrawScreen.cs:46-47,205-211). The only caller is spec scenario 2 (MarkdrawSteps.cs:110), deleted with it.
- SeedRevisionAsync (IMarkdrawCanvas.cs:61-65; MarkdrawCanvas.cs:151-166). No caller in software, sdk, os, tests or ui.
- Internal/MarkdrawSettingsContributor.cs and its registration (MarkdrawSoftware.cs:56). No reader of the field; no test names it.
- software/intochat/markdraw/software.json. Identical to package.manifest.json; only the manifest name is read (SoftwareCatalog.cs:10). Step D3 deletes all 16.
- Files menu entry 'Markdraw Diagram (.markdraw)' (FilesViewBuilder.cs:230). No test names it; the Files spec checks only the button key (FilesPickerAndOpenIntentFacts.cs:101).
- The .markdraw file type (FileAssociationCatalog.cs:72). No code reads or writes such a file; tests check only .xlsx, .figcraft and unknown (UiKitV5NodeRoundTripFacts.cs:142-144).
- Marketplace static tile (MarketplaceStoreCatalog.cs:415-432). No test names it. It carries three untrue lines and opens a hidden app.
- Chat 'markdraw' card branch (ChatScreen.cs:1409-1413). No producer: the pipeline makes only image and link cards (TurnPipeline.cs:752,766). The file is C's; delete through C.

**Delete only together with its replacement**

- The rest of the fake screen body (MarkdrawScreen.cs:21-32,66-77,95-247: seeded boxes, tool tabs, add-node, fake export, state arrays): with the M2 screen rewrite. Render and every handler use them.
- Markdraw's use of GraphCanvas (MarkdrawScreen.cs:140-144): with the rewrite. Keep the node itself; Data Studio uses it (DataStudioScreen.cs:359).
- MarkdrawCard 'Rev #' badge and Revision field (Media.cs:14; ic_markdraw_card.dart:42): with the M2 card change, together with MeshDevicesScreen.cs:255 and the three tests that build the card.
- The three tests: UiKitV5NodeRoundTripFacts.cs:80, ic_view_host_v5_all_56_nodes_test.dart:148, productivity_v5_suite_test.dart:174-189. Update them; do not delete them.
- MarkdrawCard node: not deleted. Mesh draws its pairing QR with it (MeshDevicesScreen.cs:255) and the M2 screen draws the picture with it.
- UpsertNodeAsync and ConnectAsync (IMarkdrawCanvas.cs:49-51): only if the new batch update replaces them, and then with the spec steps that call them (MarkdrawSteps.cs:42-44).
- ApplyRevisionAsync and MarkdrawRevisionResult (IMarkdrawCanvas.cs:32-36,55-59): keep. No caller today, but D13 and markdraw_update use the stale-write check.
- MarkdrawRevisions counter (IntoChatTelemetry.cs:104): keep while the grain adds to it (MarkdrawCanvas.cs:103,112,121,147). The screen's own add (MarkdrawScreen.cs:233) goes with the rewrite.
- Fake storage inside the spec (MarkdrawSteps.cs:149-197): when export is tested against a real local mount.
- MaxNodesPerBoard option (MarkdrawSoftware.cs:17-21): not deleted. M2 enforces it in the grain, so the config key stays valid.
- Gallery's seeded 'system-topology.markdraw' row (GalleryScreen.cs:104-113): with the Gallery brief's own deletions. Gallery is Hidden by D2.
- App icon entries (ui/assets/icons/svg/markdraw.svg; ic_asset_resolver.dart:109; ic_icon.dart:238): keep. The M2 tile uses them.

## Done when

1. M1: IInstalledApps.List() on a default device has no Markdraw tile, and screen read, screen act and window_open for 'markdraw' answer 'not available' (D1a's tests).
2. M1: the Assistant's tool list has no name starting 'markdraw_'; git grep finds no markdraw_compose; Files 'New', Marketplace and Settings show no Markdraw entry.
3. M2 spec: markdraw_create with 3 boxes and 2 links, then markdraw_read returns exactly those. Every box has a stored position and no two boxes overlap.
4. M2 spec: with a view observer attached, markdraw_update adds a box and the observer receives one new view generation that contains the new label. No reopen.
5. M2 spec: the person adds a box 'Cache' on the screen and markdraw_read lists it. After a kernel restart every diagram, box, link and position is the same (A6).
6. M2 spec: markdraw_part_delete leaves the box in place until the owner answers Allow once. On Deny it stays and the reply says it was declined (C-A1, C-A2).
7. M2 spec: export writes a .svg to a real local mount and a second export makes a second file. The SVG text has a viewBox that covers all boxes, one arrow marker, one polygon per decision box.
8. M2: a new account opens to 'No diagrams yet' with no sample data. Goldens pass in WarmPaperLight and WarmInkDark at default and minimum size with zero Flutter errors (B2). The tile has no Preview marker.

## Depends on

**Steps of the existing plan**

- D1: the Stage property. Markdraw is Hidden at M1 and Ready at M2.
- D1a: a hidden screen is refused by every opener, window_open included.
- D2 and D2a: apply the stage and remove the openers. This brief asks D2 for Hidden, not Preview.
- D3: deletes software.json, regenerates the manifest, adds the manifest test.
- D4: fixes the screen description (MarkdrawScreen.cs:87) and adds the check that keeps untrue text out.
- D13: the bind step. This brief is its detailed scope; D13 sets the stage back to Ready.
- D14: owns settings rows that nothing reads. 'Max Nodes Per Board' is one.
- A6: saved data. Diagrams live in grain state and must survive a restart.
- B3, B4, B5: row default, page frame and width, one border per level. The new screen is laid out on these.
- B1, B2: the fixture and goldens that prove the new screen in both themes. B1a, B7: shortcut labels from the client.
- B11: the copy check for C# screens. Today's strings ('UI v5', 'Orleans Grains') would fail it.
- C-A1, C-A2: the approval loop, and the approval flag honoured on contributed tools. markdraw_part_delete needs both.
- C-A3a, C-A3b, C-A3c: search always on the belt; screen read and screen act. Markdraw joins the screen tool list after the bind.
- C-A3d: the belt measurement on the Spark model. Six more tools must be part of that run.
- B13 (Later only): the save-file control, for choosing where an export goes.
- B9a, B10: the design file. Frame 12197 is not token-bound, so the golden is this screen's baseline.
- F: no step needed. Markdraw has no cluster controls; drawing by AI goes through Chat.

**Where the existing plan already covers this app, and where this brief differs**

- D decision table (D-honest-apps.md:89): 'Preview from D2 until D13, then Ready'. This brief disagrees on M1: Hidden. A Preview over seeded boxes and a fake Export is not honest (same file, U11).
- D2's done-when lists 'Markdraw (Preview)' (D-honest-apps.md:263). It must read: Markdraw absent.
- D13 covers: bind the screen to the grain, real export, remove the tabs, replace the tool, taller card, grain stale-write spec, no boxes in screen state, Ready. This brief agrees with all of it.
- D13 says one default board per brain. This brief goes further: several diagrams with a list. The grain is already keyed per diagram (MarkdrawCanvas.cs:95).
- D13 says one replacement tool. This brief defines six typed tools for the three core jobs (decision 2).
- D13 expects the tool result to keep feeding an inline chat card. Nothing feeds that card today (TurnPipeline.cs:736-767). This brief drops the inline card at M2.
- D13 leaves IcGraphCanvas as a node list. Agreed: Markdraw stops using it and Data Studio stays its only user.
- D puts live update of an open screen out of scope (D-honest-apps.md:161,863). This brief goes further, using a call that already exists (IScreen.Request).
- D13 keeps a Refresh command on the bound screen. Kept here, in the More menu.
- Owner decision D-d and DESIGN.md section 9 (third cut) allow hiding Markdraw instead of binding. This brief follows that: Hidden if M2 has no room.
- D2's file list does not name the E2E app list (KernelFullSystemDurabilityFacts.cs:12-16), which holds spaces, gallery, mesh and markdraw. One change should edit it once.
- C-A3c names Tasks, Files and Memory as later members of the screen tool list. Markdraw is not named; this brief asks C to add it after D13.
- The cross-app ruling 'delete the Mesh screen so MarkdrawCard can go' conflicts with DESIGN.md 6.9 (Mesh is hidden until E7). This brief keeps MarkdrawCard.

**Shared work no step covers yet**

- A chat card made from a typed tool's result ('Open in Markdraw'). No step covers it. Today only image and window_open results become cards (TurnPipeline.cs:736-767).
- Opening a C# screen at one item from a link. DocumentPath exists (WindowSignals.cs:7) but Flutter hands it only to ArtCraft (neuron_window_screen.dart:156-160).
- One rule for who acted, person or assistant (createdBy, updatedBy). No step covers it. Caller.Agency exists (Caller.cs:58); C-A1 item 2 records what each caller looks like.
- Shared rules for typed tools: a result shape with 'kind', one error list, a name check. ToolExecutionException has no 'conflict' kind (ToolExecutionException.cs:6-7).
- One rule for the person's own delete click (confirm or undo), the same in every app. ContentDialog exists (Overlays.cs:30); no B step sets the rule.
- A plain node for an inline SVG or QR image. Today the only one is named MarkdrawCard and Mesh borrows it (MeshDevicesScreen.cs:255). The rename belongs to B.
- A real drawing control (boxes you can click and drag). None exists: GraphCanvas draws chips (ic_graph_canvas.dart:36-54). Needed only for the Later items.

## Size and risks

M1 is S: one attribute value, about ten deletions inside the package, three one-line removals (Files, Marketplace, Storage SDK) and two test lists. M2 is L: index grain, layout, SVG rewrite, screen rewrite, six tools, card change, specs and goldens. It is not XL because no drawing control is built and no kit part is invented; the picture is server-made SVG in the existing card. The checker's XL counted shared work that belongs to workstreams B and C, and a QR node that is no longer needed. Paths: repo root is /Users/jefftilley/Downloads/intocaht-vlad/intochat. Markdraw*.cs, IMarkdrawCanvas.cs and markdraw.feature are under software/intochat/markdraw (Internal, Contracts, Specs). ic_markdraw_card.dart and ic_graph_canvas.dart are under ui/lib/controls. Screen.cs, IScreen.cs, ScreenViewCodec.cs and the control files (Media.cs, Layout.cs, Display.cs, Overlays.cs, Navigation.cs) are under sdk/IntoChat.Sdk.UI. TurnPipeline.cs and CapabilityRoutingContextProvider.cs are under software/intochat/assistant/Internal; ChatScreen.cs under software/intochat/chat/Internal. Plan files are under docs/plans/production-readiness-and-sharing. The design file is design/IntoChat.figcraft.

- M2 may have no room: Markdraw is the third cut in DESIGN.md section 9. It then stays Hidden and nothing here is lost.
- The name says 'draw' and the old README promised an Excalidraw-style whiteboard (Jeff's Memory, 2026-12-07). People will expect to drag boxes. The tile text must say 'laid out automatically'.
- Automatic layout can look poor on dense or looping diagrams. Test with five real diagrams of 10 to 40 boxes before the stage goes to Ready.
- A local model must write one valid call with 10 to 20 boxes inside a 12288-token window (eng/spark/docker-compose.pgx1.yml:91). Test on the Sparks; fall back to several small updates.
- Six more typed tools compete for 12 belt slots (CapabilityRoutingContextProvider.cs:42). Step C-A3d should measure the belt with them present.
- Removal depends on C-A2. If it slips, markdraw_part_delete is not registered and the agent cannot remove anything. The person still can.
- A grain calling its own screen has one precedent (ArtCraftStudio.cs:205-209). Prove the refresh in the first M2 spec before building on it.
- The theme-following picture relies on flutter_svg's current-colour setting; no use of it found in ui/lib. If it fails, send a light and a dark picture.
- Old saved screen state 'markdraw-screen-v5' holds demo boxes (MarkdrawScreen.cs:63,98-101). The new state must ignore it; D13 has a test for that.
- FigCraft frame 12197 contradicts this brief (revision pill, five tools, no list). Until B9a updates or retires it, design and build disagree.
- Another session works in this tree. This brief no longer changes GraphCanvas (Data Studio); it does change MarkdrawCard, which Mesh uses.
- The live app and the live FigCraft tools were not used. The design side comes from the committed file, the code side from source.

## What the check changed

- State per milestone: the first brief said 'hold back' with no milestone. Now Hidden at M1 and Ready at M2 through step D13, staying Hidden if the owner cuts it (D-d).
- Disagreed with the plan's 'Preview at M1'. A Preview over seeded boxes and a fake Export breaks 'nothing fake ships'; the plan's own review says so (U11).
- Tools cut from 8 to 6. Search is folded into markdraw_list; whole-diagram delete is left to the person; box and link removal is one tool that asks first.
- Dropped invented parts: Page, Toolbar, Inspector, Form, ContentState, VirtualList, Follow, a shared RefreshFromDomainAsync, ToolContributorConformance. The checker was right: none exists.
- Layout now names existing controls only: CommandBar, MasterDetail, SplitPane, ListItem, InlineSave, SegmentedControl, EmptyState, Banner, ContentDialog, MarkdrawCard.
- No new drawing control at M2. The picture is server-made SVG in the existing card. GraphCanvas stays as it is for Data Studio, which removes the clash with that session.
- Live change: the invented Follow helper is replaced by what exists. The grain sends its screen a one-way request and Show pushes the new view (IScreen.cs:27-28; Screen.cs:355-374).
- Kept one grain per diagram plus a small index. The first brief merged all diagrams into one grain; the checker was right that each save would rewrite them all.
- MarkdrawCard is not deleted. The checker was right that Mesh draws its QR with it. DESIGN.md 6.9 hides Mesh until E7, so the critic's 'delete Mesh first' does not apply.
- ApplyRevisionAsync is kept. It has no caller today, but D13 and the update tool use its stale-write check. Only SeedRevisionAsync is deleted now.
- MaxNodesPerBoard: the Settings row goes, the option stays and is enforced at M2. This answers the checker's point about dropping a config key.
- Hiding needs no Kernel work. The checker was right: the headless flag and the Enabled key exist; step D1 puts the Stage property on top.
- Removed claims the checker disproved: a 256 KB view budget (the cap is 2 MiB); 'TaskLedger records who acted' (it stores an account); 'the canvas grain holds only demo data'.
- New finding: D13 expects the tool result to feed a chat card. No code produces that card. The inline card is dropped and a shared card is listed as new shared work.
- The design frame was read this time, from the committed file (frame 12197): four boxes, five icon tools, the revision pill; no list, editor or export.
- Storage wording is now 'saved through grain state (A6)'. No engine is assumed. The exported file is dark on white; the on-screen picture follows the theme.
