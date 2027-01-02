# Notes

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Preview |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Notes cannot be used for real work today. What a person types stays in the screen's own saved state and never reaches a notes store or the Assistant (NotesScreen.cs:39-40, 92, 362-368). A new person opens it to five made-up engineering pages, a voice button that writes a canned transcript, and a Save button that only shows a sentence (NotesScreen.cs:103-137, 371-375, 397-412). The one real backend, a voice recorder, has no caller outside its own specs, and nothing it emits reaches Memory (NotesRecorder.cs:56-155; BrainMemory.cs:290). The Assistant has no notes tools at all (NotesSoftware.cs:46-54).

## What it is for

Notes is where one person writes short documents, keeps them, and finds them again. The Assistant can find, read, create and add to the same notes, and asks the person before it overwrites or deletes one.

**Closest known product:** Closest to Apple Notes with coloured notebook tabs: a list on the left, one note on the right, plain text with simple Markdown. At M2 it is not Notion (no blocks or databases) and not Obsidian (no files on disk, no links between notes).

**The jobs it must do for real:**

1. Write a note and trust it is kept: title and text save by themselves and are still there after a restart.
2. Find a note again: coloured, renameable notebook tabs and one search over every title and text.
3. Let the Assistant work on the same notes: find, read, create and add to them, and the open window shows the change.

**Why these states:** M1: step D2 marks Notes Preview and D10 strips the fake parts. Text is kept only in the screen's own state and the Assistant cannot read it, so it is not Ready. M2: notes are saved through grain state (A6), the screen is bound to one notes store, and six tools call the same verbs as the screen, so every control is real. M2 goes past workstream D, which leaves Notes as a Preview editor; the owner must confirm that.

## What is real and what is fake today

**Real**

- All paths are under /Users/jefftilley/Downloads/intocaht-vlad/intochat. Nothing was built or run; every line is read from code.
- Pick a notebook tab, pick a page, add a page, edit title and text. All act on the screen's own copy, stored as grain state 'notes-screen-v5' (NotesScreen.cs:92, 293-368).
- That copy survives a restart only if the kernel has a durable store; otherwise it falls back to memory without saying so (os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37). A6 fixes this.
- Search filters titles, text and group names, inside the open notebook only (NotesScreen.cs:169-175).
- The preview draws headings, bullets, quotes, code blocks, bold and inline code (ui/lib/controls/display/ic_markdown.dart:21-97, 147). Nothing else.
- Coloured tabs take their colour from theme token names, not hex values (NotesScreen.cs:97-100; ic_colored_tab_strip.dart:10-13).
- UpsertNoteAsync writes notes/{id}.md to a storage mount and ListNotesAsync lists summaries (NotesRecorder.cs:136-155). Nothing calls either, not even a spec.
- The recorder's start, append and stop path exists and two spec scenarios cover it with fake models (notes.feature:3-11; NotesSteps.cs:36-60).
- A kernel-restart test is written to rename a notebook through the screen and find the new name after restart (KernelFullSystemDurabilityFacts.cs:73, 104-106). Not run here.

**Fake or untrue**

- Four made-up notebooks and five engineering pages are shown to every new person and put back whenever state is empty (NotesScreen.cs:95-137, 155-167).
- Notes never leave the screen. The screen has no reference to any notes store (NotesScreen.cs:39-40, 91-93).
- 'Save Note' shows 'Saved note to local workspace.' and saves nothing new (NotesScreen.cs:371-375).
- 'Voice Note (24s -> Memory)' writes a canned transcript and the label 'Indexed to Memory'. No microphone, no memory write (NotesScreen.cs:248, 397-412).
- The voice card's play button has no command (NotesScreen.cs:259-263; sdk/IntoChat.Sdk.UI/Controls/Media.cs:23).
- The slash menu adds fixed snippets at the end of the note, one a fake 'Assistant Draft' sentence, and opens on any text ending in '/' (NotesScreen.cs:365-367, 384-392).
- Double-click rename of a tab saves 'id|name' as the name; only the separate 'Rename Tab' field works (ic_colored_tab_strip.dart:71; NotesScreen.cs:304-322). Read from code, not run.
- New pages always go to a group called 'Quick Notes' and are titled 'Untitled Note N' (NotesScreen.cs:344-346). A person cannot choose or make a group.
- Badges 'Editorial · WarmPaper' and 'Ask Ino' are fixed words with no function (NotesScreen.cs:242-243).
- The 'notes saved' counter rises on the fake save, the slash insert and the fake voice note (NotesScreen.cs:373, 393, 408).
- Marketplace says Notes indexes voice into Memory and links notes to Tasks, Spaces and Chat (MarketplaceStoreCatalog.cs:439, 446-448). Not found in code.
- Descriptions promise a recorder and voice indexing (NotesSoftware.cs:26; NotesScreen.cs:147; csproj line 5; OnboardingViewBuilder.cs:412; docs/specs/product-spec.md:41).
- Files opens Notes for .md and .txt files and for 'New > Note (.md)'. Notes never gets the file (FileAssociationCatalog.cs:71; FilesScreen.cs:620-630, 719-733; ui/lib/shell/intochat_app.dart:447-470).
- Nothing the recorder emits reaches Memory: the memory handler has no caller (software/intochat/memory/Internal/BrainMemory.cs:290; C-core-loop.md fact 7).
- The settings row 'Auto-Memory Threshold (seconds)' only feeds the unreachable recorder (NotesSettingsContributor.cs:13; NotesRecorder.cs:103).

