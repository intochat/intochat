# Tasks

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Nobody could rely on Tasks today. The window keeps its own copy of the list and calls the saved list only when you add a task (TasksScreen.cs:44, :364), so a task the Assistant adds never shows and a task you tick stays open for the Assistant. Part of what you see is made up: a welcome task that comes back whenever the list is empty, a made-up subtask on every new task, four fixed developer tags, and a 'Created' message even when the save failed (TasksScreen.cs:102-112, :375, :163-166, :367-376). You cannot edit or delete a task, or answer a question the Assistant asked. The saved list behind the window is real and small, but no test calls the four Assistant tools, and an open note on the design page by the file's author ('You') says 'looks ok, but unusable'.

## What it is for

Tasks is one to-do list that the person and the Assistant both read and write, so work agreed in chat is tracked in one place.

**Closest known product:** Closest to Apple Reminders or Things: a plain list with a detail pane. What is different: the Assistant writes to the same list from chat, and can leave a two-choice question on a task that only the person can answer.

**The jobs it must do for real:**

1. Keep a to-do list: add, edit, tick off, reopen, delete and find a task.
2. Share that list with the Assistant: it adds and updates tasks from chat, and an open Tasks window shows the change without a reload.
3. Answer a question the Assistant left on a task. Only the person can answer; the task then moves on.

**Why these states:** M1 Hidden: until the window reads the saved list it can only show demo rows and a private copy, and nothing fake may ship. The plan's step D2 marks it Preview instead; this brief disagrees, because a Preview tile would still open a seeded task and made-up subtasks. In M1 the Assistant can still add, list and update tasks from chat, since those tools reach the real saved list. M2 Ready: one rewrite of the screen (D6, D6a and the new layout together) reads and writes the saved list, and tasks are saved through grain state (A6). If the approval steps (C-A1, C-A2) slip, Tasks is still Ready, without a delete tool. If D6a fails, it is still Ready, without questions.

## What is real and what is fake today

**Real**

- TaskLedger keeps tasks in grain state with a running id, title, notes, tag, status and times (TaskLedger.cs:23-51, :101-105).
- Create, change status, ask, answer and attach each save and emit tasks.changed (TaskLedger.cs:150, :169, :187-190, :212, :254).
- Answering a question is refused unless the caller has person-only authority (TaskLedger.cs:200-205). A spec covers the refusal (tasks.feature:6-7).
- The spec reloads the list after the grain shuts down, on in-memory test storage only (tasks.feature:8-9; SoftwareSiloConfigurator.cs:30-31). A real restart depends on A6.
- Four tools are registered and call the saved list in code: tasks_list, tasks_create, tasks_transition, tasks_ask (TasksToolContributor.cs:15-34, :39-42). No test calls them.
- The Assistant picks up contributed tools (CapabilityRoutingContextProvider.cs:249-255).
- Adding a task in the window calls the saved list's CreateAsync (TasksScreen.cs:364). It is the only call the window makes to it.
- Delegate calls a real orchestrator when one can be resolved (TasksScreen.cs:419-429).

**Fake or untrue**

- The window stores its own list in screen state (TasksScreen.cs:44) and never reads the saved list. Tasks the Assistant adds never show.
- Tick, status buttons and subtask ticks change only the window's copy (TasksScreen.cs:379-409). The Assistant never learns a task is done.
- If the save fails, the window invents an id, counts the task as created and shows 'Created' (TasksScreen.cs:367-376).
- A welcome task is seeded again whenever the list is empty (TasksScreen.cs:102-112, :133-136, :141).
- Every new task gets a made-up subtask, 'Define acceptance criteria' (TasksScreen.cs:375). The saved record has no subtasks (ITasks.cs:34-50).
- Tags are four fixed developer words: UI v5, Kernel, Security, AI (TasksScreen.cs:42, :163-166, :184-187).
- Delegate marks the task 'in progress' only in the window's copy and the run never reports back (TasksScreen.cs:436-440). With nothing to call, it invents a run id (:431-434).
- No control answers a question. No control and no contract verb edits or deletes a task (ITasks.cs:65-105).
- At the limit the oldest task is dropped without a word (TaskLedger.cs:46-48).
- tasks_ask makes up the answers 'Approve' and 'Decline' when none are given (TasksToolContributor.cs:95-97).
- The approval flag on tools is declared and never read (ISoftwareToolContributor.cs:8; CapabilityRoutingContextProvider.cs:249-255, :520).
- The manifest names a script and an alias that do not exist, and the wrong isolation (package.manifest.json:9, :15, :20).
- The only screen spec passes on a failed save: it checks a counter the failure path also raises (TasksSteps.cs:152; TasksScreen.cs:371).
- The Marketplace card promises 'Kanban' and 'owner approval' (MarketplaceStoreCatalog.cs:456, :463-464). Two version numbers exist: 1.6.0 and 1.0.0.

