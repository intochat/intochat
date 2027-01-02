# Memory

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Not usable today. The window opens with three invented memories, a fixed "100%" figure, an Export button that writes nothing and an import box that cannot pick a file. The engine under it is real and tested: chat reads one store on every turn. But no chat, note or call is ever written to that store, and Ino and Calls write to a second store that chat never reads. So hide the window in the first build and delete the second store. Bring Memory back at M2, when chat writes land (C-A4) and the screen is bound to real data (D9). It needs no new engine and no new kit parts.

## What it is for

Memory shows a person what the assistant remembers about them and their work, and lets them correct or remove it.

**Closest known product:** Closest to ChatGPT's "Manage memory" list. Different here: each memory says where it came from (a chat, a meeting, typed by you), and the person and the assistant change the same list through the same verbs.

**The jobs it must do for real:**

1. See and search what the assistant remembers, each item with its date, where it came from and who added it.
2. Forget an item, after one confirmation, so it stops being used in answers.
3. Tell the assistant a rule or preference to always use, and edit it later.

**Why these states:** M1: nothing from chat, notes or calls reaches the store before C-A4 (M2), so the window could only show invented rows or an empty list. Hide it; chat recall keeps running. The plan's D2 says Preview with seeded rows still shown; the rule that nothing fake ships forbids that. M2: Ready once C-A4, C-A5, D9, A6, A8 and the approval loop (C-A1, C-A2) have landed and the screen is rebuilt. If C-A4 or D9 slips, it stays Hidden.

## What is real and what is fake today

**Real**

- Paths are under /Users/jefftilley/Downloads/intocaht-vlad/intochat. Package: software/intochat/memory. Contract: sdk/IntoChat.Sdk.Memory.
- The memory grain saves an item to grain state and returns an id (Internal/BrainMemory.cs:23-72). Whether it survives a restart depends on A6.
- Forget removes the entry and its search pointer and answers true or false (BrainMemory.cs:74-85).
- Chat recall is wired: every turn asks the grain for rules, preferences and matches (software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:86-108).
- Search respects scopes: a shared-room caller cannot read private items (BrainMemory.cs:324-347; Specs/memory.feature:17-20).
- A check refuses a decision, fact, rule, episode or commitment that has neither a quote nor a source (Internal/VerbatimGroundingGate.cs:7-31).
- The source text behind a memory can be read back from storage (BrainMemory.cs:147-185).
- A newer item about the same source replaces the older one in rules and preferences (BrainMemory.cs:31-36, 189-208). The link is saved in the record (MemoryLedgerState.cs:40).
- Google Calendar sync writes meetings into the store chat reads (software/google/calendar/Internal/GoogleCalendarSync.cs:173-194).
- A tested parser reads .ics, calendar.sqlite and plaud.sqlite from bytes (Internal/MeetingArchiveImporter.cs:33-72; tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs:166-200).
- One spec shows a Forget pressed on the screen reaching the grain: it saves its own item, presses Forget, then checks search no longer returns it (Specs/MemorySteps.cs:127-186).
- The screen is marked as an owner surface, so the grain can tell a press in the window from an assistant call (BrainMemoryScreen.cs:72; sdk/IntoChat.Sdk.Identity/Access/Agency.cs:13-41).

**Fake or untrue**

- Three invented memories are seeded on first open and saved into screen state (BrainMemoryScreen.cs:78-98, 116-123). The default selection is the invented id mem-hotkey (:33, :39).
- 'CAS Grounded 100%' and 'Vector Index 384-D' are fixed strings (BrainMemoryScreen.cs:148, 218). The real index width is 256 (Internal/PgVectorHybridStore.cs:22).
- Export writes no file. It only shows 'Exported N CAS-grounded memories to JSON archive.' (BrainMemoryScreen.cs:349-356).
- Forget always says 'Cryptographically tombstoned', even when the grain removed nothing or threw (BrainMemoryScreen.cs:364-393). Nothing cryptographic happens.
- The import box cannot pick a file from the app: Flutter sends the command with no value (ui/lib/runtime/host/control_view_host.dart:227-229), so the screen answers 'Select a file' (:288-295).
- Import with no grain attached reports 'Imported N' and saves nothing (MeetingArchiveImporter.cs:489-492). A unit test leans on that (CalendarAndMemoryImportFacts.cs:247-250).
- Two stores: os.memory and ai.brain-memory are different grains with separate state (BrainMemory.cs:13-15; BrainMemoryCompatibility.cs:6-8). Chat reads only the first.
- Calls and Ino write to the second store (calls/Internal/CallsApplication.cs:175-179; marketplace/Runtime/Shell/Experiences/Ino/ino-router.cs:63). Ino then replies 'Remembered' (:64).
- Chat, Notes and Calls build an 'episode' that nobody receives (chat/Internal/Conversation.cs:580; notes/Internal/NotesRecorder.cs:123; calls/Internal/CallsScreen.cs:797; BrainMemory.cs:290).
- Only two things write to the store chat reads: Calendar sync and the file importer (GoogleCalendarSync.cs:184; MeetingArchiveImporter.cs:477).
- Search and filter on the screen look only at the screen's own copy (BrainMemoryScreen.cs:132-139). On open it asks the grain with a blank query (:403).
- Read from code, not seen live: a blank query gives a zero vector, its scores are dropped, and text match is skipped (PgVectorHybridStore.cs:109; BrainMemory.cs:110). So nothing real loads.
- In the second store, archive import returns 0, person brief returns nothing, neighbours are empty and 'settled turn' does nothing (BrainMemoryCompatibility.cs:32-33, 56-57, 99-100, 115-118).
- Counters mislead: 'recall' is counted on each keystroke (BrainMemoryScreen.cs:337); the screen counts a 'forget' only when the forget failed (:378-381).
- Links between memories and, with no Postgres, search vectors live in process memory and are gone after a restart (Internal/InMemoryZettelGraph.cs:8-10; PgVectorHybridStore.cs:16, 28).
- A row with no source shows the invented path 'storage://local/memory/verbatim.md' (BrainMemoryScreen.cs:408).

