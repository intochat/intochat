# Databases (shown today as "Data Studio"; package id stays data-studio; rename is the owner's call)

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Hidden |
| **Size of this app's own work** | L |

## Verdict

Nobody can do real work in this window today. The SQL tab ignores the source you pick and opens its own file, which is empty now and would be every person's saved state once step A6 brings back the SQLite store; the vector tab, graph tab, table tree and connect dialog are invented. The backend is better but thin: routing by source and the per-person graph read are proven on the real kernel, while the SQLite file read has no real-file test, takes any path it is given and cannot list tables. Binding the SQL tab as step D12 plans would be honest and useless, because the built-in SQLite source is a new empty in-memory database. Hide it at M1 and M2, delete the fakes now, and rebuild it after M2 as a small read-only file viewer with three Assistant tools.

## What it is for

Look inside a SQLite database file, or your own memory graph, with read-only queries, by hand or by asking the Assistant. It is for the people who build and run IntoChat, not for everyone.

**Closest known product:** DB Browser for SQLite, or TablePlus in read-only mode. The AI-native part: the Assistant runs the same read-only query and shows the exact query and rows in chat.

**The jobs it must do for real:**

1. Add a SQLite file (.sqlite, .db) and see its tables, columns and first rows.
2. Run one read-only query on a chosen source and read the result as a table.
3. Ask the Assistant about that data; it lists sources and tables and runs the same read-only query.

**Why these states:** M1: the screen is almost all invented, and step D12, which removes the fakes, is an M2 step, so the Preview that D2 plans would ship fakes. M2: this is owner decision D-c and this brief says hide. It is a developer tool, DESIGN.md lists its rebuild as a non-goal and as the third cut, the cross-app ruling puts the rebuild after GoLive, and D12's bind alone would show an empty in-memory database. After M2 it returns as Preview behind the developer switch. If the owner wants it in M2 anyway, build the 'later' list, not D12's bind.

## What is real and what is fake today

**Real**

- QuerySqlAsync sends SQL to the named engine in the asking person's brain and refuses unknown sources (DataStudio.cs:23-24, 43-49). Proven on the real kernel (DataStudioSourceFacts.cs:36-48).
- QueryCypherAsync reads the asking person's own graph (DataStudio.cs:29-30). Proven on the real kernel; two people are kept apart (DataStudioSourceFacts.cs:18-33).
- The SQLite file read opens the file read-only, turns query_only on and caps rows (SqliteDatabase.cs:94-145). It works only for a raw disk path and has no real-file test.
- The read-only guard refuses multi-statement SQL and 14 write words (QueryReadOnlyGuards.cs:17-39).
- Saved chart definitions survive a grain restart (DataStudio.cs:32-40; data-studio.feature:7-8). No screen uses them.
- Files already sends the file path when a .sqlite, .db or .sql file is opened (FilesScreen.cs:618-629; FileAssociationCatalog.cs:73). Flutter drops it for plain screens (intochat_app.dart:447-461).
- Query time is recorded in telemetry (SqliteDatabase.cs:74, 143).
- The routing work is committed: it is HEAD commit c12f420992 on this branch, not yet on master (D-honest-apps.md:636).

**Fake or untrue**

- The screen never calls IDataStudio. It opens its own SQLite connection (DataStudioScreen.cs:437-456).
- Picking a source changes a label and a tab only (lines 393-403). Every SQL run opens <home>/state/orleans.db or workspace.db (lines 489-501).
- No code writes those files today, so the 'read-only' run creates an empty database, in <home>/state or in the temp folder when INTOCHAT_HOME is unset (lines 444, 491-500).
- First open shows a seeded query, a seeded row ('1', 'sqlite-wal') and a made-up 0.4 ms (lines 32-39, 48-65).
- The source list is a hard-coded table of five engines with invented addresses (lines 124-131).
- Vector and graph tabs show invented hits, nodes and edges (lines 327-370). Their Run does nothing and reports 'completed' (lines 421-435).
- The table tree is typed by hand (lines 216-233). A green Done pill is always shown (line 247).
- The connect dialog stores a secret in the vault and an alias in screen state; nothing reads either (lines 537-564). The badge says 'PIN-Vault' (line 210).
- The built-in 'sqlite' source queries a new empty in-memory database (SqliteDatabase.cs:33). Its table list is always empty (SqliteDatabase.cs:88-92).
- Postgres returns an empty result as success (PostgresDatabase.cs:19-29). Every engine reports IsHealthy true (SqliteContributors.cs:15; PostgresContributors.cs:15), and no code reads the flag.
- The manifest says SandboxScript, lists scripts/data-studio.cs (folder not found) and requires postgres; code says HostTrusted (package.manifest.json:9, 17-30; DataStudioSoftware.cs:41).
- Two version values: 1.0.0 and 1.6.0 (DataStudioSoftware.cs:26; DataStudioScreen.cs:143; MarketplaceStoreCatalog.cs:471). Descriptions claim CSV; CSV code: not found.
- The Settings button 'Import .sqlite in DataStudio' only writes a status sentence (SettingsScreen.cs:602-612). 'Default Max Rows' is read by no code (DataStudioSoftware.cs:17-21).
- The store card promises five engines and vault credentials (MarketplaceStoreCatalog.cs:473, 478-482).
- Tests pass on fakes: the screen spec checks icon names, 'ok', '1' and 'ms' (DataStudioSteps.cs:125-150); the file spec reads '42' from a fake (FakeDatabases.cs:48-51).