## Design frame against the real screen

- How read: design from the committed file design/IntoChat.figcraft (page 4634, frames 32970 light, 33200 dark). Code from TasksScreen.cs. No running screen was seen.
- Frame has a 240 px sidebar: Quick Task, Today 4, Inbox 7, Upcoming 12, Completed 38 (node 32986). Code has no sidebar; it has My Day and Kanban tabs (TasksScreen.cs:190-197).
- Frame row: a circle, a title and one badge such as 'P1 · Due Today' (nodes 33068-33091). Code row: checkbox, two badges, a status pill and a Details button (TasksScreen.cs:244-248).
- Frame has no Kanban, drawer, tag chips, subtasks or search. Code has all five.
- Frame puts the add field at the bottom with 'Enter' (node 33058). Code puts it on top with a tag picker and an '+ Add Task' button (TasksScreen.cs:150-169).
- Frame title is the date at 28 px with a filter line 'All (4) · P1 High · Ino Delegated' (nodes 33078, 33079). Code shows 'Tasks', a long subtitle and a done pill (TasksScreen.cs:204-205).
- Frame shows priority, due dates, Upcoming and a 'completed today' count (nodes 33063, 33066, 33089). The saved record has no date or priority (ITasks.cs:34-50).
- Frame draws its own title bar with window buttons and uses 11 px text (nodes 32981, 33060). The plan keeps the native title bar (DESIGN.md section 11) and sets a type floor (B5).
- Frame sample text is developer talk and says 'Ino' and '@ino' (nodes 33072, 33079-33088). The app now says 'Assistant'.
- The page name says 'Tasks (5 States)'. Only one state is drawn, in light and dark. No empty, loading, error or question state.
- An open note by the file's author ('You') on this page says 'looks ok, but unusable' and asks for create, search, tags and task details. Agent replies say fixed; the committed frame shows none of it.

## Target screen at M2

```text
Tasks window. Native title bar only; no second header.
+---------------+------------------------------+-------------------------+
| [Search     ] | [Add a task      ] [Refresh] | Book flights            |
|               |                              |                         |
| To do      6  | Send Q3 invoice          [v] | Title  [Book flights  ] |
| Needs you  1  |   finance                    | Notes  [Berlin, 14 Jan] |
| Done      38  | Book flights             [v] | Tag    [travel        ] |
|               |   travel - Needs your answer | Status [To do       v]  |
|               | Draft launch post        [v] | [Save]                  |
|               |   In progress                |                         |
|               | Renew domain             [v] | Question                |
|               |   Failed: card declined      | Which airline?          |
|               | Call the accountant      [v] | [KLM]  [Lufthansa]      |
|               |                              |                         |
|               | [Show 100 more]              | Added 2 Jan             |
|               |                              | [Delete task]           |
+---------------+------------------------------+-------------------------+
 sidebar          list                           detail pane
 NavigationView   MasterDetail, ListItem rows    MasterDetail detail
[v] on a row marks the task done or reopens it.
Empty list:  "No tasks yet" / "Add one above or ask the Assistant."
Load error:  "Tasks did not load. Nothing was changed." [Try again]
Nothing selected: the detail pane says "Pick a task to see its details."
```

- Page frame: the root is a NavigationView. The host already gives it the whole window (neuron_window_screen.dart:227-229), so B4's width cap does not apply. Confirm after B4.
- Sidebar: NavigationView items To do, Needs you, Done, each with its count in the label, as the design frame does. Its built-in search field is the only search.
- List and detail: one MasterDetail inside the NavigationView content (Layout.cs:140). No product screen uses MasterDetail yet; Tasks is its first user.
- One toolbar row, on top of the list: the add field and a Refresh icon button. B3 makes the field fill the line. Enter adds. There is no second Add button.
- Row: one ListItem. A click selects it. The trailing action ticks or reopens (tooltip 'Mark done' or 'Reopen'). Second line: the tag, then status words only when not normal.
- Detail pane: TextBox title, TextArea notes, TextBox tag, Select status, one Save button. Then the question card, the added date, and a plain 'Delete task' button.
- Question: the existing ApprovalCard with the two answers as its button labels. Shown in the detail pane and nowhere else.
- States: EmptyState for an empty list and for nothing selected. Banner with 'Try again' for a load error. A failed action shows a Banner and changes no row.
- No Panel inside a Panel, no badges, no status pill on normal rows, no drawer. The two pane controls draw the only borders.
- Narrow windows: when the list and detail have under 720 px, the list sits above the detail at a fixed 260 px (ic_master_detail.dart:32, :108). Golden at the minimum size.
- If the sidebar plus MasterDetail looks double-framed in the golden, drop the sidebar and put the three filters in a SegmentedControl above the list.
- Control keys are readable and stable: tasks.search, tasks.add, tasks.filter.done, tasks.row.task-0007, tasks.detail.save, tasks.delete.