## Design frame against the real screen

- How read. Design: design/IntoChat.figcraft opened in memory with unzip -p, document.json, page 4704, frame 11995 'Window/Brain & Memory - Episodic Timeline'. Nothing was extracted.
- How read. Real: the Render code (BrainMemoryScreen.cs:125-273). The running screen was not seen; the live tools answer 401 and were not retried.
- Frame: a title, one subtitle, two buttons (Export Memory, Forget Selected) and three one-line rows (nodes 12002-12018). Code adds 3 metric cards, an import panel, search, 6 chips and a detail pane.
- Frame rows are one line: a title and 'Settings - Verified'. Code rows are bordered panels with a heading, two badges, an excerpt, a raw storage path and an Inspect button (:180-195).
- Frame has no search and no detail pane; code has both (:155-161, 203-223). The frame is too thin to be the target and the code is too heavy.
- Frame draws its own Windows title bar with minimise, maximise, close (nodes 11996-12000) at 1280 x 760. Code asks for the Inspector role (:73), 940 x 660 (ui/lib/runtime/window/window_spec.dart:42-49).
- Titles: frame says 'DigitalBrain Memory Inspector' and 'sovereign local vault'; code says 'Brain Memory Inspector' (:256). The design rules ask for the plain word 'Memory' (design/DESIGN.md:55).
- Frame shows 'Verified' on every row. The stored record has no such field (Internal/MemoryLedgerState.cs:30-40).
- Both keep 'Export Memory'. No export code exists behind it (BrainMemoryScreen.cs:349-356).
- Both show invented sample memories. The frame's three (hotkey, ArtCraft, Spaces) differ from the code's three (:78-98).

## Target screen at M2

```text
+------------------------------------------------------------------------+
| [ Search memory                                  ]       [ Remember ]  |
| (All) (Rules) (Preferences) (Chats) (Meetings)                         |
+-------------------------------------+----------------------------------+
| Always used                         | Prefers short replies            |
|   Answer in Russian when I write .. |                                  |
|     Rule - 2 Jan - typed here       | Keep replies short unless I ask  |
| > Prefers short replies             | for detail.                      |
|     Preference - 28 Dec - from chat |                                  |
|                                     | Kind       Preference            |
| Recalled when relevant              | Added      28 Dec 2026           |
|   Pricing call with Anna            | From       Chat "Setup"          |
|     Meeting - 19 Dec - Calendar     | Added by   Assistant             |
|   Cluster setup                     |                                  |
|     Chat - 17 Dec - Chat            | [ Edit ]  [ Forget ]             |
|   [ Show 50 more ]                  |                                  |
+-------------------------------------+----------------------------------+
 Title bar: "Memory". Inspector window 940 x 660, minimum 720 x 520.
 Empty: "Nothing remembered yet" + [ Remember ]. Error: banner, Try again.
 Forget opens a dialog: "Forget this memory?"  [ Cancel ] [ Forget ]
```