## Design frame against the real screen

- How read: design from design/IntoChat.figcraft on disk (unzip -p, document.json, page 4704, in memory). Code from DataStudioScreen.cs. Live screen not read: the MCP tools return 401.
- The page holds three Data Studio windows (nodes 11836, 11843, 11850), one overlay (11857) and a Memory window (11995) that belongs to the Memory app.
- Design draws a Win32 title bar reading 'Data Studio — SQL Editor' (11837-11838). Code sends the title 'Data Studio' (DataStudioScreen.cs:307); the Mac uses the native title bar.
- Design sidebar: 260 wide, header 'DATASOURCES & SCHEMAS', five sources, Connect at the bottom (11867-11881). Code: 268 wide, Connect on top as Primary, each source in a Panel (lines 177-195, 270).
- Design has no table tree. Code adds a hand-typed one (lines 216-233).
- Design result line is plain text '25 rows returned in 4.2ms · PostgreSQL 17' (11894). Code shows a green status pill, sometimes two (lines 247, 256).
- Design grid shows four columns of conversations (11895-11915). Code's default is one seeded row, 'ok / engine' = '1 / sqlite-wal' (lines 55-56).
- Design vector view says '1536-dim cosine' (11941). Code says '384-D' (lines 332, 348). Both numbers are invented.
- Design graph is a 968x556 canvas with node boxes and '428 Entities · 1,192 Edges' (11984-11993). Flutter draws a row of badges and a count, no edges (ic_graph_canvas.dart:36-54).
- Design connect overlay is 440x320 with a list of four engines and no fields (11857-11866). Code is a 520-wide form with alias, address and secret (lines 275-304).
- The frame is itself a mock with invented data and engines that cannot be queried. It is not a target. No step redraws it; until one does, the B2 golden is the reference.

## Target screen at M2

```text
Window "Data Studio" (native title bar)   root Column, MaxWidth 0 (B4)
+----------------------+---------------------------------------------------+
| SOURCES              | sales.sqlite   copy added 2 Jan           [ Run ] |
|  > sales.sqlite   x  +---------------------------------------------------+
|    Memory graph      | Query                                             |
|  [Add database file] | SELECT region, sum(total) AS revenue              |
|                      | FROM orders GROUP BY region                       |
| TABLES               |                             (TextBox, multiline)  |
|  v orders            +---------------------------------------------------+
|      id      integer | region        revenue                             |
|      region  text    | North         48200                               |
|      total   real    | South         31950                               |
|  > customers         | West          27410                               |
|                      |                                     (DataTable)   |
|                      |                                                   |
+----------------------+---------------------------------------------------+
| 3 rows, 4 ms                                 Showing the first 100 rows  |
+--------------------------------------------------------------------------+
Left pane: ListItem rows, one Button (B13 file dialog), one TreeView.
Right pane: HeaderBar (source name, Run), TextBox, DataTable.
Bottom: StatusBar. Row selected -> Drawer with a PropertyGrid:
one line per column, full value, Copy.
```