## Changes a person will notice

- One list: the window reads the saved list and stores no tasks of its own.
- A tick calls the saved list, then reloads. If it fails, the row stays as it was and one error line says so.
- Adding never invents an id. On failure: 'Task was not saved. Nothing was changed.'
- A real empty state replaces the welcome task.
- One optional free tag per task, typed by the person, replaces the four fixed tags. Search matches title, notes and tag.
- Click a row to see and edit it. The Details button and the drawer go.
- Edit and delete exist. Delete asks once, with Delete and Cancel.
- 'Needs you' is a filter in the sidebar, so a waiting question is one click away.
- Plain status words: To do, In progress, Needs you, Waiting, Done, Failed. No ids and no run ids on screen.
- Refresh stays as a visible fallback beside the live update.
- The add field sends only on Enter. No round trip per key.
- Normal rows carry no status decoration. Only rows that need attention say why.

**Wording**

- 'Add a task for Today... (or delegate to Ino)' (TasksScreen.cs:156) -> 'Add a task'
- '+ Add Task' button (TasksScreen.cs:169) -> removed; Enter in the field adds
- 'Search tasks or #tags...' (TasksScreen.cs:178) -> 'Search tasks'
- 'Today Focus & Kanban board with colored #tags, subtask counters, and Ino delegation.' (TasksScreen.cs:204) -> no subtitle
- 'Task Details' (TasksScreen.cs:224) -> the task's own title
- 'Queued' -> 'To do'; 'Completed' -> 'Done' (TasksScreen.cs:286-288, :300)
- 'Delegated · Assistant' and 'Assistant Run: run-...' (TasksScreen.cs:247, :313) -> removed
- "Created 'x'." banner (TasksScreen.cs:376) -> no banner; the new row is the feedback
- 'Tasks & Kanban' and 'Max Tasks Per Board' (TasksSettingsContributor.cs:9, :13) -> removed
- 'Persistent Kanban and lifecycle task ledger with PersonOnly ask gates and StorageRef artifacts.' (TasksSoftware.cs:38) -> 'A to-do list you share with the Assistant.'
- 'IntoChat Tasks' (package.manifest.json:7) -> 'Tasks'
- "the user's IntoChat Tasks board" (TasksToolContributor.cs:17, :22) -> "the person's task list"
- 'UI v5 Tasks with My Day, Kanban Board, colored #tag filters, subtask counters, and Assistant delegation.' (TasksScreen.cs:122) -> 'A to-do list you share with the Assistant.'
- 'Open Tasks on My Day or Kanban Board.' (TasksScreen.cs:125) -> 'Open Tasks.'
- 'Kanban & lifecycle task board linked to Assistant workflows.' (MarketplaceStoreCatalog.cs:456) -> 'A to-do list you share with the Assistant.'
- 'Persistent Workspace Task Board' (tasks.feature:1) -> 'Tasks: one shared to-do list'
- New empty state -> 'No tasks yet' / 'Add one above or ask the Assistant.'
- New load error -> 'Tasks did not load. Nothing was changed.' / 'Try again'
- New full-list error -> 'Your task list is full. Delete some done tasks to add more.'
- New delete dialog -> 'Delete this task? This cannot be undone.' / 'Delete' / 'Cancel'

## How an agent uses it

**Today**

