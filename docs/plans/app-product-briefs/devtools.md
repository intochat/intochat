# DevTools

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Preview |
| **State when the core jobs are real (M2)** | Preview |
| **Size of this app's own work** | M |

## Verdict

DevTools is a launcher for three internal dashboards; it serves the people who build IntoChat and does nothing for a person who wants to chat with the cluster. Without the developer host, the status on every dashboard card is a fixed word, and half the package is two background services that nothing calls: one starts any program on the computer, the other posts to a port nothing in the repo serves and returns a made-up run id. When the packaged app starts its own kernel, the page addresses this screen builds point at port 0, so its one job likely fails there (read from code, not run). The first brief answered with a large rebuild, a new checker service and five tools; the approved plan already cut that checker, and Aspire's own tools already do those jobs. Delete the dead half now, keep one small true screen for developers, and give it no tools of its own.

## What it is for

DevTools lets the team that builds IntoChat open the internal developer pages this build serves and, when the developer host is running, see its services, read a log and restart one.

**Closest known product:** The resource list of the .NET Aspire dashboard, cut down to a page launcher. Nothing AI-native is added here: the Assistant uses the same screen through the generic screen tools from workstream C.

**The jobs it must do for real:**

1. See which developer pages this build really serves, and open one inside the window.
2. When the developer host (Aspire, started with --dev) is running: see each service with the state Aspire reports.
3. In that same case: read a service's recent log and restart it.

**Why these states:** M1: Preview in the Developer category, as step D2 already declares. D2 also turns developer mode off by default, so a normal person never sees the tile; a developer who sets the key sees a screen marked Preview. That is honest only if the M1 work below lands: the dead services are deleted, the fixed status words are removed, and a page whose address is not known is not offered. M2: still Preview. The three jobs become real and the screen is rebuilt, but two things stay unproven until a person checks a packaged build: whether the embedded pages still load after the owner-in-person check (E4b), and the Aspire path against a real developer host. Ready is a later call. It never leaves the Developer category.

## What is real and what is fake today

**Real**

- The screen registers and renders service cards; 'Open UI' shows an embedded web view with a back button (DevToolsScreen.cs:60-62, 266-364, 366-375). One spec covers it (devtools-secops.feature:9-12).
- A non-AOT build on local topology serves the Orleans dashboard, RelateDB studio and DevUI by default (KernelHost.cs:162-169; RuntimeHostExtensions.cs:274-283; DevUiHosting.cs:19-22, 52-64).
- The release packager publishes the desktop kernel without the AOT flag (tools/IntoChat.Release/Distribution/OsBundleStage.cs:265), so a packaged desktop build has those pages too. Read, not run.
- When Aspire's tool server answers, rows, states, log and restart come from Aspire (DevToolsScreen.cs:128-132, 223, 401, 416). No test runs this path (DevToolsSecOpsSteps.cs:99-101).
- Other packages can add a card. Orleans and Passenger do (OrleansSoftware.cs:92; PassengerSoftware.cs:47; sdk/IntoChat.Sdk.Connectors/IConnectorDescriptor.cs:26-29).
- Developer-category apps are left out of the launcher list for guests and when developer mode is off (AppVisibilityPolicy.cs:27-29; InstalledAppCatalog.cs:65).
- The embedded web view works on macOS and Windows. Other desktops get a 'not supported' card (ui/lib/controls/media/ic_web_viewport_io.dart:13-31).
- The web view's own bar already shows the address with copy and reload buttons (ui/lib/controls/media/ic_web_viewport.dart:80-101).
- A command sent to the screen, by a click or by screen_act, runs the same handler and pushes the new view to every open window (Screen.cs:53-86; ScreenDirectory.cs:120-160).
- DevContainerPool.ExecAsync really starts a process, limits the folder and strips secret variables (DevToolsNeurons.cs:53-106, 120-150). It is real, tested, and called by nothing.

**Fake or untrue**