- This is the screen for the rebuild after M2. At M1 and M2 no Data Studio screen is shown.
- Root: a Column with MaxWidth 0, so B4's page frame lets it fill the window. Inside: one SplitPane (Layout.cs:120) and one StatusBar (Navigation.cs:79).
- Left pane: a Divider label 'Sources', ListItem rows (Display.cs:60) with Selected and a Remove trailing action, and one Button 'Add database file' carrying B13's file dialog.
- Tables: one TreeView (DataViz.cs:102) with OnSelect. A table expands to its columns as 'name  type'. Selecting a table reads its first 100 rows.
- One toolbar row: a HeaderBar (Layout.cs:128) with the source name as Title, 'copy added <date>' as Subtitle and Run as its only action. Run is the one Primary button.
- Editor: one TextBox of Kind Multiline (Inputs.cs:10-17), label 'Query'. The language follows the source: SQL for files, Cypher for Memory graph.
- Result: one DataTable (DataViz.cs:7), no title, with its Select command. At most 100 rows and 8 columns are sent to the view.
- Row detail: a Drawer (Overlays.cs:13) holding a PropertyGrid (DataViz.cs:119): one line per column, full value, Copyable.
- StatusBar: left 'N rows, X ms'; right 'Showing the first 100 rows' or '8 of 30 columns' only when something was cut. No pills, no badges.
- States: first run shows an EmptyState (Display.cs:31) in the right pane with 'Add database file'. An error shows a Banner above the table. Running shows a ProgressRing and disables Run.
- Window: Role Studio as today (DataStudioScreen.cs:117). The title is the app name only, in the native title bar (B8).
- Type and spacing come from tokens. The table's literal 12-point overrides go (ic_data_table.dart:128-133), inside B5's literal-size baseline.

## Changes a person will notice

- Make source selection real: the selected source is the one queried. Today it only relabels (DataStudioScreen.cs:393-403, 439-445).
- One primary action, Run. Today Connect, Run and the selected source are all Primary buttons (lines 177, 194, 246).
- Sources are list rows with a Remove action, not Panels wrapping an icon and a Button (lines 184-195).
- Table names do something: selecting one shows its first rows. Tree items have no command today (lines 216-233).
- No always-on green pill. Rows and time are plain status text; a banner appears only on error (lines 247, 252, 256).
- Errors in three parts: what happened, that nothing was changed, what to do next. Today the raw exception text is shown (lines 252, 485).
- Wide results: show the first 8 columns and say so. Selecting a row opens a drawer with every column and a Copy action.
- One row rule: the screen shows the first 100 rows and says so when cut; tools return at most 50.
- A file source is a copy. Show 'copy added <date>' beside its name. To refresh, add the file again.
- No brand logos or engine names. A source is named by its file name, or 'Memory graph'.
- Every control gets a stable key (source rows, table rows, editor, Run), so screen_read and screen_act can name it.
- While a query runs, Run is disabled and a progress ring shows. After 30 seconds it stops with a plain message.
- First run: no whole-screen empty state. Memory graph is always listed; the right pane offers one action, 'Add database file'.
- Removing a source asks once, and says the original file is not touched.

**Wording**

- '+ Connect Datasource' -> 'Add database file' (DataStudioScreen.cs:177)
- 'Run Query' -> 'Run' (DataStudioScreen.cs:246)
- 'Read-Only SQL' -> 'Query' (DataStudioScreen.cs:319)
- 'DATA ENGINES' -> 'Sources'; 'SCHEMA' -> 'Tables' (DataStudioScreen.cs:178, 215)
- 'SQLite WAL', 'RelateDB Graph' -> the file name, or 'Memory graph' (DataStudioScreen.cs:126-130; SqliteContributors.cs:11; RelateContributors.cs:11)
- Tabs 'SQL Editor / Qdrant Vector / RelateDB Graph' -> removed (DataStudioScreen.cs:241-243)
- 'Returned 3 row(s) from orleans.db in 0.4 ms.' -> '3 rows, 4 ms' (DataStudioScreen.cs:480)
- 'Write/DDL SQL keyword 'DROP' is forbidden on read-only queries.' -> 'This query would change data. Data Studio only reads. Nothing was changed.' (QueryReadOnlyGuards.cs:36)
- 'SQLite file not found: <path>' -> 'That file is no longer here. Add it again.' (SqliteDatabase.cs:106)
- 'Query Results' table title -> no title (DataStudioScreen.cs:324)
- 'No rows' fixed in Dart -> 'No rows matched.' sent by the screen (ic_data_table.dart:98)
- 'DataGrip-grade multimodal IDE for SQLite, PostgreSQL, ClickHouse, Qdrant Vector, and RelateDB Cypher 25.' -> 'Look inside database files. Read only.' (DataStudioScreen.cs:144)
- 'Polyglot SQL, SQLite StorageRef, CSV, and Cypher 25 workbench...' -> the same plain sentence (DataStudioSoftware.cs:38; csproj:5)
- 'Credentials are sealed directly into Ring-0 PIN-Vault (WDA_EXCLUDEFROMCAPTURE)...' -> deleted with the dialog (DataStudioScreen.cs:277)
- 'Read-only SQLite file importer for DataStudio.' and 'sqlite://local/orleans.db (WAL)' -> plain, true text (SqliteSoftware.cs:31; SqliteContributors.cs:14)
- 'Import .sqlite in DataStudio' and 'Encrypted Backup, pgAdmin & SQLite Import' -> removed or reworded with workstream C (SettingsVaultAndAccessPanes.cs:167, 188)