- Four typed tools exist in code and call the saved list: tasks_list, tasks_create, tasks_transition, tasks_ask (TasksToolContributor.cs:15-34). No test calls them.
- Results are prose such as '- [Queued] task-0001: title (tag)', and errors are plain strings (TasksToolContributor.cs:57-59, :65, :78, :92).
- There is no read, search, edit or delete tool, and the schemas describe no field (TasksToolContributor.cs:19, :24, :29, :34).
- What the Assistant writes never shows in the window, and what the person clicks never reaches the Assistant (TasksScreen.cs:379-391).
- The Assistant has no screen tools yet; C-A3b and C-A3c build them. Tasks joins their list only after the screen is bound (C-A3c).
- Outside agents on the MCP endpoint can already read and act on screens (ScreenTools.cs:30-32). On Tasks they would act on the window's private copy.
- A tool call reaches the saved list with only the brain id (CapabilityRoutingContextProvider.cs:520). The list cannot tell the Assistant from the person.
- Chat shows its own labels for two of the tools, kept in Flutter (ic_turn_activity.dart:167-168).

**Target tools**

- tasks_list(status?, query?, cursor?, limit? max 50) -> {kind:'tasks.list', items, total, nextCursor}. Items carry no notes. It is also the search. No approval.
- tasks_read(id) -> one {kind:'tasks.task'} with notes and any open question with its two answers. No approval.
- tasks_create(title, notes?, tag?) -> the new task. No approval. The open window shows it.
- tasks_update(id, status?, summary?, tag?, appendNote?) -> the task. Ticks off, reopens, tags, adds a note line. Never replaces the title or notes, so no approval.
- tasks_delete(id) -> {kind:'tasks.deleted', id}. Asks first. Not registered until C-A1 and C-A2 have landed and a spec shows it waits.
- tasks_ask(id, question, options: exactly two, recommended?) -> the task in 'needs you'. No approval. Ships only if D6a passes. No tool answers: person only.

**Example**

Person: "Remind me to send the Q3 invoice, tag it finance."
Assistant calls tasks_create({title:"Send Q3 invoice", tag:"finance"}) and gets {kind:"tasks.task", id:"task-0007", status:"todo"}. The row appears in the open Tasks window without a reload.
Person, later: "I sent the invoice."
Assistant calls tasks_list({query:"invoice"}), finds task-0007, then tasks_update({id:"task-0007", status:"done"}). The row moves to Done.
Person: "Delete it." Assistant calls tasks_delete({id:"task-0007"}). Chat shows an approval card. Nothing is deleted until the person presses Allow once.
Person: "Rename the flights task to Book Berlin flights." No typed tool replaces a title. The Assistant uses screen_act on the title field and Save, and each press asks first (C-A3c).

## Speed and load

- Typing saves screen state to storage on every key: LiveChange plus Show (TasksScreen.cs:157, :179, :339-348). Add field: send on Enter only. Search: use ShowEphemeral (Screen.cs:59).
- The whole task list is stored in screen state and rewritten on each click (TasksScreen.cs:44, :381-391). Remove it from state.
- All rows are drawn at once and the list control is not lazy (ic_master_detail.dart:63-72). Show 100 rows per filter with a 'Show 100 more' button.
- ListAsync returns every task with notes in one array (TaskLedger.cs:119-126). The query verb pages; tools cap at 50 items without notes.
- Rows carry id, title, tag and status only; notes load for the selected task. The real view cap is 2 MB (ScreenViewCodec.cs:16).
- The saved list is one array rewritten on each change (TaskLedger.cs:62-64). Fine at the 500 default. Config allows 5000 (TasksSoftware.cs:19); lower it to what a test covers.
- When the Assistant adds ten tasks in a row, reload once per burst, not ten times. Chat coalesces its refreshes the same way (ChatScreen.cs:309).
- Renew the observer link on a timer as Chat does (ChatScreen.cs:764-773). It expires after ten minutes (Conversation.cs:121-124).

## Work

**For M1**