- Statuses 'Active · Local Silo', 'Active · Microsoft Agent Framework DevUI', 'Active · Cypher 25 Property Graph' are fixed text (DevToolsScreen.cs:170,180,189), shown when Aspire gave no rows (141).
- The Orleans card's 'Healthy · Silo Active (PostgreSQL / pgrust)' is fixed text (software/microsoft/orleans/Internal/OrleansContributors.cs:13).
- 'Assistant Ready': the flag behind it is true in every source (DevToolsScreen.cs:173,183,192,243; OrleansContributors.cs:15; PassengerContributors.cs:17).
- Without Aspire, 'Refresh Health' checks nothing: it rebuilds the same fixed list and adds 1 to 'Checks: N' (DevToolsScreen.cs:377-389). With Aspire it does re-read the list.
- If Aspire answers with text the parser cannot read, the fixed cards are shown as connected, with Log and Restart for names Aspire does not know (DevToolsScreen.cs:131, 141, 203-206, 290-296).
- Errors are drawn as 'done': a failed restart puts its error text in StatusKind.Done (DevToolsScreen.cs:300, 358, 403).
- The fixed cards are added without asking whether the build serves the page. AOT builds and dashboard-off setups have none (RuntimeHostExtensions.cs:276-282; KernelHost.cs:55-57).
- Page addresses are guessed. The supervisor starts the kernel with ASPNETCORE_URLS 'http://127.0.0.1:0' (os/IntoChat.OS/Program.cs:161); the screen reads that value (DevToolsScreen.cs:100-113).
- So under the supervisor every page link points at port 0. With no value at all the screen falls back to a fixed 'http://127.0.0.1:5310' (line 112). Read from code, not run.
- The Passenger card opens a tool endpoint, not a page, in a web view (PassengerContributors.cs:16; DevToolsScreen.cs:152, 308-311).
- 'DevContainer' has no container: the backend is always OsNativeWorktree, OciContainer is unused, the 'warm pool' is a list of names (DevToolsNeurons.cs:12, 37-47; DevToolsContracts.cs:11-15).
- The CI run id is made up as 'run-{workflow}-{branch}' and the reply is ignored (CiRunnerHttpClient.cs:16-18). The repo's CI stack listens on 47291, not 8090 (eng/ci-runners/docker-compose.intochat.yml:14-17).
- Both options are validated and then unused: the CI address is hard-coded and the slot count is never read by the pool (DevToolsOptionsValidator.cs:10, 15; DevToolsSoftware.cs:58; DevToolsNeurons.cs:12).
- Capabilities 'devtools.devcontainer@1' and 'devtools.ci-runners@1' are declared (DevToolsSoftware.cs:34). A consumer: not found.
- Pop-out is asked for (DevToolsScreen.cs:310) but the web view shows that button only when there is no page (ic_web_viewport.dart:129-135), and sends a display name, not an app id (ic_view_host.dart:593).

## Design frame against the real screen

- How read: design from design/IntoChat.figcraft (document.json streamed with unzip -p; page 4902, frames 12286 and 12293). Code from source. Live screen and FigCraft MCP: not read (401). Nothing was run.
- Frame has 8 cards (nodes 12300-12363): Orleans, Aspire Dashboard, Agent Framework DevUI, PostgreSQL 17, Qdrant, RelateDB, ClickHouse, Docker. Code: 3 fixed cards plus contributors, or Aspire's list.
- Frame shows invented figures: 'Silo Healthy · 48 Grains', 'Primary · 4.2ms', '14.8k Vectors', '428 Entities', '6 Containers Up' (nodes 12304, 12331, 12340, 12349, 12367). Code has no such data.
- Frame prints an address on every card, for example 'http://localhost:8080' (node 12305). Code shows addresses in the detail grid and the web view bar only (DevToolsScreen.cs:283-284).
- 'Assistant Ready' pill is on every frame card (node 12301 and siblings) and in code (DevToolsScreen.cs:331). Neither is the target.
- Frame has no header row, no 'Refresh Health', no 'Checks' badge and no hint pill. Code adds all four (DevToolsScreen.cs:338-354).
- Frame cards are 294x198 with a 40 px logo. Code draws a Panel in a 3-column Grid with a 24 px logo and a raw gap of 12 (DevToolsScreen.cs:319-326, 361).
- Detail frame: 56 px bar with 'Back to Stack', a 1232x616 view, and a footer '... 127.0.0.1:11111 · 0 Deadlocks · 48 Active Grains' (nodes 12372-12378). The footer is invented.
- Code detail: back row, a diagnostics grid, then a web view fixed at 460 px high (DevToolsScreen.cs:273-311; ic_web_viewport.dart:107).
- Page title says '4 States'; only two DevTools frames exist (12286, 12293). Loading, empty and error frames: not found.
- Frame uses a Win32 title bar (node 12287). A macOS DevTools frame: not found.
- Frame has a Qdrant card (node 12336). Step D3a deletes the Qdrant package, so that card has no future.

## Target screen at M2

```text
DevTools   (Preview, Developer category; listed only with developer mode on)
+------------------------------------------------------------------------+
| HeaderBar  "DevTools"                                  [Check again]   |
+---------------------+--------------------------------------------------+
| SplitPane, leading  | SplitPane, trailing: the selected row            |
| ListItem rows       |                                                  |
|                     |  Orleans dashboard                               |
| > Orleans dashboard |  +--------------------------------------------+  |
|   Agent DevUI       |  | Viewport: the page itself. Its own bar     |  |
|   RelateDB Studio   |  | shows the address with copy and reload     |  |
|  - developer host - |  | (exists today).                            |  |
|   kernel   Running  |  +--------------------------------------------+  |
|   postgres Exited   |                                                  |
|                     |  Developer-host rows only:    [Log]  [Restart]   |
|                     |  CodeBlock: last log lines, never saved          |
|                     |  Banner, error tone: "Could not restart          |
|                     |  postgres. Nothing was changed."   [Try again]   |
+---------------------+--------------------------------------------------+
No rows:   EmptyState "This build serves no developer pages."
Linux:     the web view's own "not supported" card (exists today).
```