## How an agent uses it

**Today**

- The built-in Assistant cannot use it. The package registers no tool contributor (DataStudioSoftware.cs:48-57) and the manifest declares no MCP surface (package.manifest.json:13).
- The Assistant can only open the window with window_open, as eval case tc_05 expects (golden_50_eval_cases.json:6).
- An outside agent on the MCP endpoint can type SQL and press Run with screen_act, keys 'textbox:sql-query' and 'btn:run-query' (KernelFullSystemDurabilityFacts.cs:75-76).
- That path runs the screen's own file read, not the per-person backend (DataStudioScreen.cs:437-456).
- IDataStudio has five verbs, four marked [ReadOnly] (IDataStudio.cs:22-34). An outside agent could reach them with neurons_call (NeuronTools.cs:47). Not tried: the MCP returns 401.
- The one screen operation, 'open', takes a tab name, not a file (DataStudioScreen.cs:68-69, 145-148).
- No write emits a signal and nothing records who acted (DataStudio.cs:32-37).

**Target tools**

- data_studio_source_list() -> {kind:'data-studio.source_list', items:[{id,title,type:'file'|'graph',language:'sql'|'cypher',addedAt}], total}. Read. No approval.
- data_studio_table_list({id:'source id', cursor?, limit?:'max 50'}) -> {kind:'data-studio.table_list', items:[{name,columns:[{name,type}]}], total, nextCursor, sampled}. Read. No approval.
- data_studio_query_run({id:'source id', text:'one read-only statement', limit?:'1-50, default 20', maxChars?}) -> {kind:'data-studio.query_result', columns, rows, rowCount, truncated, elapsedMs}. Asks first.
- Note: query_run asks first because rows go to whichever model answers, which may be off this computer. No tool adds or removes a source: adding is an import, person only (B13; DESIGN.md 6.6).
- Note: all three call the same IDataStudio verbs as the screen (ListSources, ListTables, Query) on the asking person's grain. Unknown id -> IsNotFound; refused write -> IsValidationError.
- Note: screen_read and screen_act (C-A3b, C-A3c) also work once data-studio is on the Assistant's screen list. screen_act asks every time and cannot press 'Add database file'.

**Example**

Person: "Which region sold the most in sales.sqlite?"
1. data_studio_source_list() -> sales.sqlite is source src_1 (the person added it earlier in Data Studio).
2. data_studio_table_list({id:"src_1"}) -> orders(id, region, total).
3. data_studio_query_run({id:"src_1", text:"SELECT region, sum(total) AS revenue FROM orders GROUP BY region ORDER BY revenue DESC"}) -> an approval card shows the query; the person presses Allow once; rows come back.
4. The Assistant answers "North, 48,200" and shows the query it ran. No window opens.
If no source exists, it says: add the file in Data Studio first. It cannot add the file itself.

## Speed and load

- Typing writes storage on every key: the text handlers call Show with LiveChange on (DataStudioScreen.cs:323, 405-415; Screen.cs:373). Use ShowEphemeral (Screen.cs:59) and save the draft on Run.
- Result rows are written into saved screen state on every run (DataStudioScreen.cs:37-38, 474-481). Keep rows out of saved state; re-run after the screen is reloaded.
- The table builds every row at once and no lazy list exists in ui/lib (ic_data_table.dart:101-139). Cap the view at 100 rows and 8 columns until a shared lazy table exists.
- Cells are equal-width with no sideways scroll (ic_data_table.dart:65-66, 121-122). Wide tables are unreadable; hence the 8-column cap and the row drawer.
- The query runs inside the screen grain and blocks it until done (DataStudioScreen.cs:437-482). Call the [ReadOnly] contract verb instead (IDataStudio.cs:22-29).
- No time limit and no stop. Add a 30-second limit that interrupts SQLite. Whether the cancel token alone stops a running statement was not verified.
- Tool results: at most 50 rows, cells cut at 200 characters, and a hard character cap. The cluster model reads 12288 tokens in all (eng/spark/docker-compose.pgx1.yml:91).
- Every open and activation asks each engine to describe itself (DataStudioScreen.cs:152-171, 375). Replace with one ListSources call to the grain.

## Work

**For M1**