## Design frame against the real screen

- How read. Design: document.json inside the committed zip design/IntoChat.figcraft (file of 31 Dec), page 4634, frames 32969 (light) and 33135 (dark), read in memory. Code: NotesScreen.cs. Nothing live.
- Frame: a 240 px sidebar with '+ New Note' and a list under the label NOTEBOOKS (32984, 33005-33007). Code: coloured tab strip on top plus a folder tree in the left pane (NotesScreen.cs:186, 215, 279).
- Frame has no coloured tabs and no slash menu. The replies to comment 18 in the same file say both were added to this page. Code has both (NotesScreen.cs:186, 217-229).
- Frame: one reading sheet, title Newsreader 28/36, body Newsreader 16/26 (33011, 33012). Code: a title field, a raw text box and a 'Preview' panel stacked (NotesScreen.cs:244, 266-273).
- The Markdown control already has a Newsreader reading mode (ic_markdown.dart:54, 145). Notes does not switch it on (NotesScreen.cs:273).
- Frame draws a callout and a checklist with tick boxes (33013, 33014). The Markdown control draws a quote as a caption and '- [ ]' as a bullet with the brackets as text (ic_markdown.dart:58-94).
- Frame: a format bar 'H1 B I Code Quote Checklist' and 'Ino · Summarize' (33015, 33016). Code has neither.
- Frame: 'Saved 2m ago · Ask Ino' and a two-part crumb (33029, 33030). Code: three-part breadcrumb, two fixed badges and a status pill (NotesScreen.cs:235-243, 252-255).
- Frame: a strip of Chat, Notes, Tasks, Spaces icons inside the Notes sidebar (33004, 33017-33020). Code: none. Do not build; the shell already switches apps.
- Frame footer: '● Synced · Local + Mesh' and '14 notes' (33027, 33028). No sync exists. Do not build.
- Frame draws its own title bar with window buttons and the title 'IntoChat Notes — Architecture & Vision' (32992, 32979). The plan keeps the native title bar only (DESIGN.md section 11).
- Frame has no voice card and no Save button. Code has both (NotesScreen.cs:248-249, 257-264).
- Frame shows 'Ctrl N' on the New Note button (33022). No screen can declare a working shortcut; the SDK has display hints only (sdk/IntoChat.Sdk.UI/Controls/Inputs.cs:65).
- The page is named 'Notes (5 States)' but holds one state in light and dark. There is no empty, search, edit or error frame to follow.
- Frame uses 11 px text for the section label and key cap (33006, 33022). Step B5 sets a type floor that removes 9 to 11 px sizes.

## Target screen at M2

```text
Notes window. Native title bar "Notes". Page frame (B4), full width.
+------------------------------------------------------------------------+
| [All notes][Work][Personal][Meetings][+]      (Read | Edit) [New note] |
+------------------------+-----------------------------------------------+
| [Search notes        ] | Notebook [Work v]               [Delete note] |
|                        |                                               |
| > Launch checklist     | Launch checklist                              |
|   Pair the private...  | All changes saved. Last changed by Assistant. |
|   Pricing ideas        |                                               |
|   Three tiers, one...  | READ: Markdown, editorial type, width 720     |
|   Call with Anna       |   - Pair the private cluster                  |
|   She asked about...   |   - Record the demo                           |
|   ...                  |                                               |
|   [Show more]          | EDIT: [Title                                ] |
|                        |       [Text area, same width, saves itself  ] |
|                        |                                               |
|                        | (!) Not saved. Your text is still here.       |
|                        |     [Try again]        (only after a failure) |
+------------------------+-----------------------------------------------+
Empty:       "No notes yet" / "Write your first note." / [New note]
No results:  "No notes match 'xyz'." / [Clear search]
Load failed: "Notes could not load. Nothing was changed." / [Try again]
Delete:      dialog "Delete 'Launch checklist'? This cannot be undone."
```

- Root is a Column with MaxWidth 0, so B4's page frame gives the padding but not the 1200 cap. Under it: one toolbar row, then one SplitPane with ShellFrame (Layout.cs:75, 120-126).
- Toolbar row: ColoredTabStrip for notebooks, SegmentedControl 'Read | Edit', one primary Button 'New note'. The row sets Extents so it is not drawn as a wrap (B-ui-kit.md fact 1).
- Tabs: first tab 'All notes' cannot be renamed. Double-click renames, '+' adds, the close mark on the selected tab deletes after a dialog. Colours are theme token names only, never hex.
- Many notebooks wrap to a second line; the tab control is a wrap (ic_colored_tab_strip.dart:85). Acceptable for M2.
- Left pane: SearchBox, then ListItem rows: title, and a subtitle with the first line of text. In 'All notes' and in search results the subtitle starts with the notebook name.
- Rows are ordered by last change, newest first. No dates are shown: the kernel does not know the window's time zone. The list shows 100 rows, then a 'Show more' button.
- Right pane header: Select 'Notebook' to move the note, and a 'Delete note' button. Then the title, then one caption line with the save state.
- Read mode: Markdown with Editorial on inside a ScrollViewer with MaxContentWidth 720 (Display.cs:29; Layout.cs:197-201). This gives the frame's Newsreader title and body with a control that exists.
- Edit mode: a TextBox for the title and one TextArea for the text, same width. No preview under it. A new note opens in Edit; an existing note opens in Read.
- Caption: 'Saving...', 'All changes saved', or nothing. It adds 'Last changed by the Assistant' only when the last write came through a notes tool.
- Failure: one Banner with one button (Display.cs:152-159). Empty and no-results: EmptyState with one button (Display.cs:31-37). No loading skeleton: no such control exists.
- Control keys stay readable and stable for screen tools: tabs:notebooks, textbox:notes-search, list:notes, btn:new-note, seg:note-mode, textbox:note-title, textbox:note-markdown, btn:delete-note.
- No Page, Toolbar, Sidebar, Inspector or virtual list node is used; none exists in sdk/IntoChat.Sdk.UI/Node.cs and workstream B adds none.
- No shortcut hints, no footer, no status pill, no badges, no breadcrumb, no folder tree.