- Every part exists today: HeaderBar (Layout.cs:128), SplitPane (Layout.cs:120, used by six screens), ListItem (Display.cs:60), Viewport (Display.cs:246), EmptyState, Banner, CodeBlock.
- Root is a Column with MaxWidth zero, so B4's page frame gives it the full width; a web view must not be capped at 1200. Needs B4.
- Rows: ListItem with BrandAsset, Title, Selected and OnSelect. Subtitle carries Aspire's state word for developer-host rows only. No badge, no pill, no address.
- One header action, 'Check again', secondary. No primary button on this screen. Log and Restart are secondary and appear only on developer-host rows.
- Selecting a row changes only the selected id. It does not re-read services (today each click re-runs the full refresh, DevToolsScreen.cs:369).
- Data is read by the screen on open, on 'Check again' and after its own Restart. There is no service of its own behind it. Saved through grain state (A6): the selected row id only.
- How an open window shows an agent's change: the agent presses the same control through screen_act, the same handler runs, and Show pushes the view (Screen.cs:53-86). No new mechanism.
- A change made with Aspire's own tools, outside the screen, appears after the next 'Check again'. Nothing in code pushes it today; a timer is listed under later.
- Row names are plain: 'Orleans dashboard', 'Agent DevUI', 'RelateDB Studio'. Product names are allowed here: developer screens are exempt (design/DESIGN.md:55; B11).
- The web view keeps its fixed 460 px height in M2. Changing it touches a control shared with Browser, so it is ui-kit work (later).
- Cluster boxes and models never appear here. Cluster state lives in the cluster card in Settings (DESIGN.md 6.9, workstream F).

## Changes a person will notice

- List and detail in place of the card grid and 'Back to Stack': switching pages is one click.
- One header. Remove the second heading, the subtitle, three kinds of badge, the counter and the hint pills (DevToolsScreen.cs:278, 328, 331, 340-354).
- Show a state only when Aspire reported it. A page the kernel serves itself needs no status word.
- Errors say what happened, what did not change and one action (design/DESIGN.md:56-59), in a Banner with the error tone.
- Log and Restart exist only on rows that came from the developer host. Remove the two 'unavailable in standalone mode' banners (DevToolsScreen.cs:394-398, 409-413).
- A real empty state. Today the screen can never be empty because the three cards are always added when Aspire gives none.
- A page whose address is unknown is not offered as a web view; the row says so in one line.
- Readable keys so screen_read returns named controls: 'devtools.check', 'devtools.row.{id}', 'devtools.log', 'devtools.restart' (today 'btn:open-ui:{id}', DevToolsScreen.cs:332).
- Keep the selected row across 'Check again'. If that service is gone, select the first row.
- Set a minimum window size; none is declared today, so the window can shrink until the list and the page overlap (DevToolsScreen.cs:62; ScreenAttribute.cs:53-54).
- Remove the diagnostics grid: the web view bar already shows the address with a copy button, and a 'Resource ID' row tells a developer nothing new.

**Wording**

- 'DevTools Stack' (DevToolsScreen.cs:62, 363) and 'DevTools Stack Launchpad' (340) -> 'DevTools', once, in the header.
- 'Hanzhad DevTools' (DevToolsSoftware.cs:24) -> 'DevTools'.
- 'Hanzhad DevTools: DevTools Stack Launchpad, warm-pool DevContainer confinement, and CI runner pool over SecretHeaderBinding.' (DevToolsSoftware.cs:25) -> 'Open the developer pages this build serves.'
- 'Hanzhad DevTools: warm-pool DevContainer confinement and CI runner pool over SecretHeaderBinding.' (Hanzhad.Software.DevTools.csproj:5) -> the same new sentence.
- 'DevTools Stack Launchpad backed by official .NET Aspire MCP in dev mode ...' (DevToolsScreen.cs:83) -> the same new sentence. 'Open DevTools Stack Launchpad.' (86) -> 'Open DevTools.'
- 'Refresh Health' (DevToolsScreen.cs:343) -> 'Check again'.
- 'Open UI' (DevToolsScreen.cs:332) -> no button; clicking the row selects it.
- 'Back to Stack' (DevToolsScreen.cs:275) -> removed with the grid.
- 'Load Console Logs' (DevToolsScreen.cs:294) -> 'Log'. 'Restart Resource' (295) -> 'Restart'.
- 'Active · Local Silo', 'Active · Microsoft Agent Framework DevUI', 'Active · Cypher 25 Property Graph' (DevToolsScreen.cs:170,180,189) -> no text.
- 'Healthy · Silo Active (PostgreSQL / pgrust)' (OrleansContributors.cs:13) -> no text.
- 'Assistant Ready' / 'Owner Only' / 'Restricted' (DevToolsScreen.cs:278, 331) -> removed. 'Checks: N' (344) -> removed.
- 'Local runtime endpoints. Start with 'dotnet intochat.cs -d' ...' (DevToolsScreen.cs:342) and 'Standalone mode · Run 'dotnet intochat.cs -d' ...' (353) -> removed.
- 'Aspire MCP unavailable in standalone mode.' (DevToolsScreen.cs:396, 411) -> not shown; the buttons exist only where they work.
- 'Executed 'resource-restart' on '{id}'.' (DevToolsScreen.cs:403) -> 'Restarted {name}.' On failure -> 'Could not restart {name}. Nothing was changed.'
- '(no console log lines yet)' (DevToolsScreen.cs:419) -> 'No log lines yet.'
- 'Connected to .NET Aspire MCP (N live resources).' / 'Standalone kernel active (N local endpoints).' (DevToolsScreen.cs:386-387) -> removed.
- 'Aspire Dashboard: {url}' pill (DevToolsScreen.cs:349) -> a normal row named 'Aspire dashboard'.
- 'CI Runners API Key' and 'Stored in Ring-0 PIN-Vault.' (DevToolsScreen.cs:428-432) -> deleted with the settings section.
- 'Microsoft Orleans' (DevToolsScreen.cs:168; OrleansContributors.cs:11) -> 'Orleans dashboard'. 'Agent DevUI' and 'RelateDB Studio' stay.
- New: empty state 'This build serves no developer pages.' New: 'Developer host did not answer.' New: 'Page address is not known in this build.'