1. First: A1 (one session per tree) and commit c12f420992 on master. Another session's last commit is in this package.
2. Declare the screen Hidden with D1's Stage (DataStudioScreen.cs:117). This changes D2, which lists it as Preview. D1a then refuses every opener.
3. Delete the direct SQLite run and path lookup (DataStudioScreen.cs:437-501) and the csproj line 30 package. Do it before A6 lands (see risks).
4. Delete the vector and graph tabs, engine table, hand-typed tree, connect dialog and seeded rows: most of DataStudioScreen.cs:22-66, 71-108, 124-134, 175-370, 380-435, 503-564.
5. What stays of the screen: the Hidden stage, the open signal and one EmptyState saying Data Studio is not in this build. About 50 lines.
6. Delete saved charts, which nothing draws (IDataStudio.cs:8-14, 31, 34; DataStudio.cs:11, 32-40), with data-studio.feature:7-8 and DataStudioSteps.cs:79-91.
7. Delete the screen spec scenario (data-studio.feature:10-14; DataStudioSteps.cs:93-153). Keep the routing scenarios (lines 16-45); D3a edits their Qdrant rows.
8. E2E: drop data-studio from the app list and steps (KernelFullSystemDurabilityFacts.cs:14, 75-78, 108-111), inside D2's one edit of that list.
9. Remove the file mapping for .sql, .sqlite and .db (FileAssociationCatalog.cs:73), so Files does not send people to a hidden app. They fall back to Files (lines 22-27).
10. Remove the Marketplace card (MarketplaceStoreCatalog.cs:467-484). Reword eval case tc_05 to another app (golden_50_eval_cases.json:6); the file must keep 50 cases.
11. With workstream C: remove the Settings button 'Import .sqlite in DataStudio' and its handler (SettingsVaultAndAccessPanes.cs:185-188; SettingsScreen.cs:77, 136-137, 602-612).
12. Same change: drop the E2E line that presses that button (Stage09RelateGraphBackupAndStorageUxE2EFacts.cs:92, 101) and reword the pane title (SettingsVaultAndAccessPanes.cs:167-168).
13. Fix descriptions that claim CSV and 'Cypher 25' (DataStudioSoftware.cs:38; csproj:5). D3 regenerates the manifest and deletes software.json. Use one version number.
14. Delete the stale Flutter test block (ui/test/data_studio_and_memory_v5_test.dart:35-101); it pins '+ Connect Datasource' and 'sqlite-wal'. Keep the Memory half for D9.
15. Delete the 'Default Max Rows' setting, which no code reads, in D14's list. DataStudioSoftware.cs:27 becomes plain ISoftware, as software/intochat/calls/Software.cs:26.

**For M2**

1. No screen work. The screen stays Hidden: this brief answers owner decision D-c with 'hide' (DESIGN.md section 9, third cut).
2. D12 runs in its small form, DevTools only. Its Postgres and SQLite engine changes are skipped, as the plan says for the hidden case (D-honest-apps.md:800).
3. When C-A3b lands, check: screen_read and screen_list do not offer data-studio, and it is not on the Assistant's screen tool list.
4. When A6 lands, check: nothing under software/intochat/data-studio opens a file under <home>/state. Add one line for this to an architecture test.
5. If the owner overrules and wants it in M2: build the 'later' list from item 1, not D12's bind. It needs B13, A6, A7 and C-A2 first.

**Later**

- 1. Contract (Contracts/IDataStudio.cs): ListSources, AddSource, RemoveSource, ListTables, Query(sourceId, text, maxRows). The three old query verbs go. Sources are saved through grain state (A6).
- 2. Add file: a Button with B13's file dialog (.sqlite, .db, a stated size limit). The grain copies the picked content into a Data Studio folder under the home (A7). Only a person can add.
- 3. sqlite package: InspectSqliteFileAsync opens only a file inside that folder and refuses any other path. Today it opens whatever text it is given (SqliteDatabase.cs:103-110).
- 4. Table list with no SDK change: two read-only queries through InspectSqliteFileAsync (sqlite_master, pragma_table_info). Quote table names safely.
- 5. Memory graph as the second source: QueryCypherAsync (DataStudio.cs:29-30). Its list is labels from a 250-node sample (IGraphDatabase.cs:72-76); the screen says 'sample'.
- 6. Rebuild Internal/DataStudioScreen.cs on existing controls (see layout). Stage = Preview, Category = Developer, so only developer mode lists it (AppVisibilityPolicy.cs:27-34).
- 7. Add Internal/DataStudioToolContributor.cs with the three tools; register it in DataStudioSoftware.ConfigureServices, which registers none today (lines 48-57).
- 8. Rewrite the tests with real files: DataStudioSteps.cs:39-77, data-studio.feature:3-6 and 16-45, DataStudioSourceFacts.cs:35-51. Fixture: a .sqlite with 30 columns and 300 rows.
- 9. Guard: stop refusing valid reads such as 'SELECT copy FROM books' or a ';' inside text (QueryReadOnlyGuards.cs:26-37). Add a 30-second limit that really stops a query.
- 10. Add the screen to B1's fixtures and B2's goldens. Add data-studio to the Assistant's screen tool list (C-A3b). Restore the .sqlite and .db file mapping only with item 11a.
- 11. Then, each on its own: (a) open a file in place from Files; (b) saved queries with more tools; (c) ClickHouse and Postgres once they list tables; (d) Ready state.