1. Set the Tasks screen to Hidden (needs D1; D2 lists Preview, so change that one value). Every opener then refuses it (D1a).
2. D2a must also cover the Marketplace card that opens Tasks (MarketplaceStoreCatalog.cs:451-460), so no dead tile is left.
3. Delete ClearCompletedAsync (ITasks.cs:104, TaskLedger.cs:258-269). It has no caller anywhere and deletes in bulk with no signal.
4. Delete software.json (D3). It is a line-for-line copy of package.manifest.json and no code reads it.
5. Fix package.manifest.json through D3: it names a missing script and a missing alias, and says SandboxScript where the code says HostTrusted (:9, :15, :20; TasksSoftware.cs:41).
6. Delete the Settings row 'Max Tasks Per Board' (TasksSettingsContributor.cs; TasksSoftware.cs:55). It is an internal limit. The config value itself stays.
7. Remove tasks_ask until M2 (TasksToolContributor.cs:30-34, :86-100). With the window hidden nobody can answer, so a task would be stuck in 'needs you'.
8. Add the first spec for the three remaining tools: create, list and transition, called on TasksToolContributor, reach the saved list. No test calls them today.
9. Stop the silent loss at the limit: task 501 drops the oldest task without a word (TaskLedger.cs:46-48). Refuse with 'Your task list is full' instead.
10. tasks_list: an unknown status returns an error. Today it is ignored and every task comes back (TasksToolContributor.cs:49-54).
11. Truth fixes in text (D4): the package, project and tool descriptions stop saying Kanban, board, artifacts and subtask counters.
12. Take 'tasks' out of the shared E2E screen list while hidden (KernelFullSystemDurabilityFacts.cs:12-16), in the one change that edits that list for all apps.
13. Leave TasksScreen.cs alone in M1. Its only spec and the B1 picture fixture read the parts that must go (TasksSteps.cs:133-141). They are deleted together in M2.

**For M2**

1. Redraw design frames 32970 and 33200 to the layout below, with empty, error and question states. No B step redraws a frame. Needs a person, or owner decision 9.
2. Contracts/ITasks.cs: add UpdateAsync (title, notes, tag), DeleteAsync, and one query verb that filters, searches, pages and returns the three counts.
3. Contracts/ITasks.cs: add Subscribe and Unsubscribe with a small observer, copied from Chat (IConversation.cs:15-21, :59-62). TasksChanged gains a 'deleted' kind.
4. Internal/TaskLedger.cs: implement the new verbs and tell observers after every save. Saved records keep loading: new fields get new Id numbers.
5. Internal/TasksScreen.cs: one rewrite that is D6, D6a and the new layout. State keeps only filter, search text, selection and drafts, under a new store name.
6. The screen loads from the saved list when a window attaches (Screen.cs:211), after each own action, on the observer call, and on Refresh.
7. Every click calls a contract verb first, then reloads. A failed call changes nothing on screen and shows one error line.
8. D6a first, as a spec: does a press from the screen carry the person's authority? The screen is marked OwnerSurface (TasksScreen.cs:96). If not, stop; no questions ship.
9. Draw the question with the existing ApprovalCard and two answer labels (Workflow.cs:10-23). The Assistant's screen tool refuses approval cards (C-A3c).
10. The person's own delete: the first press opens the kit dialog with Delete and Cancel, as C-C5 does for chat threads (Overlays.cs:30).
11. Internal/TasksToolContributor.cs: the six tools listed below. JSON results from a source-generated serializer (Native AOT). Errors thrown as ToolExecutionException.
12. Tool words: id, cursor, limit. Status is todo, in_progress, needs_you, waiting, done, failed, mapped both ways to the stored enum (ITasks.cs:10-18).
13. Register tasks_delete with RequiresApproval only after C-A1 and C-A2 have landed and one spec shows it waits. Until then there is no delete tool.
14. Add Tasks to the Assistant's screen tool list (C-A3b, C-A3c) once the screen is bound. Give every control a stable, readable key.
15. Specs/: keep the lifecycle scenario, replace the screen scenario with the done-when checks, add a minimal open step for the B1 fixture, re-record the B2 goldens.
16. Clean the copies outside the package: ui/test/productivity_v5_suite_test.dart:115-170, examples/scripts/write-poems.cs:37-44, the Marketplace card text.
17. Declare a default and a minimum window size (none today, TasksScreen.cs:97), one version number and a free Dock value (B8). Then set the screen to Ready.

**Later**

- Hand a task to the Assistant to do ('Delegate'). Needs runs that pause, cancel and resume (C-A6) and a way to write the result back onto the task.
- Due dates, Today and Upcoming lists, priority. The design frame shows them; the saved record has no date or priority field (ITasks.cs:34-50).
- Questions with three or four answers. The existing card control has two buttons.
- 'Added by Assistant' on each task. Needs the who-acted shared work; until then the detail pane shows only the date.
- Open Tasks at one task from chat, and an 'Open in Tasks' card. window_open takes only an app id and a file path today (CapabilityRoutingContextProvider.cs:381-382).
- A leading tick circle on each row, as in the design frame. ListItem has no leading action (Display.cs:60-75).
- Keyboard shortcuts beyond Enter. The kit has shortcut hint text only (Inputs.cs:65), no key binding.
- Finished tasks feed Memory. Step C-A4 covers chat only.
- Attach files to a task. The stored Artifacts field is kept so saved data still loads.
- Clear all done tasks in one step, with approval.
- A /mcp/tasks endpoint for outside agents. Tasks registers no MCP server today (TasksSoftware.cs:55-56).
- A lazy list for thousands of tasks. Not needed at the 500 limit.