- Built only from controls that exist in sdk/IntoChat.Sdk.UI/Controls: Column, Row, SearchBox, Button, FilterChipBar, SplitPane, ListItem, Text, PropertyGrid, TextArea, SegmentedControl, ContentDialog, EmptyState, Banner.
- Page frame: a root Column inside B4's padding and width cap. No heading block, no subtitle, no metric cards. The native title bar carries the name.
- One toolbar row: a SearchBox that searches on Enter, and the only Primary button, Remember. Needs B3 so the box fills the line; this row is on B3's list (BrainMemoryScreen.cs:153).
- Filter row: the existing FilterChipBar (Controls/Inputs.cs:212). Chips come from the kinds the grain holds, so no chip is ever empty. No counts.
- List, left side of a SplitPane, in two groups. 'Always used' holds rules and preferences, which go into every turn (BrainMemory.cs:194-208). 'Recalled when relevant' holds the rest.
- Row: a ListItem (Controls/Display.cs:60) with a title and one line: kind, date, where it came from. No border per row, no badges, no button per row. Click selects.
- 50 rows per page and a 'Show 50 more' button. There is no virtual list control in the kit; do not invent one.
- Detail, right side: title, full text, a PropertyGrid with Kind, Added, From and Added by, then Edit (Secondary) and Forget (DangerSecondary).
- Remember and Edit use the detail pane: a kind picker (SegmentedControl: Rule, Preference, Fact), a TextArea, Save and Cancel. Edit is offered for those three kinds only.
- Forget opens a ContentDialog, as thread delete does in C-C5: 'Forget this memory? It is removed from recall. The original chat or file stays.'
- States: EmptyState 'Nothing remembered yet' with Remember; a Banner with 'Try again' when the grain cannot be read. No success pill after normal actions.
- An agent's change shows by itself: the screen subscribes to the grain while a window is open, as ChatScreen does (chat/Internal/ChatScreen.cs:195-199, 748-776). No new kit helper.
- Control keys are stable and named: memory.search, memory.filter, memory.row.{id}, memory.remember, memory.edit, memory.save, memory.forget, memory.forget.confirm.
- Never on screen: ids, storage paths, scope names, vector sizes. Check the SplitPane at the 720 x 520 minimum in B2's goldens before calling it Ready.

## Changes a person will notice

- Remove all seeded items. A new person sees the empty state, not someone else's hotkey preference.
- One primary action. Today two Primary buttons can show at once: 'Connect Google Calendar' and 'Selected' (BrainMemoryScreen.cs:194, 238).
- One Forget, in the detail pane, behind a confirmation. Today there are two and neither asks (BrainMemoryScreen.cs:174, 220).
- Forget must show an error and keep the row when it fails. Today it hides the row and claims success (BrainMemoryScreen.cs:373-393).
- Search must ask the grain. Today it filters the screen's own copy on every keystroke (BrainMemoryScreen.cs:132-139, 161).
- Replace a bordered card per memory inside a framed split (BrainMemoryScreen.cs:180-195, 267-270) with plain rows and one divider before the detail pane.
- Remove the badges on each row, including the raw storage path and 'Scope: owner' (BrainMemoryScreen.cs:188-189, 193).
- Remove the technical rows: Memory ID, Scope, StorageRef CAS Citation, Vector Index (BrainMemoryScreen.cs:214-218).
- Show where each memory came from and who added it: you, the Assistant, or an app that saved it automatically.
- Say which memories are always used and which are only recalled when relevant. Today nothing explains why a rule differs from a meeting.
- Move 'Connect Google Calendar' out of this window (BrainMemoryScreen.cs:233-238). Sign-in already lives in Settings (settings/Internal/Panes/ConnectionsScreen.cs:128-130).
- Replace the green 'done' pill used for every message, failures included (BrainMemoryScreen.cs:262-265), with a banner only when something went wrong.
- Chats, meetings and calls are read-only here. Only rules, preferences and facts can be edited.

**Wording**

- 'Brain Memory' and 'Brain Memory Inspector' (BrainMemoryScreen.cs:73, 111, 256, 272) -> 'Memory'
- 'Episodic memory timeline with verbatim StorageRef citations, semantic recall, and cryptographic tombstones.' (:256) -> no subtitle
- 'Semantic Recall' and 'Search episodic memories, rules, or StorageRef URIs...' (:157, 160) -> 'Search memory'
- 'Standing Rules' -> 'Rules'; 'Episodes' -> 'Chats' (:168, 170)
- 'Forget Selected' and 'Forget Selected (Tombstone)' (:174, 220) -> 'Forget'
- 'Cryptographically tombstoned memory {id}.' (:392) -> 'Removed from recall. The original chat or file was not deleted.'
- 'Verbatim Grounding Inspector' (:222-223) -> the memory's own title
- 'StorageRef CAS Citation' (:217) -> 'From'; 'Scope: owner' (:189) -> removed
- 'No active memories match the current filter.' (:200) -> 'No memories match. Clear the search.'
- (new) empty state -> 'Nothing remembered yet' / 'Memory fills as you chat. You can also add a rule here.'
- (new) load error -> 'Memory could not be loaded. Nothing was changed.' with 'Try again'
- Bundle description 'DigitalBrain Memory Inspector with verbatim StorageRef CAS citations...' (:108) -> 'See, correct and remove what the assistant remembers about you.'
- Package title 'IntoChat Memory' and description 'Scoped AI cognitive memory referencing...' (MemorySoftware.cs:26-27) -> 'Memory' / 'What the assistant remembers about you.'
- Settings 'Brain Memory & Grounding' / 'Require Verbatim Grounding' (Internal/MemorySettingsContributor.cs:9, 13) -> row removed
- Ino reply 'Remembered standing rule: ...' (ino-router.cs:64) -> removed at M1; at M2 the Assistant confirms in its own words after memory_remember succeeds
- For C and D11 to change: 'Brain Memory' in Settings (ConnectionsScreen.cs:122; SettingsWorkspaceAndSystemPanes.cs:89) and Marketplace (MarketplaceStoreCatalog.cs:447, 677) -> 'Memory'