## What gets deleted

**Safe to delete in M1**

- Connect dialog, its signals, draft fields, vault slot and 'PIN-Vault' badges (DataStudioScreen.cs:22-28, 41-45, 89-108, 121, 133, 177, 198-213, 272-305, 503-564). No user outside this file.
- With it: the Secrets project reference (IntoChat.Software.DataStudio.csproj:22). DataStudioScreen.cs is the only file in the package that uses it.
- Vector and graph tabs: fields, signals, render methods and Run branches (DataStudioScreen.cs:35-36, 80-84, 327-370, 409-415, 421-435). No user outside this file.
- Hand-typed table tree (DataStudioScreen.cs:215-233). The key 'tree:data-schema' has no user in software, sdk, os, tests or ui.
- Seeded query, seeded row and fake 0.4 ms (DataStudioScreen.cs:34, 39, 48-65, 312-313). No C# test reads the seeded values.
- ui/test/data_studio_and_memory_v5_test.dart:35-101: a widget test over hand-written JSON that pins the fake screen. It is a test; nothing depends on it.
- software/intochat/data-studio/software.json: a byte-for-byte copy of package.manifest.json; no code reads the name. D3 deletes all 16 such files.

**Delete only together with its replacement**

- Direct SQLite run, path lookup and Microsoft.Data.Sqlite (DataStudioScreen.cs:437-501; csproj:30): with data-studio.feature:10-14, DataStudioSteps.cs:93-153 and the E2E lines 75-78, 108-111.
- Engine table and brand icons (DataStudioScreen.cs:124-131, 181-196): with DataStudioSteps.cs:125-132, which asserts five brand file names.
- Tab strip and DataStudioSetTab (DataStudioScreen.cs:71-72, 237-245, 380-390): with DataStudioSteps.cs:137, its only caller.
- E2E app list entry 'data-studio' (KernelFullSystemDurabilityFacts.cs:14): with D2's Hidden change, edited once for all hidden apps.
- File mapping (FileAssociationCatalog.cs:73): with the Hidden stage. .sqlite and .db return only with open-from-Files; .sql does not return.
- Settings import button (SettingsScreen.cs:77, 136-137, 602-612; SettingsVaultAndAccessPanes.cs:185-188): with Stage09RelateGraphBackupAndStorageUxE2EFacts.cs:92, 101, in C's lane.
- Saved charts (IDataStudio.cs:8-14, 31, 34; DataStudio.cs:11, 32-40): with data-studio.feature:7-8 and DataStudioSteps.cs:79-91. Keep serializer id 0 reserved.
- DataStudioOptions, its validator and the settings contributor (DataStudioSoftware.cs:17-24, 45-46, 56; DataStudioSettingsContributor.cs): only with line 27 changed to plain ISoftware.
- Marketplace card (MarketplaceStoreCatalog.cs:467-484): with D2a's sweep of openers of hidden screens; D11 later builds built-in cards through D1's filter.
- The three query verbs (IDataStudio.cs:22-29): only with the rebuild, and with rewrites of DataStudioSteps.cs:39-77, data-studio.feature:16-45 and DataStudioSourceFacts.cs:35-51.
- Built-in in-memory 'sqlite' source (SqliteDatabase.cs:25-76): only with the rebuild; DataStudioSourceFacts.cs:41-47 expects a row from it and the text 'clickhouse, sqlite'.
- Not deleted: ic_graph_canvas.dart and the GraphCanvas node. Markdraw uses them (MarkdrawScreen.cs:140) and UiKitV5NodeRoundTripFacts.cs:85 pins the node.

## Done when

1. M1: a test lists tiles on a default device and finds no data-studio; screen_read and window_open for data-studio answer 'not available' (D1a).
2. M1: a search of software/intochat/data-studio finds none of: orleans.db, workspace.db, Microsoft.Data.Sqlite, PIN-Vault, Qdrant, CSV. Release build and architecture tests pass.
3. M1: a unit test shows FileAssociationCatalog.Resolve('x.sqlite').AppId is 'files'. The Settings view JSON has no 'Import .sqlite' text; the Marketplace view has no Data Studio card.
4. M1: the E2E durability test passes without data-studio, and the eval fixture still has 50 cases with none pointing at data-studio.
5. Rebuild: with a fixture file of 30 columns and 300 rows, after a pick the Tables list shows its real tables; selecting one shows 100 rows and the text 'Showing the first 100 rows'.
6. Rebuild: running an UPDATE in the screen shows the error banner, and the SHA-256 of the stored copy is the same before and after.
7. Rebuild: data_studio_query_run with SELECT count(*) returns the real count; limit 500 returns at most 50 rows with truncated true; an unknown id fails with IsNotFound; bob cannot see alice's sources.
8. Rebuild: in C's integration host data_studio_query_run stops on an approval card; Allow once returns rows, Deny returns none. An eval case expects that tool for a file question.