## Changes a person will notice

- First run shows 'No notes yet' with one button, not five invented pages.
- One primary button, 'New note'. Today New Page, Save Note, the slash trigger and the draft button can all be primary (NotesScreen.cs:188, 222, 229, 249).
- Rename a notebook on its tab. Remove the always-visible 'Rename Tab' field (NotesScreen.cs:187).
- Search covers all notebooks, not only the open one, and each hit names its notebook.
- Read and Edit are two modes of one pane, not an editor with a preview stacked under it.
- Say the save state in words under the title. On failure say what happened, that the text is still there, and offer one 'Try again' (design/DESIGN.md:56-59).
- If a note changes elsewhere while the person types, keep their text (a focused box already does: ui/lib/controls/inputs/ic_text_box.dart:100-105) and show 'This note changed. [Show latest]'.
- Delete asks once, names the note, and says it cannot be undone. Deleting a notebook keeps its notes under 'All notes' and says so.
- Drop the folder tree and breadcrumb. Groups cannot be chosen today, so they only add noise (NotesScreen.cs:190-204, 235-241, 346).
- A new note starts empty with the cursor in the title. Today it starts with a '# Untitled Note N' heading typed in for the person (NotesScreen.cs:345-346).
- Show no shortcut hints until shortcuts work.
- Give the window a default and a minimum size; none is declared today (NotesScreen.cs:90).

**Wording**

- 'IntoChat Notes' (NotesSoftware.cs:25) -> 'Notes'
- 'Notes and ambient/meeting recorder with >=20s auto-memory indexing and <20s ephemeral dictation.' (NotesSoftware.cs:26; csproj line 5) -> 'Write notes and find them again.'
- 'UI v5 Notes with colored renameable notebook tabs, nested page groups, '/' slash menu, and >=20s voice-to-Memory indexing.' (NotesScreen.cs:147) -> 'Write notes and find them again.'
- At M2 both descriptions gain: 'The Assistant can read and add to them.'
- 'New Page' -> 'New note'
- 'Filter pages...' -> 'Search notes'
- 'Save Note' and 'Saved note to local workspace.' -> removed
- 'Voice Note (24s -> Memory)', 'Voice note indexed to Memory.', 'Dictation captured.' -> removed
- '/ Slash Commands', 'Ask Assistant to Draft', 'Inserted X block.' -> removed
- 'Rename Tab' / 'Notebook name...' -> removed; rename happens on the tab
- 'Page Title' / 'Page title...' -> 'Title' / 'Untitled'
- 'Markdown' / 'Write Markdown or type '/' for slash commands...' -> 'Note' / 'Start writing'
- 'Untitled Note 6' -> 'Untitled'
- 'Created 'X'.', 'Saved 'X'.', 'Renamed notebook to X.' -> removed
- 'Preview' panel title -> removed; the switch reads 'Read' and 'Edit'
- Marketplace 'Colored notebook tabs, slash commands, and voice-note episodic memory.' -> 'Write notes and find them again.' Remove the three permission lines (MarketplaceStoreCatalog.cs:439, 446-448).
- Onboarding 'Notes & Voice' / 'CPU voice transcription & semantic notes' (OnboardingViewBuilder.cs:412) -> 'Notes' / 'Write notes and find them again'
- Settings section 'Notes & Voice Recorder' -> removed with its only field
- New at M1 only: 'The Assistant cannot read these notes yet.' -> removed at M2
- 'Notes & Recorder' (design/DESIGN.md:55) and 'Notes & Meeting Recorder' (docs/specs/product-spec.md:41) -> 'Notes'

## How an agent uses it

**Today**