## How an agent uses it

**Today**

- The package has no tool contributor and no tool server of its own (DevToolsSoftware.cs:48-63).
- The built-in Assistant cannot read or press app screens today (DESIGN.md section 2, Assistant row).
- An outside agent on the MCP endpoint can list, read and press this screen (tests/IntoChat.Tests.E2E/Kernel/McpScreenUserJourneysFacts.cs:41-70).
- That path ignores developer mode: the screen directory lists from the app store, not from the filtered launcher list (ScreenDirectory.cs:72-79; AppVisibilityPolicy is used only in InstalledAppCatalog.cs:26).
- When Aspire's tool server is active, the Assistant is handed Aspire's own tools, restart included, with no approval wrapper (CapabilityRoutingContextProvider.cs:257-273).
- IDevContainerPool.ExecAsync and ICiRunnerPool.TriggerRunAsync are public contracts with no person-only mark (DevToolsContracts.cs:30-51). Whether an agent can reach them was not run.
- A press on the screen by any caller runs the same handler as a click, so an open window updates (ScreenDirectory.cs:120-160; Screen.cs:53-86).
- 'devtools_run_healthcheck' in an Assistant spec is one of many made-up distractor names, not a tool (SemanticToolBeltSteps.cs:35-72). Leave it.

**Target tools**

- No devtools_* typed tool at M1 or M2. The three jobs already exist as Aspire tools; a second set would break 'new in, old out' and has no contract of its own to call.
- screen_read(app:'devtools') -> title, view generation, rows and buttons by key (C-A3b). Only when the window is open and a developer added 'devtools' to the screen tool list. No approval.
- screen_act(app:'devtools', key, generation) -> presses 'Check again', a row, 'Log' or 'Restart'; returns the new view. Asks first on every call (C-A3c).
- list_resources() -> Aspire's own tool, present only while the developer host runs. Read only. Name as the code calls it (DevToolsScreen.cs:128); not run.
- list_console_logs(resourceName) -> Aspire's own tool (DevToolsScreen.cs:416). Read only.
- execute_resource_command(resourceName, commandName) -> Aspire's own tool (DevToolsScreen.cs:401). No approval wrapper exists for it; see needs_new_shared_work.

**Example**

A developer runs IntoChat with --dev, has the DevTools window open and 'devtools' on the Assistant's screen tool list.
Person: "Postgres looks down. Show me its log."
1. list_resources() -> postgres, state Exited.
2. list_console_logs({resourceName:'postgres'}) -> the last lines; the Assistant quotes the error in chat.
Person: "Restart it."
3. screen_read({app:'devtools'}) -> finds the key 'devtools.restart' on the selected postgres row.
4. screen_act({app:'devtools', key:'devtools.restart', generation}) -> approval card: "DevTools: press Restart on postgres". The person picks Allow once.
5. The screen's own handler restarts postgres and re-reads. The open window shows the new state. With Deny, nothing is called.

## Speed and load

- Log text is saved into screen state on every load, through Show (DevToolsScreen.cs:27, 417-420). Show it with ShowEphemeral and never store it.
- Every row click re-runs the whole refresh (an Aspire call plus every contributor) and then saves (DevToolsScreen.cs:369-370). Selecting must not re-read.
- Opening the screen waits for the Aspire call before the first paint, with no time limit of its own (DevToolsScreen.cs:91-95, 128). Give it a short limit and paint the static rows first.
- A web view is mounted for any selected row, even for a tool endpoint (DevToolsScreen.cs:308-311). Mount it only for a row that has a page.
- Cap the log at the last 200 lines before it goes into the view; today the whole reply is put in one CodeBlock (DevToolsScreen.cs:305, 419).
- Deleting the two pool services removes two saved-state records and one HTTP client that are created for nothing.