## Depends on

**Steps of the existing plan**

- A1: one session per working tree. The other session's last commit (c12f420992) is in this package and in sqlite, postgres, clickhouse.
- D1, D1a: the Stage property and the refusal of hidden screens by every opener. M1 depends on both.
- D2: applies the stage (this brief asks Hidden, not Preview) and edits the shared E2E app list once.
- D2a: removes openers of hidden screens. This brief adds three it did not list: the file mapping, the store card and the Settings button.
- D3, D3a, D4: manifest from the descriptor, Qdrant strings in the spec and fakes (FakeDatabases.cs:20; data-studio.feature:34), untrue description text.
- D12, owner decision D-c: hide or bind. This brief needs the 'hide' answer for M2.
- D14 with C-S1: the dead 'Default Max Rows' field and how Settings shows contributed rows.
- A6: sources are saved through grain state (A6). Also: A6 brings back <home>/state/orleans.db, which is why the direct file read must be deleted first.
- A7: the one home folder, for the folder that holds copied database files (rebuild).
- B13: the pick-file control. It is the only way a file enters Data Studio (rebuild).
- B3, B4, B5: row default, page frame with MaxWidth 0, tree rows out of code style, literal font sizes (rebuild).
- B1, B2, B11: view fixture, goldens and the copy check for the rebuilt screen.
- C-A1, C-A2: the approval card and the honoured approval flag, for data_studio_query_run (rebuild).
- C-A3b, C-A3c: the generic screen tools; data-studio joins the Assistant's screen list after the rebuild.
- F5, F6: F5 trials a 16,384-token context and F6 tells the desktop each model's real context. The query tool's character cap should follow that number.

**Where the existing plan already covers this app, and where this brief differs**

- D2 lists Data Studio as Preview at M1 (D-honest-apps.md:247, 263). This brief says Hidden: D12, which removes the fakes, is M2. D2's tile-list test must drop 'Data Studio (Preview)'.
- D12 offers bind or hide (D-c). This brief picks hide for M2. The bind is not worth its M: the built-in SQLite source is an empty in-memory database (SqliteDatabase.cs:33).
- D12's bind builds the source list from the engine registry. The rebuild here lists only files the person added and the memory graph; registry engines return later.
- D3a removes Qdrant strings from this screen. The M1 delete pass removes the whole tab, so D3a keeps only the spec and fakes in this package.
- D4 rewords DataStudioScreen.cs:144. This brief also fixes DataStudioSoftware.cs:38 and csproj:5, which D4 does not list.
- A7 lists DataStudioScreen.cs:491 as a home reader to convert (A-base.md:383). The M1 pass deletes that method, so the item drops out.
- B8 tests that the window title for data-studio is 'Data Studio' (B-ui-kit.md:335). A hidden screen has no window; B8 needs another app for that test.
- D11 (M2) removes the store card through D1's filter. This brief removes it at M1: a card that opens a hidden app is a dead control.
- DESIGN.md section 3 lists rebuilding Data Studio as a non-goal. This brief agrees for M1 and M2 and describes the rebuild for after.
- C-A3c lets Tasks, Files and Memory join the screen list only after their screens are bound. The same rule is applied here.

**Shared work no step covers yet**

- Approval that depends on the answering model: ask only when tool results leave this computer and the paired cluster. RequiresApproval is one fixed flag (ISoftwareToolContributor.cs:8).
- A table that scrolls sideways and loads rows lazily. ic_data_table.dart has neither (lines 65-66, 101-139). Also used by Settings (ConnectionsScreen.cs:141). Needed before Ready, not before Preview.
- Delivering a document path to a plain screen. Files sends it (FilesScreen.cs:618-629); Flutter drops it for non-studio apps (intochat_app.dart:447-461). Needed for open-from-Files.
- A push from a grain to its open screen. Not needed for the rebuild: no tool changes data. Needed for saved queries. Today a screen re-reads on attach, own action or Refresh (Screen.cs:211).
- One confirm pattern for a person's own delete click (Remove source). ContentDialog exists (Overlays.cs); no shared rule says when to use it.
- A redrawn design frame for this screen. Workstream B redraws no app page (B-ui-kit.md, Not in scope).