- The built-in Assistant has no notes tools. Notes registers no tool contributor (NotesSoftware.cs:46-54).
- The built-in Assistant cannot read or act on any app screen yet (DESIGN.md section 2, Assistant row). It can only open the Notes window (assistant/Internal/Capabilities/CapabilityIndex.cs:39).
- An outside agent on the kernel MCP endpoint can use screen_read and screen_act on Notes (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:31-32). It edits the screen's private copy only.
- No contract verb reads, searches or deletes a note (INotesRecorder.cs:59-63). UpsertNoteAsync uses the caller's id as the file name unchecked (NotesRecorder.cs:144).
- Nothing typed in Notes reaches Memory, so recall in Chat never finds a note. Only the unreachable recorder builds a memory signal, and it has no receiver (NotesRecorder.cs:121-131; BrainMemory.cs:290).
- A window can be opened on Notes but not on one note: the open signal takes a notebook id only and Flutter drops the document path for C# screens (NotesScreen.cs:47; intochat_app.dart:447-470).
- A test fixture names two notes tools that do not exist, notes_create_notebook and notes_archive_page (software/intochat/assistant/Specs/Steps/SemanticToolBeltSteps.cs:64-65).

**Target tools**

- notes_search(query?, notebookId?, cursor?, limit<=50) -> {kind:'notes.list', items[{id,title,snippet,notebookId}], notebooks[{id,name}], nextCursor}. Empty query lists newest first. No approval.
- notes_read(id, maxChars?) -> {kind:'notes.note', id, title, markdown, notebookId, revision, truncated}. No approval.
- notes_create(title, markdown?, notebookId?) -> {kind:'notes.note', id, title, notebookId, revision}. No approval: it only adds.
- notes_append(id, markdown) -> same item with a new revision. Adds text at the end; removes nothing. No approval. 'Append' stands for the person's 'add this to my note'.
- notes_update(id, revision, title?, markdown?, notebookId?) -> same item. Replaces title or text or moves the note. Asks first (overwrite). Error 'conflict' if the revision is old.
- notes_delete(id) -> {kind:'notes.deleted', id, title}. Asks first. Permanent: there is no trash. Errors everywhere: not_found, invalid_argument, conflict.

**Example**

Person in Chat: "Add the three decisions from this call to my launch checklist note."
1. notes_search({query:"launch checklist"}) -> one item, id n_42.
2. notes_append({id:"n_42", markdown:"## Decisions\n- ..."}) -> the item with a new revision. No approval card: nothing is overwritten.
3. The Assistant answers "Added three decisions to Launch checklist." If the Notes window is open, the store tells the screen and the note shows the new lines, with the caption "Last changed by the Assistant".
Person: "Now rewrite it shorter."
4. notes_read({id:"n_42"}) then notes_update({id:"n_42", revision:7, markdown:"..."}) -> Chat shows an approval card (C-A1). The note changes only after the person presses Allow once. Deny leaves it as it was.
No window is opened or focused unless the person asks.

## Speed and load

- Stop rewriting every note on every key. Today each key sends the whole text and saves the whole screen state with all pages (NotesScreen.cs:362-368; sdk/IntoChat.Sdk.UI/Screens/Screen.cs:53-57).
- Hold the draft without saving (ShowEphemeral) and write to the store on a pause. Target: at most 5 store writes for 2,000 one-character changes.
- Send the text once per view. Edit shows only the text area, Read shows only the Markdown. Today both are in one view (NotesScreen.cs:266-273).
- Keep note text out of the list. Rows carry a title and a one-line snippet. Show 100 rows, then 'Show more'.
- One store write rewrites one note. A single saved record holding every note would be rewritten whole on each autosave.
- Cap one note's text (for example 200,000 characters) and say so plainly. A view over 2 MiB throws (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16-23).
- Search runs in the store, not inside Render on every repaint (NotesScreen.cs:169-175). Keep a lower-case copy of the text in memory, built on first search.
- notes_read returns at most maxChars (default about 6,000) and sets 'truncated'. The cluster model's window is 12,288 tokens (eng/spark/docker-compose.pgx1.yml:91).
- Send a note to Memory when it settles (closed, or idle for some minutes), never on each autosave.
- The Flutter text box sends every change with no delay (ui/lib/runtime/host/ic_view_host.dart:284-288; control_view_host.dart:182-184). Measure typing in a long note before calling M2 done.

## Work

**For M1**

1. All short paths: NotesScreen.cs, NotesRecorder.cs are in software/intochat/notes/Internal; INotesRecorder.cs in Contracts; NotesSoftware.cs in the package root.
2. D2: set Stage = Preview on the Notes screen (NotesScreen.cs:90) and give it its own Dock value; it shares 7 with Browser (BrowserScreen.cs:82). Needs D1.
3. D10: delete the seeded notebooks and pages and their fallbacks (NotesScreen.cs:95-137, 155-167, 287-288, 296-297, 312, 343, 416). A fresh install shows one empty page.
4. D10: delete the voice button, its handler and the voice card (NotesScreen.cs:79-80, 248, 257-264, 397-412). Voice belongs to Calls (cross-app ruling).
5. Go past D10: delete the whole slash menu, not only the draft button. It adds fixed text at the end and opens on any text ending in '/' (NotesScreen.cs:73-77, 217-229, 247, 365-367, 377-395).
6. Go past D10: remove the Save button and its banner instead of rewording them. Text is already stored on each change; the button only shows a sentence (NotesScreen.cs:249, 362-375).
7. Remove the fixed badges 'Editorial · WarmPaper' and 'Ask Ino' (NotesScreen.cs:242-243). Add D10's line: 'The Assistant cannot read these notes yet.'
8. Fix tab rename: the tab control sends 'id|name' and the screen saves all of it as the name (ui/lib/controls/navigation/ic_colored_tab_strip.dart:71; NotesScreen.cs:304-322).
9. Delete the recorder, its contract types, its settings row and its two spec scenarios (see delete_now). No screen or tool calls it.
10. D4: true descriptions in NotesScreen.cs:146-147, NotesSoftware.cs:25-26, the csproj line 5 and MarketplaceStoreCatalog.cs:437-448. Onboarding card (OnboardingViewBuilder.cs:412) goes with C-S6.
11. No plan step edits docs/specs/product-spec.md:41 or design/DESIGN.md:55, which still say 'recorder'. Change both in the recorder pull request.
12. Keep tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:73,104-106 passing: leave one notebook and the 'inline:rename-notebook' control until M2.
13. Files: '.md/.txt opens Notes' and 'New > Note (.md)' open a Notes window that ignores the file (FileAssociationCatalog.cs:71; FilesViewBuilder.cs:231). Fix with the Files owner.
14. Rewrite spec scenario 3 (notes.feature:13-16) to cover rename and new page only. Add B1's minimal open step and the Notes fixture.