## Work

**For M1**

1. D2 sets Stage = Preview on the screen (DevToolsScreen.cs:62) and makes developer mode off by default (AppVisibilityPolicy.cs:40). This brief needs nothing more for hiding.
2. Delete both pool services and their saved state: the whole file software/hanzhad/devtools/Internal/DevToolsNeurons.cs. No caller outside the package.
3. Delete Internal/CiRunnerHttpClient.cs and its registration (DevToolsSoftware.cs:53-58). It posts to port 8090, which nothing in the repo serves.
4. Delete Contracts/DevToolsContracts.cs and Internal/DevToolsOptionsValidator.cs. In the same change edit DevToolsSoftware.cs:18, 31, 33, 45-46 so the package still builds.
5. Those edits: plain ISoftware, NeuronTypes = [DevToolsScreen], ContractsAssembly = typeof(IDevToolsScreen).Assembly, no BindOptions.
6. Delete the two unused capabilities and the CI key (DevToolsSoftware.cs:34, 36-42) and the settings section (DevToolsScreen.cs:424-435; DevToolsSoftware.cs:62).
7. Delete spec scenario 1 and its steps (devtools-secops.feature:3-7; DevToolsSecOpsSteps.cs:16-19, 24-76, 141-144). Rename the feature: it no longer tests confinement.
8. Truth, screen: remove the three fixed 'Active' lines (DevToolsScreen.cs:170,180,189), the 'Assistant Ready' badges (278, 331) and the 'Checks: N' badge (344).
9. Truth, Orleans card: remove 'Healthy · Silo Active (PostgreSQL / pgrust)' (OrleansContributors.cs:13). It is fixed text, and wrong once A6 picks the store.
10. Truth, errors: a failed restart or an error text is shown with the error tone, never StatusKind.Done (DevToolsScreen.cs:300, 358, 403).
11. No guessed address: drop the 'http://127.0.0.1:5310' fallback (DevToolsScreen.cs:112). If the address is missing or its port is 0, show the row with one line and no web view.
12. Remove the shell command from screen text (DevToolsScreen.cs:342, 353) and fix the package and bundle descriptions that still name the deleted parts (see copy fixes).
13. Update scenario 2 in the same change: it asserts the click counter and the old heading (DevToolsSecOpsSteps.cs:82-97, 124, 129).
14. Land the deletions before the first build that keeps data (A6), so no rows are ever saved under 'devtools-devcontainers' or 'devtools-ci-runners'.
15. Send to A15: README.md:102 and :133 and docs/specs/isolation-and-custody.md:27 still promise hanzhad/devcontainers and ci-runners.

**For M2**

1. Shared first: the Viewport resolves a relative address on the client (new shared work, below). Without it the screen cannot open a page in a packaged build.
2. Rows only for pages the build serves. Delete the three fixed cards (DevToolsScreen.cs:164-192); every row comes from an IDevStackServiceContributor.
3. The kernel host registers those contributors where it already decides to serve each page: RuntimeHostExtensions.cs:212-217 (Orleans, RelateDB) and DevUiHosting.cs:42-49 (DevUI).
4. Remove the always-on Orleans registration (OrleansSoftware.cs:92) and delete the Passenger contributor (PassengerContributors.cs:6-18; PassengerSoftware.cs:47): it is not a page.
5. Contributors return a relative path ('/orleans/'). Delete ResolveKernelBaseUrl and ResolveRelativeUrl (DevToolsScreen.cs:100-113, 251-252) once step 1 has landed.
6. Rebuild Render in DevToolsScreen.cs: a full-width Column with one HeaderBar and a SplitPane; ListItem rows on the left; the selected row's Viewport on the right.
7. Delete with the old layout: the card grid, 'Back to Stack' and its signal (35-36, 275, 373-375), the diagnostics grid (279-287), both hint pills (347-354).
8. Developer-host rows: keep the one parser (DevToolsScreen.cs:200-249) and show Aspire's state word as the row subtitle. No state is shown for the static page rows.
9. Build both Aspire argument payloads with a serializer (D12). Today they are joined strings; a quote in a name breaks the call (DevToolsScreen.cs:400, 415).
10. If Aspire answers with text the parser cannot read, show 'Developer host did not answer' and no Log or Restart (today: fixed cards shown as connected, lines 131, 141).
11. Log text and result messages are shown with ShowEphemeral and never saved. Screen state keeps only the selected row id (drop fields 1-3 at lines 25-27; do not reuse their ids).
12. Delete the click counter: DevToolsScreen.cs:381 and sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:128, with its listener in the spec.
13. Restart becomes a plain secondary button that runs on the person's click. The Assistant's press goes through screen_act, which always asks (C-A3c).
14. Keep StatusSummary and AssistantAccessible on DevStackServiceDescriptor, stop reading them, mark them obsolete (DESIGN.md 6.13). Fix UiKitV5NodeRoundTripFacts.cs:159-160.
15. Set the title 'DevTools' and a MinWidth and MinHeight on the [Screen] attribute (none today, DevToolsScreen.cs:62). Give every control a stable readable key.
16. Rewrite Specs/ as four scenarios: no rows; one static row opens its page; developer-host rows with log and restart; a failed call. Use a stub tool provider (pattern: ArtCraftSteps.cs:88).
17. Add the DevTools view to B1's fixtures and B2's goldens; delete the hand-written fixture in ui/test/slice10_apps_v5_test.dart:126-147.