## What gets deleted

**Safe to delete in M1**

- ClearCompletedAsync (ITasks.cs:104, TaskLedger.cs:258-269). Searched software, sdk, os, tests, ui, examples, tools: no caller and no test.
- software/intochat/tasks/software.json. Identical to package.manifest.json; no code reads any software.json. D3 deletes all 16.
- Internal/TasksSettingsContributor.cs and its registration (TasksSoftware.cs:55). No other user and no test names it. Do it inside the Settings change of D14.
- tasks_ask descriptor and handler until M2 (TasksToolContributor.cs:30-34, :86-100). The only user is the contributor itself; no test and no Flutter label names it.
- package.manifest.json lines 15 and 20: alias ITasksBoard and script scripts/tasks-app.cs. Nothing else names either. The file itself stays (SoftwareCatalog.cs:10 reads it).

**Delete only together with its replacement**

- The window's own task records (TasksScreen.cs:21-34, :44) with the JSON context that lists them (:89-93, registered at :116 and TasksSoftware.cs:52): all in the M2 rewrite.
- Seed, subtasks, fixed tags, Kanban, drawer and banner (TasksScreen.cs:38-45, :53-54, :59-60, :65-66, :77-84, :102-112, :158-197, :210-213, :255-309): with the M2 rewrite.
- Delegate signal, button and handler (TasksScreen.cs:86-87, :311-321, :411-441): with the spec that clicks it (tasks.feature:11-13; TasksSteps.cs:108-181, fields :29-31).
- Invented-id catch block (TasksScreen.cs:367-372): with a new spec that a failed create adds no row and no counter.
- Test caller door (TaskLedger.cs:223-236): only once the test harness can enter an agent caller. The kept lifecycle spec uses it (TasksSteps.cs:183-209).
- AttachArtifactAsync (ITasks.cs:99-102, TaskLedger.cs:241-256): with the spec lines that call it (TasksSteps.cs:91, :105). Keep the stored Artifacts field.
- tasks_transition (TasksToolContributor.cs:25-29, :72-84): when tasks_update replaces it, with the M1 tool spec updated in the same change.
- Flutter labels for tasks_list and tasks_create (ic_turn_activity.dart:167-168): only when labels come from the tool. Without them chat shows 'Tasks List'.
- Bundle text and version 1.6.0 (TasksScreen.cs:119-126): rewrite, do not delete. TasksSoftware.cs:53 registers the Bundle member.
- ViewMode on the tasks.open signal (TasksScreen.cs:51, :327-332): with the Kanban view, in the M2 rewrite.
- Hand-drawn Kanban view in ui/test/productivity_v5_suite_test.dart:115-170: replace with a test fed by the real B1 fixture.
- The stale alias 'tasks.board' in examples/scripts/write-poems.cs:40: fix to the real alias and key (ITasks.cs:67-68) in the same change as the contract edits.

## Done when

1. M1: the test on IInstalledApps.List() for a default device shows no Tasks tile, and window_open with 'tasks' answers 'not available' (D1a and D2 tests).
2. M1: a spec calls tasks_create, tasks_list and tasks_transition on TasksToolContributor and reads the same task back through ITasks.
3. M1: with the limit set to 1, a second create is refused with the 'list is full' error and the first task is still there.
4. M2: with the Tasks screen open in a spec, a tasks_create call makes the next Render show the new row, with no reopen and no Refresh.
5. M2: ticking a row on the screen makes tasks_list report it done. Save on a new title makes tasks_read return it.
6. M2: through the real dispatch path the owner's press on an answer clears the question. A non-person caller and screen_act are refused and the question stays (D6a, C-A3c).
7. M2: in the integration host (C-A0a) a turn that calls tasks_delete shows an approval card. The task exists until Allow once, and still exists after Deny.
8. M2: a new install opens on the empty state; goldens pass in both themes at default and minimum size; git grep finds no DefaultItems, TaskSubtaskItem or Kanban in the package.

## Depends on

**Steps of the existing plan**