## How an agent uses it

**Today**

- The memory package registers no tool contributor (software/intochat/memory/MemorySoftware.cs:47-62).
- The in-app Assistant reads memory by itself on every turn (MemoryContextProvider.cs:86). It has no tool to list, add, change or forget.
- Its generic 'call any service' function exists but only a spec builds it (assistant/Specs/V110ToolSchemaAndRoutingFacts.cs:31-32). C-A3a deletes it.
- Outside agents on the kernel's MCP endpoint have neurons_call, screen_read and screen_act (os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurfaceTools.cs:8; os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:31-32).
- A report in the repo says neurons_call reached os.memory and failed on ai.brain-memory (docs/reports/pgx-cluster-400-e2e-benchmark-report.md:101). Not re-run.
- IMemory methods carry no access marks (sdk/IntoChat.Sdk.Memory/IMemory.cs:92-105). A forget through that path asks nobody.
- The screen lists one operation, 'open' (BrainMemoryScreen.cs:109-112). Driven through screen_act, Forget reports success whatever happened (:364-393).
- No write tells an open screen anything: the grain saves with an empty signal list (BrainMemory.cs:56, 81).
- The stored record has no author and no source app (Internal/MemoryLedgerState.cs:30-40).

**Target tools**

- memory_list({kind?, cursor?, limit<=50}) -> {kind:'memory.list', items:[{id,type,title,createdAt,source,createdBy}], nextCursor}. No approval. Calls IMemory.ListAsync.
- memory_search({query, kind?, limit<=50}) -> the same list with a short snippet per item, no full text. No approval. Calls IMemory.SearchAsync. The only cross-app search.
- memory_read({id, maxChars?}) -> {kind:'memory.item', id, type, title, text, createdAt, source, createdBy}. No approval. Calls IMemory.ReadAsync.
- memory_remember({text, type:'preference'|'fact'}) -> memory.item. No approval. Built by C-A4; the person's sentence is stored as the quote. Calls IMemory.RememberAsync.
- memory_update({id, text}) -> memory.item. Asks first (overwrite). Rules, preferences and facts only; other kinds answer invalid_argument. Calls IMemory.UpdateAsync.
- memory_delete({id}) -> {kind:'memory.deleted', id}. Asks first. Calls IMemory.ForgetAsync, the verb the screen's Forget calls, on the same grain (key 'main').

**Example**

Person: "What do you remember about how I like answers? Forget the one about bullet points."
1. memory_list({kind:'preference'}) -> 3 items. The Assistant answers from their titles.
2. memory_delete({id}) -> the chat shows an approval card with Allow once and Deny (C-A1). Nothing is removed yet.
3. The person presses Allow once. The grain forgets the item and tells the open Memory window; the row disappears without a click. The Assistant says "Removed from recall."
4. The next turn's memory block no longer contains that preference.

## Speed and load

- Every save rewrites the whole store (BrainMemory.cs:50-56). C-A4 caps stored chat items; G2a adds one save for many items. Use that for imports and calendar sync too.
- Full text goes into the prompt: a hit's snippet is the whole stored body (BrainMemory.cs:363-372; MemoryContextProvider.cs:98-105). C-A4 items 2 and 4 cap it. No new writer before that.
- Text is stored twice, as body and as quote (MeetingArchiveImporter.cs:481-484; GoogleCalendarSync.cs:189-191). Keep a short quote, or the source reference alone.
- The screen keeps every item's full text in saved screen state (BrainMemoryScreen.cs:34, 326-331). The new screen keeps none; a row sends a title and one line.
- Search saves screen state on every keystroke (BrainMemoryScreen.cs:161, 338). Search on Enter. The only view limit in code is 2 MB (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16).
- Each chat turn walks every entry three times, then scans all text (BrainMemory.cs:189-208, 112-123). Keep rule and preference ids in a small index in state.
- Search returns replaced versions beside new ones (BrainMemory.cs:98-123); only the rules path filters them (:189-192). Filter them in Search and List.
- With no Postgres, vectors are gone after a restart (PgVectorHybridStore.cs:28). A8 rebuilds them in the background; C-A5 gives word-overlap search meanwhile.
- The fallback word hash changes on every process start (PgVectorHybridStore.cs:150), so old and new vectors do not match. C-A5 fixes or removes it.
- File import reads the whole file into RAM before checking its size (MeetingArchiveImporter.cs:92, then :40). Check size first when import returns.