**For M2**

1. Contracts: a new notes store contract beside INotesScreen (software/intochat/notes/Contracts). Verbs: Search, Read, Create, Append, Update, Delete; notebook Create, Rename, Delete; Subscribe, Unsubscribe.
2. Internal: one store per brain on Neuron<TState>, as TaskLedger is. Saved through grain state (A6). One save rewrites one note, not all notes. The store makes ids; no caller passes one.
3. Move pages typed during M1 out of screen state 'notes-screen-v5' into the store once, then clear them. Keep the old [Id] numbers reserved (A6b). Test with a stored M1 state.
4. Live change: the store keeps a list of open screens and tells them after each write. The screen subscribes when a window attaches. Copy Chat (IConversation.cs:15,59-62; ChatScreen.cs:195,747-795).
5. Rewrite Internal/NotesScreen.cs on controls that exist: SplitPane, ColoredTabStrip, SearchBox, ListItem, SegmentedControl, Select, TextBox, TextArea, Markdown, EmptyState, Banner, ContentDialog.
6. Screen state keeps only: selected notebook, selected note, search text, Read or Edit, and the unsaved draft. Lists and text come from the store. Each handler calls a store verb and shows its error.
7. Autosave from parts that exist: LiveChange sends text, ShowEphemeral holds the draft (Screen.cs:59), a grain timer saves after a 2 s pause, on note switch, and when the last window closes (Screen.cs:213).
8. The person's own delete asks first with ContentDialog, the pattern C-C5 uses for chat threads (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30).
9. Internal/NotesToolContributor.cs with six tools, registered in NotesSoftware.cs as TasksSoftware.cs:56 does. notes_update and notes_delete set RequiresApproval and ship only after C-A1 and C-A2.
10. Memory: when a note settles, forget its old entry by source, then remember it through the C-A4 draft factory. On delete, forget by source. Memory keeps old copies otherwise (BrainMemory.cs:33-65).
11. Add 'notes' to the Assistant's screen tool list (the option C-A3b adds) once the screen is bound, so screen_read and screen_act work on real data. Keep control keys stable and labelled.
12. Specs: replace notes.feature with: save survives reactivation, search across notebooks, tool create appears in the open screen, screen create is found by notes_search, approval waits, empty first run.
13. Outside tests: KernelFullSystemDurabilityFacts.cs:63,73,104-106 (allow the empty state; create a note, restart, read it back). Replace ui/test/productivity_v5_suite_test.dart:40-113 with B1/B2 fixtures.
14. Set Stage to Ready. Remove the M1 line about the Assistant. Update the Marketplace card. Declare default and minimum window size on the Screen attribute (ScreenAttribute.cs:51-54).

**Later**