- A6: tasks survive an app restart. Until it lands the list is empty after each restart.
- D1, D1a, D2: the Hidden state and the refusal by every opener. D2a: remove the openers of a hidden Tasks.
- D3: regenerate package.manifest.json from the C# descriptor, delete software.json, add the manifest test.
- D4: the check that keeps untrue text out of descriptions and tool text.
- D6: bind the screen to the saved list. Done here as part of the one M2 rewrite.
- D6a: prove the person-only path from the screen before any answer button ships.
- D14: the Settings rows change; the Tasks row is removed there.
- B1, B2: real view fixtures and goldens. Tasks is one of the nine fixture screens.
- B3: a text field fills its row, so the add field and Refresh sit on one line.
- B4: page frame. Tasks needs it only to confirm that a NavigationView root still gets the full window.
- B5: one border per level and the type floor, checked on the two nested pane controls.
- B8: a free Dock value for Tasks. B11: the copy check for C# screens.
- C-A0a, C-A1, C-A2: the approval loop and the honoured approval flag. tasks_delete waits for them.
- C-A3b, C-A3c: the Assistant reads and acts on the Tasks screen. Approval cards are refused and every press asks first.
- C-C5: the confirm-before-delete pattern with the kit dialog, reused for the person's own delete.
- Owner decision 9: whether an agent may edit the FigCraft file, for the frame redraw.

**Where the existing plan already covers this app, and where this brief differs**

- D2 sets Tasks to Preview from M1. This brief sets Hidden: a Preview tile would still open a seeded task, made-up subtasks and a list the Assistant cannot see.
- D6 binds the old layout in M2. This brief does D6, D6a and the new layout as one rewrite, so the old screen is not patched and then replaced.
- D6 says live update is not included (D-honest-apps.md:449). This brief adds it with the observer pattern Chat already uses. D6's Refresh stays as the fallback.
- D6 keeps Delegate and shows an error when there is no orchestrator. This brief removes Delegate until a run can report back. D6's done-when line on Delegate changes.
- D6's done-when expects tasks_list to say 'Completed' and a question shown as text. Here the word becomes 'done' and a question ships only together with D6a.
- D6a is the same step. This brief adds: exactly two answers, drawn with the existing ApprovalCard; if D6a stops, tasks_ask stays unregistered.
- D14 removes rows nothing reads. MaxTasksPerBoard is read (TaskLedger.cs:149), so D14 as written keeps it. This brief removes the row as an internal limit.
- B1 takes the Tasks fixture from TasksSteps.cs:133-141, the scenario this brief deletes. A minimal open step replaces it; goldens are re-recorded in M2.
- B3's done-when names the Tasks add row with its select, and B4's names the three-column Tasks board. Both controls are deleted here; those lines need another fixture.
- C-A3c already says Tasks joins the screen tool list only after D binds it. Same here.
- DESIGN.md section 11 keeps typed tools for high-value actions. Six for Tasks is this brief's call; the limit of twelve tools per turn still applies.
- DESIGN.md lists a redesign of all screens as a non-goal. This brief redesigns one screen, as the owner asked on 2027-01-02. That is work the plan did not size.
- Workstream F does not mention the Tasks app, and A touches it only through A6. Nothing to align there.

**Shared work no step covers yet**

- Who acted. A tool call made by a turn must reach the saved list marked as the Assistant. Today only the brain id is passed (CapabilityRoutingContextProvider.cs:520). No step covers it.
- Test harness: enter an agent caller. Only EnterPerson exists (TestCallerScope.cs:23-29). Needed to remove the test door in TaskLedger.cs:223-236 and Space.cs:271.
- One result and error shape for contributed tools. InvokeAsync returns a plain string today (ISoftwareToolContributor.cs:15-19). The critic asks for fixed error codes.
- A shared 'screen follows its backend' helper. Tasks can copy Chat's observer, but every bound screen would copy it again. D lists live update as out of scope.
- Tool labels in chat taken from the tool, so the Flutter table can go (ic_turn_activity.dart:164-178). SoftwareToolDescriptor has no title field.
- Frame redraws. No B step redraws a screen frame: B9a aligns values and B10 exports pictures. The critic wants redraws done once, before app work.
- One rule for confirming the person's own delete. C-C5 does it for Chat only.
- The shared E2E screen list (KernelFullSystemDurabilityFacts.cs:12-16) is edited by several briefs. It needs one owner and one change.
- Later only: open an app at an item, a card with more than two answers, a leading action on ListItem, key bindings, a lazy list.

## Size and risks