## Work

**For M1**

1. Declare the screen Hidden (D1's Stage) instead of D2's Preview: software/intochat/memory/Internal/BrainMemoryScreen.cs:73. D1a then refuses every way of opening it.
2. Remove Chat's two 'Import meeting history' buttons that open this window (ChatScreen.cs:1032-1037, 1206-1211), under D2a, agreed with C. Tests that assert them are listed under delete_with.
3. Take 'memory' out of the shared lists for M1: D2's expected tile list (D-honest-apps.md:263) and tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:14.
4. Stop the false 'Remembered standing rule' reply: remove the rule branch in marketplace/Runtime/Shell/Experiences/Ino/ino-router.cs:61-66. It saves to a store chat never reads.
5. Remove the Calls write of whole transcripts into that same unread store (calls/Internal/CallsApplication.cs:140, 162-188, 371, 397). C-A4 item 8 adds the real write at M2.
6. Then delete the second store (IBrainMemory, BrainMemoryCompatibility) with the tests listed under delete_with. Do it before A6 makes data durable, so nothing has to be copied.
7. Delete the dead code listed under delete_now. Each item was searched for in software, sdk, os, tests and ui.
8. Delete the Settings row 'Require Verbatim Grounding'. The check itself stays on by default (Contracts/MemoryOptions.cs:16).
9. Leave chat recall alone: each turn still reads rules, preferences and matches (assistant/Internal/Context/MemoryContextProvider.cs:86). M1 does not edit BrainMemory.cs.
10. Put the Memory screen on D4's allow-list with the reason 'screen is Hidden'. Its untrue strings go with the M2 rewrite.

**For M2**

1. First the existing steps, in the agreed order on BrainMemory.cs: C-A4 (chat writes, memory_remember, source field, forget by source, cap), C-A5 (recall after restart), then D9.
2. Inside D9, add the list read in G2a's shape plus a cursor, so there is one listing path: IMemory.ListAsync. File: sdk/IntoChat.Sdk.Memory/IMemory.cs.
3. Same file: add ReadAsync(id), UpdateAsync(id, text), and Subscribe/Unsubscribe with a small observer interface. MemoryHit gains source and createdBy on the next free ids.
4. Internal/MemoryLedgerState.cs: MemoryRecord gains CreatedBy. Internal/BrainMemory.cs sets it from the caller: a press in the Memory window is the person, anything else the assistant.
5. BrainMemory.cs: Update re-runs the source check, rebuilds the vector and fixes the by-source index. List and Search skip replaced versions. Observers are told after every save.
6. Rewrite Internal/BrainMemoryScreen.cs as list plus detail on existing controls. State holds only search text, kind, selected id, draft text and pending forget. New state name.
7. Screen actions: Remember (rule, preference or fact), Edit, and Forget behind a confirm dialog as C-C5 does. A failed forget shows a banner and keeps the row.
8. The screen subscribes to the grain while a window is open, the way ChatScreen follows Conversation, and re-reads its list on each change. D9's Refresh stays as the manual path.
9. Internal/MemoryToolContributor.cs (C-A4 creates it): add memory_list, memory_search, memory_read, memory_update, memory_delete. Approval flag on update and delete.
10. Rename to 'Memory' (BrainMemoryScreen.cs:73, 108, 111; MemorySoftware.cs:26-27) and apply copy_fixes.
11. Specs in software/intochat/memory/Specs: list, search, confirm then forget, failed forget, open screen updates after a grain write. The approval scenario goes in the C-A0a host.
12. Tests: update CalendarAndMemoryImportFacts.cs:229-254 and the IMemory fake at :412-435; replace ui/test/data_studio_and_memory_v5_test.dart:103-150 with a B1 fixture and B2 goldens.
13. Set the stage to Ready, put 'memory' back in the two shared lists, and add it to the Assistant's screen list (C-A3b option).
14. Last, and only if B13 has landed: one person-only 'Import meetings' button using B13's file dialog and MeetingArchiveImporter.ImportBytesAsync. Then delete the path import.

**Later**

- 'Open in Chat' or 'Open in Calendar' from a memory. Needs opening an app at an item; a button intent carries one app id only (sdk/IntoChat.Sdk.UI/Controls/Actions.cs:21-29).
- Workstream G's 'Verified' chip and 'Add to pack draft' action on this screen (G6), after D9.
- A forget that also removes the link-graph entry. The graph contract has no delete today (sdk/IntoChat.Sdk.Memory/IMemory.cs:75-81).
- One saved row per memory instead of one document for all, if counts outgrow C-A4's cap.
- Keyboard: arrows, Enter, Delete, a shortcut for Remember. The kit has no screen-level shortcuts today.
- Search while typing, once the Flutter text box has a typing delay. Only a 150 ms reload delay exists (ui/lib/runtime/host/screen_view_model.dart:172).
- Export to a real file through B13's save dialog. Date-range search. A person-only 'forget everything'.
- Decide the link graph: wire the durable RelateGraph (software/relatedb/relate/Internal/RelateGraph.cs:22-26) or drop it. Today the in-process one is used (MemorySoftware.cs:57).
- Rename the vector384 parameters (IMemory.cs:86-87) once D3a has deleted Qdrant, the only other user (software/qdrant/qdrant/Internal/QdrantIndex.cs:28-53).
- Shared-room, app and pack scopes in this window. Private memory only until then.

## What gets deleted

**Safe to delete in M1**

- sdk/IntoChat.Sdk.Memory/IMemoryStore.cs and MemorySignals.cs (whole files) with MemoryContractsJsonContext.cs:14-22. No user in software, sdk, os, tests, ui; nothing emits the signals.
- Internal/LatticeMemoryScopeAuthorizer.cs, sdk IMemoryScopeAuthorizer.cs, MemorySoftware.cs:52 and MemoryContractsJsonContext.cs:13. Registered, never asked for; CanWriteAsync always says yes.
- Internal/MemoryLedgerState.cs:18-26 FindAuthorized. No caller anywhere.
- Contracts/MemoryOptions.cs:8-9 DefaultSearchLimit and :14 StorageDirectory. Never read. Keep :11-12 MaxTurnSummaryLength: C-A4 uses it as the body cap.
- Internal/MemorySettingsContributor.cs with MemorySoftware.cs:61, its only user. The option it showed stays (MemoryOptions.cs:16, read at BrainMemory.cs:26).
- marketplace/Runtime/Shell/Experiences/Ino/ino-memory-import.cs: already retired and never mounted (Skills/EmbeddedScriptReader.cs:14-27). Keep its id in the retired list so old installs unmount it.

**Delete only together with its replacement**

- sdk IBrainMemory.cs, Internal/BrainMemoryCompatibility.cs, sdk MemoryScopedAttribute.cs, the entry at MemorySoftware.cs:33 and MemoryContractsJsonContext.cs:8-12: once the Ino and Calls callers are gone (M1).
- Same change rewrites tests that use IBrainMemory as their sample: tests/IntoChat.Tests.Unit/Sandbox/AuthorityMetadataParityFacts.cs:67, 80-83 and AppTokenScopingFacts.cs:64, 80-82, 140-147, 177.
- Same change: the E2E script that calls it (tests/IntoChat.Tests.E2E/Kernel/McpScreenUserJourneysFacts.cs:110-114), IntoChat.Sdk.Memory.csproj:8, and docs/specs/assistant-and-memory.md:14, 24, 39 (A15).
- MemoryLedgerState.cs:15-16 WorkingNotes: with the second store. Working notes do save and read back (BrainMemoryCompatibility.cs:87-97) but nothing calls them. No replacement.
- CallMemoryIndexer (calls/Internal/CallsApplication.cs:162-188) and its registration (calls/Software.cs:82): with the spec line that asserts it (calls/Specs/Wave6CallsAndTalkFacts.cs:58). Agree with D5.
- Chat's two import buttons (ChatScreen.cs:1032-1037, 1206-1211): with CalendarAndMemoryImportFacts.cs:264 and ui/test/calendar_and_memory_import_test.dart:59-74, 100.
- BrainMemoryScreen.cs seeds, metric cards, Export, import panel, fake detail rows, tombstone list (:33-39, 54-55, 60-64, 78-98, 116-123, 144-151, 214-218, 225-252, 281-332, 349-356, 408): with the M2 rewrite (D9).
- BrainMemoryScreen.cs:370, 399 second grain key 'default': with Specs/MemorySteps.cs:36 moved to IMemory.DefaultKey. The spec harness defaults to 'default' (sdk/IntoChat.Testing/SoftwareTestHarness.cs:153).
- Specs/memory.feature:28-31, MemorySteps.cs:127-186 and the generated memory.feature.cs: replaced, not dropped, by the new screen specs. It is the only proof that a screen forget reaches the grain.
- CalendarAndMemoryImportFacts.cs:229-254 (asserts the import panel) and ui/test/data_studio_and_memory_v5_test.dart:103-150 (metric-card fixture): with the M2 rewrite.
- MeetingArchiveImporter.cs:74-94 path import: after CalendarAndMemoryImportFacts.cs:184, 192, 200 move to the bytes call and the screen stops using it (BrainMemoryScreen.cs:299).
- MeetingArchiveImporter.cs:489-492 'no grain' success branch and the never-set counter (:470): with the test that leans on it (CalendarAndMemoryImportFacts.cs:247-250).
- BrainMemory.cs:264-322, three handlers with no caller: C-A4 item 9 deletes them. Listed so nobody deletes them twice.

## Done when

1. M1: a catalog test on a default device lists no Memory tile, and a view read and window_open for 'memory' both answer 'not available' (D1 and D1a tests, with memory added).
2. M1: git grep finds no IBrainMemory, no 'ai.brain-memory' and no 'Remembered standing rule' in software, sdk, os or tests. Release build and architecture tests pass.
3. M2 spec: on a fresh brain the screen shows 'Nothing remembered yet' and no rows. git grep finds no DefaultEpisodes and no mem-hotkey.
4. M2 spec: with the screen subscribed, one RememberAsync on the grain raises the screen's view generation and the new view holds the title. No screen command is sent.
5. M2 spec: Forget on the screen opens a dialog. Confirming removes the row and the item from SearchAsync. When the grain answers false, a banner shows and the row stays.
6. M2, in the C-A0a host: memory_delete stops at an approval card and ListAsync still returns the item. After Allow once by the owner in person, ListAsync and GetContextAsync no longer have it.
7. M2 spec: memory_remember then memory_list returns the item with createdBy 'assistant'. The same text saved with the screen's Remember returns createdBy 'person'.
8. M2, by hand on a packaged Mac build (C-V1): remember a preference, restart the app, the row is still listed and a one-word search finds it.

## Depends on

**Steps of the existing plan**

- D1, D1a: the Hidden stage and the refusal of every way to open a hidden screen (M1).
- D2, D2a: memory joins the hidden list; Chat's two buttons that open it are removed (M1).
- D4 and B11: the copy scanner. Memory is allow-listed as Hidden at M1 and must pass clean at M2.
- D5: the Calls cleanup, where removing the dead transcript write belongs.
- A6: saved through grain state. Without it every memory is lost on restart.
- C-A4: the only step that makes chat write to memory. Also memory_remember, the source field, forget by source, the cap and quoted recall.
- C-A5 and A8: search that works with no model and after a restart; the index rebuilt from the saved ledger. E2 gives C-A5 the unique brain id.
- D9: binds the screen (real list, real search, truthful Forget, Export gone, Ready). This brief's redesign rides on it.
- G2a: ListAsync and RememberManyAsync. D9 should add the list in this shape so there is one listing path.
- C-A0a, C-A1, C-A2: the approval loop and the approval flag, before memory_delete and memory_update ship.
- C-A3b, C-A3c: generic screen read and act. Memory joins the screen list only after D9.
- B3 row default and B4 page frame for the toolbar row and page width; B1 and B2 for the fixture and goldens at 720 x 520 and 940 x 660.
- B13 pick-file control: only for the 'Import meetings' button.

**Where the existing plan already covers this app, and where this brief differs**

- D2 marks Memory 'Preview' at M1 with seeded rows still shown (D-honest-apps.md:248). This brief disagrees: Hidden at M1, because nothing fake may ship.
- D9 covers seeds, real search, a recent list, truthful Forget, Export removal and Ready. This brief adds the layout, Remember, Edit, confirm before Forget, paging and live update.
- D9 says nothing about the import panel and B only asks to reword it (B-ui-kit.md:660). This brief removes it until B13 can hand the screen real bytes.
- C-A4 covers chat, notes and calls writes, memory_remember and the three dead handlers. This brief adds five typed tools and keeps C-A4's name instead of memory_create.
- C-A4 item 8 names CallsScreen.cs:797 only. It misses the second writer, CallMemoryIndexer, which saves whole transcripts to the unread store. This brief removes it at M1.
- No step in A to H mentions IBrainMemory or the second store. This brief deletes it at M1, with no data copy.
- DESIGN.md 6.9 orders the edits to BrainMemory.cs: C-A4, C-A5, D9, A8, G2a. This brief's verbs, author field and observer go inside D9, not as a sixth editor.
- DESIGN.md section 11 says one app calls another by typed contract, not by signal. So the first brief's 'deliver EpisodeCaptured' and 'memory.changed signal' are dropped.
- C-A1 offers 'Allow once' and 'Deny' only. The first brief's 'Allow for session / Always allow' is dropped; a standing approval is C-A1a, wave 3.
- D14 deletes only settings rows nobody reads. Memory's row is read (BrainMemory.cs:26), so D14 would keep it. This brief removes the row and leaves the check on.
- G6 later adds a 'Verified' chip and 'Add to pack draft' here. The chip row and the detail pane's button row are where they go.
- D12 keeps Data Studio and DevTools as developer views. By the cross-app ruling, what a person sees of memory is this window only.

**Shared work no step covers yet**

- A shared 'who acted' value (person or assistant) for saved records and tool results. Only Tasks has a private version, and it stores the account, not the kind (tasks/Internal/TaskLedger.cs:142, 216).
- One result and error shape for typed tools (list, item, deleted; not_found, invalid_argument, not_allowed). Today a contributor returns free text (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19).
- Who asks the person when an outside agent on the MCP endpoint calls IMemory.ForgetAsync through neurons_call. C leaves that endpoint to E (C-core-loop.md:590); no E step names it.
- Opening an app at a given item, for 'Open in Chat' from a memory. A button intent carries one app id only (sdk/IntoChat.Sdk.UI/Controls/Actions.cs:21-29). Needed only for Later.
- A redrawn design frame for this screen. FigCraft frame 11995 shows the old one; B9a and B10 align colours and export pictures of what exists, they do not redraw.

## Size and risks

M1 is small: one stage value, two writers removed, the second store and dead SDK types deleted, about eight test files touched. M2 on top of D9 and C-A4 (both already sized M in the plan) adds three contract verbs, the author field, the observer, five tools, a screen rewrite and new specs. That makes the package's own work L. Counted together with the shared steps it waits on (A6, A8, C-A1, C-A2, C-A4, C-A5, B3, B4) it is XL, as the checker said.

- If C-A4 or D9 slips past M2, Memory stays Hidden. Do not ship the window on calendar data alone.
- At M1 Google Calendar sync still writes meetings into recall (GoogleCalendarSync.cs:184) while the window is hidden. A person cannot see or forget them until M2. Owner: accept, or switch that write off.
- Forget is not erasure. The link graph keeps the title and summary, chat transcripts stay in storage (Conversation.cs:568-577). The copy must say 'Removed from recall', as D9 says.
- Injection: a preference saved by the Assistant goes into every later prompt (BrainMemory.cs:202-228). Rows show 'Added by Assistant'; consider asking first in turns that read outside content.
- An outside agent on the MCP endpoint can forget a memory with no prompt through neurons_call. The typed tool's approval does not cover that door.
- All memories sit in one saved document; each save rewrites it (BrainMemory.cs:56). C-A4 caps chat items only. Meetings and imports are not capped.
- BrainMemory.cs already has five planned editors from four workstreams. This brief adds more to the same file; land it inside D9 or merges will collide.
- The source check needs a quote for rules and facts (VerbatimGroundingGate.cs:7-14, 24-30). Remember and Update must pass the person's text as the quote or the save throws.
- Changing ino-router.cs changes the hash of a shipped script that is mounted with consent (marketplace/Runtime/Shell/ShippedInoBehaviorSeeder.cs:58-62). Test the upgrade path.
- If B13 is late, the 698-line importer has no caller in the app. Owner decides then: keep it waiting or delete it.
- There is no approved design for the target layout, and the live screen and FigCraft were not seen (401). The sketch needs the owner's yes before the rewrite starts.
- Serializer ids on MemoryRecord, MemoryHit and the screen state must be reserved and never reused, or saved state will not load.

## What the check changed

- Verdict changed from 'ship reduced' to Hidden at M1 and Ready at M2. The checker was right that the first brief leaned on ten things that do not exist.
- Removed every invented kit part (Page, Toolbar, Inspector, Section, VirtualList, Form, FieldRow, InlineStatus, ContentState, Layout.Wrap). The layout now uses only controls that exist in the kit.
- Live update no longer needs a new 'Follow' helper or a signal. It copies the observer pattern ChatScreen already uses with Conversation.
- Dropped 'deliver EpisodeCaptured to memory'. C-A4 owns chat, notes and calls writes by direct contract call; the brief only names the Calls writer C-A4 missed.
- Dropped the one-time data copy. The second store's two writers are removed at M1, before data is durable (A6), so there is nothing to copy.
- Tools: memory_create became C-A4's memory_remember; memory_update now asks first; 'Always allow' and the /mcp/memory check are gone; results use createdBy and the shared kinds.
- Fixed wrong claims: the screen spec does test a real forget; working notes are not a stub; TaskLedger stores the account, not 'Assistant'; the 256 KB budget is not in code (2 MB is).
- One checker point was itself wrong: the 'default' grain key is not safe to delete. The spec harness uses that key, so the fallback is what makes the forget spec pass today.
- Deletions made safe: IBrainMemory's three test files are listed; the path import waits for its tests; MaxTurnSummaryLength is kept for C-A4; JSON context lines go in the same change.
- Storage wording: no Postgres assumption. Memory is saved through grain state (A6); the vector and graph caches are rebuilt by A8.
- Moved out of M2 to Later: 'Open in app' links, keyboard shortcuts, search while typing, export, other scopes. File import is last in M2 and only if B13 exists.
- done_when rewritten so each line can be run: grain-to-screen timing instead of 'within 1 second of a sentence', no Always allow, no checks that test other workstreams.