- Voice notes and recording. Calls owns voice; it returns to Notes only after Calls ships it.
- Open Notes at one given note from a chat reply or from Files. Needs the open-at-item shared work.
- Export a note as a Markdown file and import Markdown files, done by the person only, through the pick-file control (B13).
- Keyboard shortcuts for new note, search and Read/Edit, once a screen can declare real shortcuts.
- Richer reading: tick boxes, links, italics, numbered lists, tables. Needs work on the shared Markdown control.
- The format bar and in-note 'Summarize' from the design frame (nodes 33015, 33016). Both need editing at the cursor, which the text box cannot do.
- Groups inside a notebook and links between notes (the 'like Obsidian or Notion' part of the owner's comment).
- A trash with undo for deleted notes.
- Sharing notes with other people or syncing between devices. Out of this iteration (DESIGN.md section 3).
- A real text index if search over thousands of long notes measures slow.
- A 'Changed by you / by the Assistant' history per note, once a shared who-acted rule exists.

## What gets deleted

**Safe to delete in M1**

- NotesRecorder.cs (whole file) and the INotesRecorder interface (INotesRecorder.cs:53-64). Searched software, sdk, os, tests, ui: only users are NotesSoftware.cs:32,34 and Specs/NotesSteps.cs:36,56-59.
- Keep INotesScreen (INotesRecorder.cs:66-67) and point ContractsAssembly (NotesSoftware.cs:34) at it. The kernel project reference and the solution entry stay.
- DictationCompleted, NoteRecorded, RecordingOutcome, NoteSummary (INotesRecorder.cs:17-51). No user outside the recorder and Specs/NotesSteps.cs:30, 98-117.
- Spec scenarios 1 and 2 (Specs/notes.feature:3-11), their steps and fakes (Specs/NotesSteps.cs:30-126) and the matching part of the generated notes.feature.cs. They test only the recorder.
- NotesOptions.AutoMemoryThresholdSeconds and the options validator (INotesRecorder.cs:8-15). Only reader is NotesRecorder.cs:103. NotesSoftware becomes plain ISoftware, as CallsSoftware is.
- NotesSettingsContributor.cs (whole file) and its registration (NotesSoftware.cs:53). No other reference found in software, sdk, os, tests, ui.
- Seeded notebooks and pages with their fallbacks and default ids (NotesScreen.cs:35-36, 43, 95-137, 155-167, 287-288, 296-297, 312, 343, 416). Spec scenario 3 is rewritten with them.
- Voice: signal, button, card use and handler (NotesScreen.cs:79-80, 248, 257-264, 397-412). No outside user found. Keep [Id] 5 and 6 of NotesPageEntry reserved (A6b).
- Slash menu: signals, trigger, popover, handlers (NotesScreen.cs:73-77, 217-229, 247, 365-367, 377-395). Only outside user is Specs/NotesSteps.cs:162-178, rewritten with it.
- Save button, its signal and handler, and the status pill (NotesScreen.cs:70-71, 249, 252-255, 370-375). No outside user found. Keep [Id] 3 and 6 of NotesScreenState reserved.
- Fixed badges (NotesScreen.cs:242-243).
- The values 'notes.record', 'notes.dictate', 'notes.upsert' (NotesSoftware.cs:36). No reader of these strings found. Empty the list; keep the field, which the manifest copies.
- Project references that lose their last use with the recorder and the settings row: Sdk.AI, Sdk.Memory, Sdk.Settings, Sdk.Storage (csproj lines 18, 20, 23, 24). Drop those the build confirms unused.

**Delete only together with its replacement**

- InlineSave uses in Notes (NotesScreen.cs:187, 244): remove in the M2 screen rewrite, together with the change to KernelFullSystemDurabilityFacts.cs:73,104-106, which presses 'inline:rename-notebook'.
- InlineSave node itself: not Notes' to delete. Four tests and the design map use it (UiKitV5NodeRoundTripFacts.cs:54; UiKitV8ControlsFacts.cs:89; two ui/test files; design/figcraft.connect.json:194-198).
- ColoredTabStrip: keep. Notes still uses it at M2. Deleting it would break the 56-node test (UiKitV5NodeRoundTripFacts.cs:82, 92, 104) and the Dart wire.
- VoiceClipCard node: keep. Chat uses it (software/intochat/chat/Internal/ChatScreen.cs:1419). Its fate belongs to the Chat brief.
- NotesNotebookTab, NotesPageEntry and the Notebooks and Pages fields (NotesScreen.cs:17-31, 39-40): delete only with the M2 store, after the one-time move of M1 pages has run.
- Folder tree and breadcrumb (NotesScreen.cs:190-204, 215, 235-241): go with the M2 screen rewrite.
- ui/test/productivity_v5_suite_test.dart:40-113 (hand-written Notes JSON with tabs, tree and slash popover): delete when B1 and B2 give Notes a real fixture and golden. The test from line 115 stays.
- The 'no empty state' assertions (Specs/NotesSteps.cs:159; KernelFullSystemDurabilityFacts.cs:63): change with the M2 empty first run, not before.
- FileAssociationCatalog.cs:71 ('.md', '.txt' -> notes) and FilesViewBuilder.cs:231 ('Note (.md)'): change only with the Files owner. Ten call sites in eight files resolve through the catalog.
- The fake counter calls at NotesScreen.cs:347, 357 go with the M2 store, which counts real saves. The counter itself is shared SDK code and stays (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:98).
- Fixture lines naming notes_create_notebook and notes_archive_page (SemanticToolBeltSteps.cs:64-65): replace with real tool names when the M2 contributor lands.
- State name 'notes-screen-v5' (NotesScreen.cs:92): retire only after the M2 move has run. Do not reuse the name with a different type.

## Done when

1. M1: a spec renders Notes on a fresh brain: one empty page, and the view holds none of 'Ring-0', 'Q4 Architecture', 'FastCDC', 'Voice Note', 'Slash', 'Save Note', 'Ask Ino'. The tile carries the Preview marker.
2. M1: a search of software, sdk, os, tests for NotesRecorder, INotesRecorder, AutoMemoryThresholdSeconds and 'notes.record' finds nothing. A spec renames a tab by double-click value 'id|name' and sees only the name.
3. M2: the kernel-restart test creates a note through the store, kills the kernel, starts it again and reads the same title and text back (needs A6).
4. M2 spec: with the Notes screen open, notes_create through the tool contributor adds a note, and the next view the screen publishes lists it, with no reopen and no refresh command.
5. M2 spec: a note made with the 'New note' button is returned by notes_search; a screen search for a word found only in the text of a note in another notebook lists that note.
6. M2 spec in the C-A0a host: notes_update and notes_delete stop at an approval card; Deny leaves the note unchanged; Allow once applies it. notes_append and notes_create show no card.
7. M2 spec: 2,000 one-character text changes sent to the screen cause at most 5 store writes, counted by the test, and the store holds the final text.
8. M2: B1 fixtures exist for empty, Read, Edit and no-results; B2 goldens pass in both default themes at the declared default and minimum window size; a memory search returns one entry per settled note.

## Depends on

**Steps of the existing plan**

- A6, A6b: notes survive a restart, and stored state stays readable across versions.
- D1, D2: the Preview marker at M1, the switch to Ready at M2, and a Dock value of its own.
- D10: the M1 removal of seeds, voice button and draft button. D4: true descriptions and the check that keeps untrue claims out.
- B1, B2: a real Notes fixture and goldens in both themes. B3, B4: row and page-frame defaults the new layout sits in. B5: type floor and one border per level. B11: copy check.
- C-A0a: the integration host the approval and memory specs run in.
- C-A1, C-A2: the approval card and the RequiresApproval flag honoured. Without both, notes_update and notes_delete do not ship.
- C-A3b, C-A3c: the generic screen_read and screen_act tools. Notes joins their app list once its screen is bound.
- C-A4: the memory draft factory, forget-by-source, and removal of the dead memory handlers. C-A5: recall that survives a restart.
- C-C5: the ask-before-delete dialog pattern the person's own delete copies. C-S6: the Onboarding card text.
- C-A3d and F5: the belt measured on the cluster model and the context-size trial. They decide how much text notes_read may return.
- B9a, B10: a redrawn Notes frame and its reference picture, if the owner allows edits to the design file (owner decision 9).

**Where the existing plan already covers this app, and where this brief differs**

- D2 and D10 already cover M1 for Notes: Preview, delete seeds, voice button and draft button. This brief adds the whole slash menu, the Save button, the badges, the rename fix and the recorder deletion.
- D leaves Notes a Preview editor and puts notebooks and notes tools out of scope (D-honest-apps.md:157-158, 864). DESIGN.md:58 lists rebuilding Notes as a non-goal. M2 here goes past both.
- D10 says 'Change Save to say what happens'. This brief removes the button, because text is stored on each change and the button only shows a sentence.
- D10's file list omits tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs, which presses a Notes control (line 73) and bans empty states (line 63).
- C-A4 item 8 edits the memory call at NotesRecorder.cs:123. This brief deletes the recorder at M1, so the notes half of item 8 moves to the new store's settled save at M2.
- D2 and B8 both say they fix the Notes and Browser Dock clash (D-honest-apps.md:259; B-ui-kit.md:331). One of them should; D1 adds the test.
- C-A3c names Tasks, Files and Memory as joining the screen tool list once bound. Notes is not named. This brief adds it at M2.
- D6 binds Tasks with no live update (Refresh only). Notes M2 uses Chat's observer pattern. The two apps will behave differently unless Tasks follows.
- DESIGN.md section 11 gives the Assistant three fixed tools and keeps typed tools for high-value actions (section 14). Six notes tools fit that and the limit of twelve per turn.
- A15 already records that there is no Entity<TState> and the base class is Neuron<TState>. The store follows the code, not the AGENTS.md wording.

**Shared work no step covers yet**

- Open an app at one item. Flutter hands the document path only to ArtCraft studios (ui/lib/shell/intochat_app.dart:447-470). Needed for 'open this note' from Chat or Files. Not needed for M2.
- What opens a .md or .txt file. Notes will not open files, yet the catalog sends them to Notes (FileAssociationCatalog.cs:71). Owner: Files. Needed at M1 for truth.
- Keyboard shortcuts a screen can declare. The SDK has display hints only (Inputs.cs:65; Actions.cs:148). B8 covers the shell's tables, not app screens.
- Who acted, person or Assistant, on a saved item. No step covers it. M2 can only label writes that came through a notes tool; a press through screen_act looks like the person.
- An idle send in the Flutter text box so typing does not send every key (ic_view_host.dart:284-288). No step covers it. Needed only if the typing measure fails.
- Markdown control: tick boxes, links, italics, numbered lists, tables (ui/lib/controls/display/ic_markdown.dart:21-97). No step covers it. Chat would gain as well.
- One ask-before-delete rule for every app. C-C5 fixes chat threads only. Notes copies its pattern by hand.
- One result and error shape for contributed tools (kind, id, error codes). No step covers it. Until then Notes writes its own JSON with a source-generated context.
- Contributed tools for outside agents. The kernel serves /mcp/{software} only for ISoftwareMcpServer (os/IntoChat.Kernel/Mcp/SoftwareMcpCatalog.cs:7). Outside agents use the screen tools meanwhile.
- A shared edit of the app list in KernelFullSystemDurabilityFacts.cs:10-16. Several apps change state in M1; one owner should edit that test once.

## Size and risks

M1 work beyond D10 is small (S): deletions and one handler fix. M2 is L for the package alone: a new contract and store, six tools, a screen rewrite on controls that exist, new specs, and three outside tests. This assumes A6, B1 to B4 and C-A0a to C-A4 have landed. The checker's XL counted five new layout controls, a Follow helper and a tool bridge; this brief asks for none of them. If approval (C-A1, size L) slips, ship M2 with four tools and add update and delete later.

- The M2 rebuild is outside the approved-pending plan (non-goal, DESIGN.md:58). It needs the owner's yes and a place in the order, after C wave 2. Without it Notes stays Preview, as D plans.
- The owner asked for 'group like obsidian or notion' (design comment 18). M2 is a plain list-and-note app with coloured tabs: no blocks, no nested groups, no links. Say so before he sees it.
- Tabs or sidebar: his comment asks for coloured renameable tabs; the saved frame draws notebooks in a sidebar with no tabs. This brief follows the comment. He should confirm.
- Reading view is basic: no tick boxes, links, italics or tables. The frame shows a checklist and a callout the control cannot draw.
- Notes live in grain state, not in files. Anyone who expects .md files on disk will not find them until export exists. This reverses the first brief and the cross-app ruling 'notes as files'.
- Delete is permanent; there is no trash. The person's dialog and the Assistant's approval card are the only guards.
- Typing sends the whole text on each key until the text box can wait for a pause. Fine on one machine; may lag when the kernel runs on a Spark and the window on a Mac.
- Notes typed during M1 sit in screen state. If the one-time move at M2 fails, they vanish from the screen. Test the move against a stored M1 state.
- Chat's observer pattern is proven only in Chat. If it does not refresh a second window, fall back to D6's rule: reload on attach and after the screen's own actions, and say so.
- The cluster model's 12,288-token window limits how much note text the Assistant reads in one turn. Long notes come back cut, with a flag.
- 'Last changed by the Assistant' is a label set by the tool path, not proof, until a shared who-acted rule exists.
- Saved rows of the deleted recorder (state 'notes-recorder', NotesRecorder.cs:47) stay in the database unused. Harmless; say so in the pull request.
- Not verified: the live screen and the live design document (their MCP tools return 401). Frame facts come from the committed file of 31 Dec. No test or build was run for this brief.

## What the check changed

- Storage: the first brief kept notes as Markdown files on a storage mount. Now saved through grain state (A6), which the restart proof and the A12 backup cover. File delete is permanent (LocalDiskStorage.cs:292-303).
- Tools cut from 8 to 6 and split by risk: search, read, create and append ask nothing; update (overwrite) and delete ask first. Notebook tools dropped; list folded into search.
- Invented kit parts removed (Page, Toolbar, Sidebar, VirtualList, InlineStatus, ContentState). The checker was right: none exists. The screen now uses SplitPane, ColoredTabStrip, ListItem and other real controls.
- Live update: replaced the non-existent Follow helper with the mechanism that exists, Chat's grain observer (IConversation.cs:15,59-62; ChatScreen.cs:747-795). It is package work, not shared work.
- Memory: the checker was right. The episode handler has no caller, and Memory adds a record and links it rather than replacing (BrainMemory.cs:33-65, 290). Delivery now rests on C-A4, with forget before remember.
- Checker's 'every autosave adds a memory entry through file-change signals' does not hold: that handler is called only from a spec (memory/Specs/MemorySteps.cs:108) and C-A4 deletes it.
- ColoredTabStrip deletion withdrawn. The owner asked for coloured renameable tabs (comment 18 in the design file), the control exists, and deleting it broke a 56-node test. Notes keeps it.
- InlineSave deletion withdrawn. Four tests and the design map use it, and C-S2 reuses its behaviour. Notes only stops using it.
- '.md link: remove or rewire' became 'decide with Files'. Ten call sites resolve through the catalog, and Flutter drops the document path for C# screens, so accepting a path in Notes alone would not work.
- Unconfirmed rules dropped: '256 KB view budget' (the cap is 2 MiB, ScreenViewCodec.cs:16), 'title 28 only for onboarding', '12 px minimum', '250 ms typing'. The title uses the existing editorial Markdown style.
- Keystroke cite fixed: the undelayed send for the note text is ic_view_host.dart:284-288 (TextBox) and control_view_host.dart:182-184 (TextArea), not the search box lines.
- Keyboard map, open-at-note, 'Open in Notes' card, who-acted and a tool-result helper moved out of M2 into needs_new_shared_work or later. None has a step in the plan.
- One 'ship reduced' verdict became two states: M1 Preview (D2, D10 plus deletions) and M2 Ready.
- New finding: double-click tab rename saves 'id|name' as the name (ic_colored_tab_strip.dart:71; NotesScreen.cs:304-322). Fixed at M1.
- New finding: the Markdown control draws no tick boxes, links or italics (ic_markdown.dart:21-97), so the first brief's checklist sketch could not be built. Sketch corrected.
- Design section checked: the design file is a zip and was read in memory. The first brief's node ids match (32969, 33011, 33030 and others). Added the in-frame app strip (33004) it missed.
- Done-when rewritten: each check names where it runs and a number, and none depends on a part that is not planned (no 'structure test', no 'open link', no 'within a second').
- Dock: sharing value 7 with Browser is a sort-order tie, not a missing slot (B-ui-kit.md fact 21). D2 or B8 fixes it; removed from Notes' own work.
- Recorder deletion confirmed safe and moved to M1. Checker's note kept: the kernel project reference and solution entry stay (os/IntoChat.Kernel/IntoChat.Kernel.csproj:97; IntoChat.slnx:60).