## Size and risks

The M1 slice is S: one attribute, deletions and test edits in about ten files. The rebuild after M2 is L: a new screen, contract and grain, a tool contributor, the SQLite path rule, guard fix and real-file tests. It is XL only if the shared lazy table and open-from-Files are counted in; they are listed as shared work.

- Privacy, timed: if A6 keeps the old file name, the SQL tab would read <home>/state/orleans.db, every person's saved state, with no per-person routing (DataStudioScreen.cs:489-501). Delete before A6.
- Query rows go to whichever model answers. On a cloud model they leave the computer. Until a shared rule exists the query tool asks every time, which is slow to use.
- The cluster model reads 12288 tokens (eng/spark/docker-compose.pgx1.yml:91). One wide result can fill it. The tool needs a hard character cap.
- The read-only guard is a word list. It refuses valid reads and misses REPLACE (QueryReadOnlyGuards.cs:17-37). Safety comes from the read-only open, so engines without one stay out.
- A file source is a copy, because B13 sends content, not paths. Large databases hit the size limit and copies go stale. People used to TablePlus expect the live file.
- Another session commits in this package and in sqlite, postgres, clickhouse. Line numbers here will drift. A1 must come first.
- Hidden through M2 may surprise the owner: the store card and descriptions promised five engines. Say so plainly in the release notes.
- Most people have no SQLite files. Without the developer switch the app would look empty, so it stays developer-only even after the rebuild.
- Whether a running SQLite statement can be stopped was not verified. Until it can, one heavy query can hold a kernel thread.
- Name: 'studio' means an ArtCraft studio elsewhere in this product, and Data Studio is not one. That 'Data Studio' is also a Microsoft and Google product name is general knowledge, not checked.
- The sqlite package is also where A6 restores the state store. Rebuild items 3 and 9 touch the same folder and must follow A6.

## What the check changed

- Verdict changed from 'ship reduced at GoLive' to Hidden at M1 and M2, rebuild after. Reasons: the cross-app ruling, DESIGN.md's third cut, and D12's bind showing an empty in-memory database.
- 'SQL run reads the shared state file' corrected: no code writes orleans.db today, so the run creates an empty file (checker right). New finding: A6 restores a store that wrote exactly that file.
- 'Routing is uncommitted' was wrong: it is HEAD commit c12f420992. 'SQLite file reads are tested' was wrong: the only test reads '42' from a fake (FakeDatabases.cs:48-51).
- Invented kit parts removed: Page, Toolbar, Sidebar, Inspector, VirtualList, InlineStatus, Follow. The layout now uses SplitPane, HeaderBar, ListItem, TreeView, TextBox, DataTable, StatusBar, Drawer.
- Tools cut from 8 to 3 and renamed to the ruled pattern: data_studio_source_list, data_studio_table_list, data_studio_query_run. No tool adds a file: an import is person-only.
- Saved queries, 'added by Assistant', who-acted and live update dropped from the rebuild. With read-only tools the Assistant changes nothing, so none is needed yet.
- File open changed from 'a storage reference or path' to B13's pick-file control. The app works on a copy it stores and the engine takes no path from a caller. This closes the open-any-file hole.
- The query tool now asks first. The first brief said a read needs no approval; rows still go to the answering model, which may be off the computer.
- Every deletion is now paired with the test that pins it: E2E durability lines 14, 75-78, 108-111; Stage09 line 101; spec steps 79-153; DataStudioSourceFacts.cs:35-51.
- ic_graph_canvas.dart is kept: Markdraw and three test files use it. DataStudioOptions cannot go by deleting lines: the class must become plain ISoftware (checker right on both).
- 'WindowOpenRequested gains ItemId' dropped: it already carries DocumentPath and Files sends it. What is missing is delivery to a plain screen, now listed as new shared work.
- Dropped rules that do not exist in the repo: the '8-tool cap', the '256 KB view budget', error codes on ToolExecutionException (it has two flags), and the DB0050 item (the registry is not a grain).
- Three conflicting row limits became one rule: 100 on screen, 50 for tools. Font sizes are named by token and B5, not by number.
- Storage wording is now 'saved through grain state (A6)' with no engine assumed. Postgres is already off by default on devices; D2 turns ClickHouse off too.
- Done-when checks made testable: a hash for 'file unchanged', a named fixture, an eval case instead of 'the assistant calls', no wall-clock check, no contradiction about the empty state.
- Developer switch applied from the cross-app ruling: when the screen returns it is Category Developer, so only developer mode lists it. Memory keeps what people see of memory.