**Later**

- Ready, still Developer category: after a person has opened each page on a packaged Mac and Windows build with E4b in place, and after one run against a real developer host.
- Or delete the package: with the developer host on, Aspire's own dashboard already lists services, logs and restart. Owner call after M2, once the team has used both.
- Web view fills the pane instead of a fixed 460 px height (ic_web_viewport.dart:107). It is shared with Browser and inline cards, so it is ui-kit work, as an option.
- An 'Open in browser' action, needed on Linux where the embedded view is not supported. The shell method exists with no caller (desktop_window_service.dart:378).
- Refresh on a timer while the window is open. AspireMonitor shows the pattern with a grain timer. Not needed while 'Check again' exists.
- Typed tools only if Aspire's own tools leave the Assistant: devtools_list, devtools_log_read, devtools_restart (asks first), on one contract the screen also calls.
- Redraw the FigCraft frame with four real states. Redrawing app pages is a non-goal of this iteration (DESIGN.md section 3).

## What gets deleted

**Safe to delete in M1**

- software/hanzhad/devtools/Internal/DevToolsNeurons.cs, whole file. Searched software, sdk, os, tests, ui, tools, eng, framework: no user outside the package. Goes with spec scenario 1.
- software/hanzhad/devtools/Internal/CiRunnerHttpClient.cs and DevToolsSoftware.cs:53-58. Only user is CiRunnerPool, deleted with it.
- software/hanzhad/devtools/Contracts/DevToolsContracts.cs, whole file. Users are the pools, the validator and DevToolsSoftware.cs:18, 33, 45-46, all edited in the same change.
- software/hanzhad/devtools/Internal/DevToolsOptionsValidator.cs. Only user is DevToolsSoftware.cs:18.
- DevToolsSoftware.cs:34 (two capabilities) and 36-42 (CI secret). No consumer of either name found in the repo.
- DevToolsScreen.cs:424-435 (DevToolsSettingsContributor) and DevToolsSoftware.cs:62. Its one field is the CI key; no other file names it.
- Specs deleted with the pool: devtools-secops.feature:3-7 and DevToolsSecOpsSteps.cs:16-19, 24-76, 141-144.
- Hanzhad.Software.DevTools.csproj:22, the Sdk.Secrets reference: no source file in the package names IntoChat.Sdk.Secrets. Confirm with the Release build.
- DevToolsScreen.cs:112, the fixed 'http://127.0.0.1:5310' fallback, replaced by 'address not known'.

**Delete only together with its replacement**