Assumes D1 to D3, B1 to B5, C-A1, C-A2 and C-A3 have landed. The package itself: a full rewrite of TasksScreen.cs (465 lines) and TasksToolContributor.cs (106), five new contract verbs (update, delete, query, subscribe, unsubscribe) in ITasks.cs and TaskLedger.cs, new specs, two redrawn frames, and three stale copies outside the package. M1's share is small: one attribute value, five deletions, one spec and two truth fixes. The critic names Tasks the first app to be rebuilt, so it also pays for finding out how the two pane controls and the observer pattern behave. The first brief said M; the checker said L; L is right.

- Hidden at M1 means the owner sees no Tasks tile in the first build. If D6 can land in M1 (it needs only D1 and D2), Preview on the old layout is the honest alternative.
- Whether a press from the screen carries the person's authority is unproven (D6a). If it does not, questions do not ship and tasks_ask stays out.
- Outside agents can already call screen_act (ScreenTools.cs:32). The saved list's own person-only check is the real guard for answers. Do not weaken it.
- MasterDetail has no product user today and NavigationView has one (Settings). Nesting them is untested. The fallback is one MasterDetail with a filter row.
- Whether the in-memory spec mode delivers observer calls is not checked. If not, the live-update spec must run in the Orleans test cluster mode.
- Approval (C-A1) is sized L. If it slips, Tasks ships with no delete tool; the person deletes in the window.
- Two ways to ask the person: a task question and an approval. Rule for the model: a question is a choice about the work; approval is permission to act.
- Tasks typed into today's window live only in screen state and vanish with the rewrite (D says the same). Pre-release, so they are dropped.
- Scope against date: the plan sizes the whole iteration at three to four months (DESIGN.md section 9). This redesign is extra work on top of D6.
- The design was read from the committed file only. The live document may differ.
- One array holds the whole list. Fine at 500 tasks; a larger limit needs a different storage shape.
- Cutting Delegate removes the design frame's headline idea. The person can still say 'do task X' in chat.

## What the check changed

- Removed invented kit parts (Page, Toolbar, Sidebar, Inspector, VirtualList, InlineStatus, ContentState, Form). None exist in Node.cs. The layout now uses NavigationView, MasterDetail, ListItem, EmptyState, Banner.
- Live update: the 'Follow' helper does not exist. Replaced by the grain observer pattern Chat already uses (IConversation.cs:15-21; ChatScreen.cs:195-200, :747-774).
- Eight tools cut to six. Search is folded into tasks_list. tasks_transition becomes tasks_update. Renaming goes through screen_act, which asks first.
- One verdict replaced by a state per milestone: Hidden at M1, Ready at M2. This disagrees with D2's Preview and says so.
- Approval: the first brief relied on IToolExecutionGate, which C-A1 deletes. tasks_delete now depends on C-A1 and on C-A2 honouring the existing RequiresApproval flag.
- Dropped numbers with no source: a 256 KB view budget (the real cap is 2 MB), a 300 ms re-read, a 250 ms debounce, a 960 px breakpoint, a 320 px pane.
- 'Survives restart' was overstated. The spec only shuts the grain down on in-memory test storage. A real restart depends on A6.
- 'Four working tools' was unproven: no test calls them. M1 now adds the first spec, and tasks_ask is removed until someone can answer.
- Unsafe deletions moved to delete_with: the test caller door, the screen records with their JSON context, the only screen spec, the Flutter labels. Bundle is rewritten, not deleted.
- package.manifest.json is fixed, not removed: the loader reads it (SoftwareCatalog.cs:10). software.json is deleted; no code reads it.
- 'A caller value for person versus assistant is missing' was wrong: Actor.Agent exists (CallerAuthority.cs:39-40). The gap is that no assistant code enters it. Now listed as new shared work.
- Design comparison fixed: rows do carry a badge, the frame has a done count and a filter line, and two rules the first brief cited were not found. Added the author's open note.
- One add control only: the toolbar 'Add task' button is gone, the field stays. The tag is plain text, not a badge.
- Questions limited to two answers so the existing ApprovalCard can draw them, as the critic ruled (one card control for permission and for work choices).
- Moved to later, with no step to carry them: /mcp/tasks, open at an item with an 'Open in Tasks' card, finished tasks into Memory, keyboard shortcuts, 'Added by Assistant'.
- D6 and the redesign are one rewrite. The first brief ignored D6 and D6a; the plan's D6 patched a layout this brief replaces.