- DevToolsScreen.cs:164-192 (three fixed cards): only together with kernel-registered contributors and a rewritten spec; scenario 2 clicks the fixed 'orleans' card (DevToolsSecOpsSteps.cs:99-112).
- DevToolsBackToStack and the grid (DevToolsScreen.cs:35-36, 275, 361, 373-375): only with the new layout and the rewritten scenario 2 (DevToolsSecOpsSteps.cs:118-129).
- ResolveKernelBaseUrl and ResolveRelativeUrl (DevToolsScreen.cs:100-113, 251-252): only after the Viewport resolves relative addresses on the client. Until then they are the only source.
- HealthCheckCount (DevToolsScreen.cs:25, 344, 384) and the counter (IntoChatTelemetry.cs:128; DevToolsScreen.cs:381): with the spec listener (DevToolsSecOpsSteps.cs:21-22, 82-97, 124).
- StatusBanner and ConsoleLogTail (DevToolsScreen.cs:26-27): with the move to ShowEphemeral. Keep field id 0; never reuse ids 1-3.
- PassengerDevStackContributor (PassengerContributors.cs:6-18; PassengerSoftware.cs:47): with the rule 'rows are pages'. Its only reader is DevToolsScreen.cs:146-161.
- OrleansSoftware.cs:92 (always-on registration): with the kernel registering the Orleans row where it decides to serve the page. All three edits land in one change.
- BrandAssetFor (DevToolsScreen.cs:254-264): keep while Aspire rows need a logo; its Qdrant line (258) goes with D3a.
- DevToolsSoftware.cs:35 (loopback egress hosts): with the HTTP client, if the Release build and the spec pass without it. The screen itself makes no HTTP call.
- Hand-written fixture ui/test/slice10_apps_v5_test.dart:126-147: with the B1 fixture of the new screen.
- Do not delete: StatusSummary and AssistantAccessible on DevStackServiceDescriptor (public in Sdk.Connectors, DESIGN.md 6.13), and SemanticToolBeltSteps.cs:72 (another package's distractor list).

## Done when

1. M1 test (D2's): IInstalledApps.List() on a default device configuration has no DevTools; with IntoChatOS:DeveloperMode=true it lists DevTools with the Preview marker.
2. M1: a search of software, sdk, os, tests, ui and tools finds no DevContainerPool, CiRunnerPool, CiRunnerHttpClient, 'ci_runners' or 'Assistant Ready'. Release build and architecture tests pass.
3. M1 spec: with DevTools loaded alone, the view JSON has no 'Active', no 'Checks:' and no '127.0.0.1:5310'; with ASPNETCORE_URLS set to port 0 it has no Viewport node.
4. M2 spec: with no contributor and no Aspire the view holds the empty state and no row. With one stub contributor it holds one row, and selecting it adds a Viewport with the relative path.
5. M2 spec, stub tool provider: rows carry the states the stub returned; pressing Restart on a service named a"b sends JSON that parses and carries that name; exactly one call is made.
6. M2 spec: when the stub fails, the view holds a Banner with the error tone and the words 'Nothing was changed', and no status marked done.
7. M2 spec: after 'Log' is pressed and the screen is activated again, the view holds no log text (log is not saved).
8. M2, by hand on a packaged Mac build with developer mode on: each listed row opens its page inside the window. Needs a person; it also settles the port-0 and sign-in risks.

## Depends on

**Steps of the existing plan**

- D1: the Stage property. D1 also takes 'gallery' and 'uikit' off the developer list, which answers the first brief's Smart Gallery worry.
- D2: declares this screen Preview and makes developer mode off by default (AppVisibilityPolicy.cs:40). This is the whole 'hide it from normal people' job.
- D4: the sweep of untrue strings and its check. Its list does not name DevTools; add the fixed status strings so they go in M1, not with D12 in M2.
- D3a: deletes Qdrant, including this screen's Qdrant logo line (DevToolsScreen.cs:258). Land it before the M2 rewrite.
- D12: its DevTools half (true labels, serializer for the two Aspire payloads) is the start of this brief's M2 work.
- A6: saved grain state. Delete the two pool services before the first build that keeps data.
- B1, B2: the view fixture and golden for the rebuilt screen. B4: page frame; this screen asks for full width.
- B11: exempts devtools files from the internal-terms check, so product names like Orleans may stay on this screen.
- C-A3b, C-A3c (with C-A1, C-A2): the Assistant's screen_read and screen_act with the approval card. 'devtools' is not on the default list; a developer adds it.
- E4b: the owner-in-person check. After it, check that the embedded pages still load; the Orleans page refuses a request with no caller (OrleansSoftware.cs:125-128).
- A15: document corrections for README.md:102, :133 and docs/specs/isolation-and-custody.md:27.
- Workstream F: no step needed. F-spark.md does not mention this package, and cluster state must not be added here.

**Where the existing plan already covers this app, and where this brief differs**

- D2 already hides DevTools from normal people (developer mode off by default) and marks it Preview. The first brief's 'hide it' and 'default off' items are that step, not new work.
- D12 already makes the labels true and fixes the Aspire payloads. This brief keeps that and moves the string removal to M1 through D4, so nothing untrue shows in M1.
- D12 reads configuration flags (AppVisibilityPolicy.cs:63-69). Goes further: an unset flag counts as on there, and a flag cannot know an AOT build has no page (RuntimeHostExtensions.cs:276-282).
- So this brief takes rows from what the kernel host registers at the two places it already decides (RuntimeHostExtensions.cs:212-217; DevUiHosting.cs:42-49). The os/ edit needs A's lane review.
- D12's review cut the HTTP probe. This brief agrees and drops the first brief's checker service and its 10-second polling.
- D14 removes settings rows nothing reads but does not list the DevTools CI key row. This brief deletes it in M1 with the client that used it.
- D1a refuses only screens declared Hidden. DevTools is Preview, so outside agents can still read and press it with developer mode off. The plan is silent on that; see new shared work.
- DESIGN.md section 11 gives the Assistant three fixed tools and typed tools only for high-value actions. This brief agrees: DevTools gets none.
- D's decision table sizes DevTools 'with D12'. This brief adds the deletion of the two pool services, which no D step names; D3 and D4 do not cover them.

**Shared work no step covers yet**

- Viewport: resolve a relative address on the client. The Flutter control already takes a base address (ic_web_viewport.dart:36-45) but the host never passes one (ic_view_host.dart:587-595). Owner: B.
- A rule, and a wrapper, for tools that come from a tool-server package and change something, such as Aspire's execute_resource_command. C-A2 covers contributed tools only.
- Owner decision: should the screen directory obey developer mode, so an outside agent cannot read a developer screen when the mode is off (ScreenDirectory.cs:72-79)? Small, in D's lane.
- Later: a Viewport option to fill its pane, and an 'open in browser' action wired to the existing shell method (desktop_window_service.dart:378). Both are shared with Browser. Owner: B.

## Size and risks

M1 is S: about 300 lines deleted across six files, a handful of strings removed, one spec scenario dropped and one updated. M2 is M: one 435-line screen rewritten as a smaller one, its spec rewritten as four scenarios, and small edits in Orleans, Passenger, the kernel host, the telemetry class, one unit test and one Dart test. The first brief's plan was L (a new service, five tools, nine kit parts that do not exist); that work is cut, not moved. Shared steps are not counted here. Nothing was built or run for this brief.

- Port 0: under the supervisor the page addresses likely cannot load (Program.cs:161; DevToolsScreen.cs:100-113). Read from code, not run. Check on a packaged build before M1 wording is final.
- Sign-in: the Orleans page answers 'unauthorized' with no caller (OrleansSoftware.cs:125-128). After E4b a loopback request is no longer the owner. How the web view signs in: not found.
- The Aspire path has never run in a test. Tool names and reply shape are what the screen expects (DevToolsScreen.cs:128, 200-249), not a recorded reply. Record one from a real developer host.
- DevStackServiceDescriptor is public in Sdk.Connectors and the private cloud repo could not be read. Keep its fields; only stop reading them.
- Deleting IDevContainerPool removes the only tested 'run a command in a folder with secrets stripped' code, while README.md:133 still promises that tier. It stays in git history.
- The embedded pages are third-party: they ignore the app themes and will never match. Acceptable only in the Developer category.
- Builders will ask to add cluster boxes or models here. Refuse: that state belongs to the cluster card in Settings.
- If the team keeps using Aspire's own dashboard instead, the M2 rebuild is wasted. Ask the two to five builders before starting it; deleting the package is a fair outcome.
- D-honest-apps.md was edited by another session while this brief was written (D2 gained the developer-mode default). Step text here matches the 05:34 version.
- The live screen and the FigCraft MCP could not be read (401). Screen facts come from source, design facts from the committed file.

## What the check changed

- Cut the new DevServices service and its HTTP health check. D12's review already cut the probe; rows now come from what the kernel registers, states only from Aspire.
- Cut all five devtools_* tools. Aspire's tools already reach the Assistant (CapabilityRoutingContextProvider.cs:257-273); the agent path is screen_read and screen_act from workstream C.
- Removed invented kit parts (Page, Toolbar, Sidebar, VirtualList, Inspector, InlineStatus, ContentState, Follow). The sketch uses HeaderBar, SplitPane, ListItem, Viewport, EmptyState, Banner.
- Split the verdict by milestone: M1 Preview behind D2's developer-mode default plus deletions (S); M2 a small rebuild (M). The first brief held the app back yet gated it on an L rebuild.
- Corrected the AOT claim: the packager publishes the desktop kernel without AOT (OsBundleStage.cs:265), so a packaged local build does serve the three pages. Only AOT builds lack them.
- New finding neither earlier pass had: the supervisor passes port 0 and the screen builds page links from it (Program.cs:161; DevToolsScreen.cs:100-113).
- Fixed unsafe deletions: keep the descriptor's two fields (used by UiKitV5NodeRoundTripFacts.cs:159-160, public SDK); keep SemanticToolBeltSteps.cs:72; keep the address helper until replaced.
- Made the options deletion buildable: DevToolsSoftware.cs:18, 31, 33, 45-46 change in the same commit, and scenario 2 is rewritten with the layout it asserts.
- Corrected 'fixed cards always added' and 'Refresh checks nothing': the cards appear only when Aspire gave no rows (line 141), and with Aspire the refresh re-reads its list.
- Corrected 'agents can only use screen tools': with Aspire active the Assistant also gets Aspire's restart tool with no approval wrapper. Listed as new shared work.
- Dropped the 'no address, id or MCP on screen' check. Developer diagnostics are exempt (design/DESIGN.md:55; B11), and the web view bar already shows the address.
- Dropped approval on the person's own Restart click. Restart is not on the agreed ask-first list; the Assistant's press still asks through screen_act.
- Dropped 'reuse Aspire's parser': it returns no page address. Dropped 'register where pages are mapped': that runs too late; register where the kernel decides at build-up time.
- Corrected the risk 'hiding breaks the E2E tests': screen_list ignores developer mode today, so those tests keep passing until the directory obeys it.
- Corrected 'CI server not in the repo': a CI stack exists on port 47291; only port 8090 and the path api/v1/runs have no server.
