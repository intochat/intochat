# Workstream D: Honest apps (bind, mark Preview, hide or delete)

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever the two differ.
- **Milestones (DESIGN.md section 8):**
  - **M1 Honest preview:** D1, D1a, D2, D2a, D3, D3a, D3b, D4, D5.
  - **M2 Daily loop and LAN cluster:** D4a, D6, D6a, D7, D8, D9, D10, D11, D12, D13, D14, D14a. D4a is the one step outside the master's "D1 to D5" range for M1: it uses the scanner that step B11 builds in M2 (see Risks).
  - **Cut:** D15 (Gallery bind). D12 and D13 are third in the master's cut order (DESIGN.md section 9); cut there means the screen is hidden and not bound.
- **Related draft:** [docs/plans/app-product-briefs](../app-product-briefs/00-index.md) says what each app is for and what state it is in at M1 and M2. It changes no milestone here. See "The app product briefs" below.
- **Read at:** DESIGN.md was first written against branch `mac-optimizations` at `05e5e1ffa6`. This file, like the other workstream files, was read one commit later, at `c12f420992`.
- **How this file was produced:** the workstream design was edited against its review and against DESIGN.md section 6. Every fact below was read from code or git history at `c12f420992`. Nothing was looked up in public documentation for this workstream. Nothing was built or run, so this file says what the code shows, not how it behaves. After the builder check and the consistency check the file was brought in line with the rewritten DESIGN.md. A recheck then found mismatches between the files, each was ruled on, and a second pass applied those rulings here. The last section lists each change of both passes.

---

## Goal

After this workstream, no listed screen outside Chat and Settings states something untrue. Every package this workstream assessed is in exactly one declared state:

- **Ready**: bound to its real backend.
- **Preview**: it does something real, it is marked Preview, and its false claims are gone.
- **Hidden**: not listed anywhere, and every way of opening it is refused. A Hidden screen may keep untrue strings in its source until it is bound or rewritten; nobody can open it.
- **Deleted.**

The state is one declared property, not scattered edits. This is goal G5 of the master design.

Three limits, stated so the goal is not read as more than it is:

- Eight packages were not assessed and get no decision here. The last table under "Decision table" names them.
- The check that keeps untrue statements out (D4, D4a) covers this workstream's Ready and Preview screens and descriptors. Its count may stay above zero for statements that a named test proves.
- Between the end of M1 and the bind steps of M2, Preview screens still hold seeded rows and controls that do nothing, behind the Preview mark.

## What is true today

Each line was opened again for this edit. Paths are relative to the repository root.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | The `[Screen]` attribute has no readiness property. | `sdk/IntoChat.Sdk.UI/Screens/ScreenAttribute.cs:41-58` |
| 2 | A "do not list" flag already exists: `Headless` on the screen spec. Only three listing functions read it. No screen sets it. | `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareScreenSpec.cs:24`; readers at `software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs:77,113`, `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:173`, `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:197`; the unused `headless` parameter at `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareAppPackage.cs:32,48`; `git grep "headless: true"` finds nothing |
| 3 | The three tile lists do not agree. Only the main one applies the visibility policy. The two fallbacks check `Headless` only. | `software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs:64-65`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:165-197`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:183-215` |
| 4 | Packages already have an off switch and a default-off list. | `sdk/IntoChat/Software/SoftwareConfiguration.cs:14-22` (default on); `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:132-145`; `os/IntoChat.OS/Boot/OsTopologyDefaults.cs:12-22` (list, device topologies only), applied at `os/IntoChat.Kernel/KernelHost.cs:34` |
| 5 | Visibility is partly hardcoded id lists. The id `gallery` in the developer list collides with Smart Gallery. Developer mode defaults to on for every topology except cloud, and nothing sets it. | `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:15-16,40`; `software/intochat/gallery/Internal/GalleryScreen.cs:122`; `sdk/IntoChat.Sdk.Sandbox/Apps/AppAliases.cs:16-17` |
| 6 | Every view read, view stream, screen action and screen directory call resolves the screen through one function. It has no readiness check. | `software/intochat/ui/Internal/Shell/Screens/ScreenViewResolver.cs:34-53`; callers at `software/intochat/ui/Internal/Shell/Shared/ScreenViewEndpoints.cs:184,258,305`, `software/intochat/ui/Internal/Shell/Shared/ScreenActionEndpoints.cs:122,177`, `software/intochat/ui/Internal/Shell/Screens/ScreenDirectory.cs:95` |
| 7 | Every "open this window" signal reaches the client through one stream. The Assistant's `window_open` tool publishes that signal for any id it is given. | `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs:67-82`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:370-374,426` |
| 8 | Flutter has no dock. The only consumer of tiles is the tray flyout. It shows the first eight tiles and the first word of each title. The tile model has four fields and no stage. | `ui/lib/shell/tray_flyout_screen.dart:27-31`; `ui/lib/runtime/transport/kernel_client.dart:12-23,480-493`; `ui/lib/controls/overlays/ic_system_tray_flyout.dart:11-23` |
| 9 | Two pairs of screens share a Dock index. | Notes and Browser at 7: `software/intochat/notes/Internal/NotesScreen.cs:90`, `software/intochat/browser/Internal/BrowserScreen.cs:82`. Tasks and Gallery at 8: `software/intochat/tasks/Internal/TasksScreen.cs:97`, `software/intochat/gallery/Internal/GalleryScreen.cs:67` |
| 10 | Onboarding and the vault sheet are registered as ordinary screens, so they are tiles today. Both are opened on purpose from other screens and from the shell. | `software/intochat/settings/Software.cs:63,65`; `software/intochat/settings/Internal/Panes/OnboardingScreen.cs:114`; `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:50`; openers at `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs:161`, `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:60,238`, `ui/lib/shell/intochat_app.dart:318,507` |
| 11 | A Settings row advertises pairing "for E2EE DMs and Spaces" and opens Mesh Devices. | `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:175-179` |
| 12 | Tasks shows a seeded list, calls the ledger only on add, invents a run id when delegation has no orchestrator, and has a subtask model the ledger does not have. The ledger's answer method carries the existing person-only attribute, the ledger checks it, and the method has no caller outside specs. | `software/intochat/tasks/Internal/TasksScreen.cs:21-33,83-84,102-105,135,141,364,402-407,433`; `software/intochat/tasks/Contracts/ITasks.cs:70-104` (the attribute at line 93); `software/intochat/tasks/Internal/TaskLedger.cs:194-204` (the check at line 202) |
| 13 | The attach hook of a screen runs only when the first observer subscribes. | `sdk/IntoChat.Sdk.UI/Screens/Screen.cs:215-221` |
| 14 | Memory shows seeded items, a fixed "100%" metric, "384-D Pointer Only", an Export button that only writes a banner, and "Cryptographically tombstoned". The chat path calls the same `SearchAsync` the screen would use. | `software/intochat/memory/Internal/BrainMemoryScreen.cs:78,108,121,128,148,218,350-355,392,403`; `software/intochat/memory/Internal/BrainMemory.cs:87,210` |
| 15 | Files reads a whole file and hashes it on every selection. The sidebar is a fixed list that always shows Google Drive, IntoChat Cloud and Shared via Mesh. Streaming read is marked host-local only; ranged read exists. | `software/intochat/files/Internal/FilesScreen.cs:583-602`; `software/intochat/files/Internal/FilesCatalogBuilder.cs:333-339,423-425`; `software/intochat/files/Internal/FilesViewBuilder.cs:314-319`; `sdk/IntoChat.Sdk.Storage/IStorage.cs:25-26,37-38`; `software/intochat/files/Internal/LocalDiskStorage.cs:209-219` |
| 16 | Calculator declares a 380 by 540 window and a split-pane root. The Flutter test named after it builds its view by hand. | `software/intochat/calculator/Internal/CalculatorScreen.cs:44,216`; `ui/test/productivity_v5_suite_test.dart:116` |
| 17 | Calls shows an "E2EE" button and an SFrame inspector, and Record, camera, share and Copy Link controls. Copy Link only writes a banner. Dock actions carry no intent. On a default device no LiveKit server is configured. The Flutter engine label says "LiveKit E2EE". | `software/intochat/calls/Internal/CallsScreen.cs:187,249,264-269,538-541,724-727`; `sdk/IntoChat.Sdk.UI/Controls/Media.cs:7`; `software/intochat/calls/Internal/CallsLiveKitRuntime.cs:618-622`; `ui/lib/runtime/media/call_media_controller.dart:346,359` |
| 18 | Notes seeds developer pages and has a fixed-length "voice note" button and a draft button. Browser uses another company's product name and shows two safety badges and a canned summary. | `software/intochat/notes/Internal/NotesScreen.cs:95-130,229,248`; `software/intochat/browser/Internal/BrowserScreen.cs:82,102,105,117,181,189,242` |
| 19 | Marketplace says "Installed & verified.", "Signed package from" and "Install verified package". Install-by-link builds a card from the address and downloads nothing. Two catalog sources name hosts or claims that do not exist. Several connector cards are static entries. | `software/intochat/marketplace/Internal/MarketplaceScreen.cs:534,615-667`; `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs:95,133,169,486,607`; `software/intochat/marketplace/Runtime/Workspace/Marketplace/BuiltInKnowledgePacksAndPresets.cs:114,119` |
| 20 | Data Studio's vector and graph tabs are literals. Its SQL tab opens its own SQLite connection and does not call the Data Studio backend. The backend's routing by source is committed on this branch (`c12f420992`) and is not on `master`. DevTools prints "Active" as a literal. | `software/intochat/data-studio/Internal/DataStudioScreen.cs:129-130,359-369,421-456`; `software/intochat/data-studio/Internal/DataStudio.cs:23-24,43-46`; `software/hanzhad/devtools/Internal/DevToolsScreen.cs:170,180,189` |
| 21 | Markdraw's screen keeps its own seeded arrays. Export only writes a banner. The Assistant tool returns the same three boxes whatever it is asked, and defaults to board `arch-v1`. The canvas grain is keyed by board id. | `software/intochat/markdraw/Internal/MarkdrawScreen.cs:66-73,246-247`; `software/intochat/markdraw/Internal/MarkdrawToolContributor.cs:33-54`; `software/intochat/markdraw/Internal/MarkdrawCanvas.cs:92-95`; contract at `software/intochat/markdraw/Contracts/IMarkdrawCanvas.cs:47-67` |
| 22 | Gallery seeds four demo assets with invented OCR text. The Flutter grid draws only bundled assets. | `software/intochat/gallery/Internal/GalleryScreen.cs:72-112`; `ui/lib/controls/media/ic_media_grid.dart:55-62` |
| 23 | The shared Google connection is named "Drive & Gmail" and asks for two Gmail scopes. It lives in the Drive package. | `software/google/drive/Internal/GoogleConnection.cs:35,47-50` |
| 24 | Qdrant is referenced from 29 files outside documents: the package itself, the solution, the Kernel project, the Aspire host, four test files, the cluster unit file, the Kernel Dockerfile, Data Studio, DevTools, the Marketplace catalog, one Assistant spec fixture, two Flutter assets and the asset resolver. Memory registers a pgvector store with an in-memory graph and does not use Qdrant. | `git grep -il qdrant`; for example `IntoChat.slnx:142-143`, `os/IntoChat.Kernel/IntoChat.Kernel.csproj:107`, `tools/IntoChat.Aspire/AppHost/AppHost.cs:11-60`, `eng/spark/intochat-spark.service:27`; `software/intochat/memory/MemorySoftware.cs:54,57` |
| 25 | 16 `software.json` files exist. The cloud one carries a forbidden legacy `IntoChatOS:Modules` key. Eight manifests name a script file that is not on disk. The engineering package is one manifest. | `git ls-files 'software/**/software.json'`; `software/intochat/cloud/software.json`; manifests of tasks, calculator, markdraw, spaces, data-studio, github, linear, engineering |
| 26 | The Usage screen exists and is opened by two buttons that sit in files owned by workstream C. | `software/intochat/ui/Runtime/Shell/Usage/UsageApp.cs:121`; `software/intochat/chat/Internal/ChatScreen.cs:1556`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:1630` |
| 27 | The Spaces package registers services the OS relay uses, so the package cannot be switched off. | `software/intochat/spaces/SpacesSoftware.cs:66-70` |
| 28 | The existing architecture scanner matches whole files, not string literals. A Dart copy test already exists. | `tests/IntoChat.Architecture.Tests.Unit/ArchitectureSourceScanner.cs:115-124`; `ui/test/architecture/ui_copy_and_error_hygiene_test.dart` |
| 29 | The memory graph contract has three methods and no delete. Forget removes the ledger entry and its vector and leaves the graph node. The only implementation of the graph is the in-memory one. | `sdk/IntoChat.Sdk.Memory/IMemory.cs:75-81`; `software/intochat/memory/Internal/BrainMemory.cs:74-85`; `software/intochat/memory/Internal/InMemoryZettelGraph.cs:6-31`; `software/intochat/memory/MemorySoftware.cs:57` |
| 30 | In the open posture on a local host, a request from the loopback address is given the caller kind "person". | `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:50-72` |
| 31 | The developer mode default is keyed on topology only. Nothing in the visibility policy tells a packaged build from a source build. The `--dev` launch is read in the launcher. The launcher is called only from the source entry, and it starts the kernel on two paths: directly, and through the Aspire host for `--dev`. | `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:40`; `os/IntoChat.OS/Boot/IntoChatLauncher.cs:47,77,84`; `intochat.cs:10` |

## Approach

**One declared property, carried by what already exists (DESIGN.md 6.8).**

- A screen declares `Stage = Ready`, `Preview` or `Hidden` on its `[Screen]` attribute. Ready is the default.
- **Hidden** sets the existing `Headless` flag, which all three listings already skip. It adds no new "do not list" flag.
- **Preview** adds one small marker that travels with the tile.
- A **package** is hidden by adding its id to the existing default-off list. The existing `Enabled` key turns it back on per machine. The package descriptor gets no stage, and there is no new switch.
- **Hidden is refused, not only unlisted.** The refusal sits at the one function that resolves a screen and at the one stream that carries "open this window" to the client. The Assistant's `window_open` tool also answers "not available".
- Two screens must be unlisted and still open: onboarding and the vault sheet. They set `Headless` without declaring Hidden. So the refusal reads the declared stage, not the `Headless` flag.

**Order.** Mechanism first. Then one pass that applies the states and deletes trash, so that `master` is honest early. Then the claims sweep (D4). The check that keeps the claims out runs in workstream B's scanner once step B11 has built it (D4a). Then the binds, cheapest first. Each bind rewrites or deletes the spec that was satisfied by finding demo strings, in the same pull request.

**No change under `framework/src`.**

### Decision table: every package

Reasons come from the workstream design's reading of the code. The facts listed under "What is true today" were opened again for this edit; the other reasons were not.

The last column of the Screens table gives the state the app product briefs propose at M1 and then at M2 (see "The app product briefs" below). Where it differs from this workstream's decision, the row shows both and is marked "owner decides with the briefs".

**Screens**

| Package or screen | Decision | How it is declared | Why | Step | Size | App product briefs (M1, then M2) |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `intochat/tasks` | Bind | Preview from D2 until D6 lands, then Ready | The code shows a ledger and four Assistant tools that call it. The screen writes only on add and never reads. | D6 (answers: D6a) | M | Hidden, then Ready. **Owner decides with the briefs.** |
| `intochat/notes` | Preview | `Stage = Preview` | Typed text is kept in the screen's own state. The recorder has no note body or notebooks to bind to. | D10 | S | Preview, then Ready after a rebuild that is a non-goal of this design. **Owner decides with the briefs.** |
| `intochat/files` | Ready (bound in code) | default | Stop hashing on every click. The sidebar lists only real mounts. | D4, D7 | M | Ready at both. The same. |
| `intochat/memory` | Bind | Preview from D2 until D9 lands, then Ready | Search and forget exist on the memory contract. Seeds and made-up numbers go. Forget gets a delete in the graph, so that it is true (DESIGN.md 6.9). | D4, D9 | M | Hidden, then Ready. **Owner decides with the briefs.** |
| `intochat/calculator` | Ready (bound in code) | default | The keypad is cut off at the declared window size. | D8 | S | Ready at both, with D8 moved to M1; otherwise Preview until D8. **Owner decides with the briefs.** |
| `intochat/knowledge` | Keep, no screen | none | It is on the chat path. Its description strings, its settings fields, its packs and its loading all belong to workstream G (DESIGN.md 6.9). D4 reports the untrue strings it finds there and edits no file of the package. | G13 and G1 (not D steps) | in G | No brief. |
| `intochat/spaces` | Screen Hidden, package stays loaded | `Stage = Hidden` | The backend has no messages. The package hosts the friend checks the OS relay uses. Shared rooms between people are a non-goal of the iteration (DESIGN.md section 3). | D2 | S | The window is deleted and the package stays as a service. **Owner decides with the briefs.** |
| `intochat/markdraw` | Bind (Hidden if the owner takes cut 3 of DESIGN.md section 9) | Preview from D2 until D13 lands, then Ready | The canvas grain covers what the screen shows. The Assistant tool is canned. | D13 | L | Hidden, then Ready after a rebuild. **Owner decides with the briefs.** |
| `intochat/gallery` | Hidden. The bind is cut. | `Stage = Hidden` | The Flutter grid draws only bundled assets, and loading by file path reaches only a client that shares a disk with the kernel. Files already lists the same files. | D2 (D15 cut) | S | Deleted. **Owner decides with the briefs.** |
| `intochat/browser` | Preview | `Stage = Preview` | The code shows a live web view and saved tabs. The name, the canned summary, the reader toggle and the badges go. | D10 | S | Hidden, then Ready: its two tools first, its window second. **Owner decides with the briefs.** |
| `artcraft/suite` | Ready | default | Bound in code. The "All Apps (17)" label is a literal. | D4 | S | Preview, then Ready. **Owner decides with the briefs.** |
| `intochat/marketplace` | Preview | `Stage = Preview` | The code shows a catalog read and a download path for ArtCraft studios. Every other install is a flag flip. | D11 | M | Hidden, then Preview. **Owner decides with the briefs.** |
| `intochat/data-studio` | Preview with the SQL tab bound (Hidden if the owner takes cut 3 of DESIGN.md section 9) | `Stage = Preview` | The backend routes SQL by source. The vector and graph tabs are literals. | D12 | M | Hidden at both. **Owner decides with the briefs.** |
| `hanzhad/devtools` | Preview, Developer category. Listed only when developer mode is on. From D2 that is off by default in packaged builds and on in source and `--dev` runs (DESIGN.md section 10, decision 12). | `Stage = Preview` | It shows "Active" without checking anything. | D2, D12 | with D12 | Preview at both. The same. |
| `intochat/mesh` (Mesh Devices screen) | Screen Hidden until workstream E binds it; package stays loaded | `Stage = Hidden` | Every pairing fact on the screen is a literal. Step **E7** binds it, adds its picture fixture in B1's format and sets it back to Ready (DESIGN.md 6.9). | D2, then E7 | S | The screen is deleted now and step E7 builds the new one. **Owner decides with the briefs.** |
| `intochat/calls` | Ready for voice | default | Record, camera, share and the E2EE badge promise things nothing does. | D4, D5 | S | Hidden, then Ready. **Owner decides with the briefs.** |
| Usage app (in `intochat/ui`) | Delete | stays unlisted through the existing folded-id list until it is deleted | Already off the launcher. It repeats Settings billing and its local meter has no code behind it (DESIGN.md 6.10). Its two buttons sit in C's files. | **C-S5** (not a D step) | in C | Deleted. The same. |
| Onboarding and the vault sheet (in `intochat/settings`) | Unlisted, still open | `headless: true` in their bundle, no Hidden | They are sheets of Settings, not apps. | D2 | with D2 | Ready at both, as parts of Settings in workstream C. The same: neither is a tile. |

**Packages with no screen**

| Package | Decision | How | Why | Step | Size |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `intochat/cloud` | Off by default | default-off list | It keeps bytes in grain state and sends nothing, while Files labels it encrypted cloud storage. | D2, D4 | S |
| `qdrant/qdrant` | Delete | removed | It holds no Qdrant client. Memory does not use it. | D3a | M |
| `zaneris/passenger` | Keep | manifest regenerated from the descriptor | Restored at `4657532f61`; its code pins a release and checks the download's hash. The manifest disagrees with the code. | D3 (proof: D14a) | S |
| `postgres/postgres` | Keep, already off by default on devices | as today | Its SQL neuron returns empty results. It refuses instead, if Data Studio is bound. `PostgresTable` has no caller in this repository; it stays until someone answers for the private cloud repository (DESIGN.md 6.13). | D12 | S |
| `sqlite/sqlite` | Keep | as today | The code shows file reads. `ExecuteAsync` returns 0 without doing anything. | D12 | S |
| `clickhouse/clickhouse` | Off by default | default-off list | Nothing uses it. Its health is a constant. | D2 | S |
| `google/gmail` | Off by default. Canned tools deleted. Gmail scopes dropped from the shared Google connection. | default-off list | A dead stub that advertises send with a read-only scope. | D2, D3b | S |
| `google/drive`, `google/calendar` | Keep loaded. Canned tools deleted. | as today | The code shows HTTP clients and an OAuth bridge. The tools always answer "auth required". | D3b | S |
| `github/github`, `linear/linear` | Off by default. Canned tool deleted. Manifest regenerated. | default-off list | The code shows HTTP clients with no caller. The tool answers "ready" with no data. | D2, D3, D3b | S |
| `salesforce/crm` | Off by default (deleting it is option (b) or (c) of question D-a) | default-off list | The same, and the design's reading found a wrong base address. | D2, D3b | S |
| `1password/connect`, `vaultwarden/server` | Off by default | default-off list | "Sync" only counts items. The endpoint setting is never read. | D2, D14 | S |
| `intochat/engineering` | Delete | removed | One manifest that names a file that does not exist. | D3 | S |
| 16 `software.json` files | Delete | removed | Nothing reads them. One carries a forbidden legacy key. | D3 | S |
| 8 manifests that name missing scripts | Regenerate, and add a test | from the C# descriptor | tasks, calculator, markdraw, spaces, data-studio, github, linear, engineering | D3 | with D3 |
| Ten knowledge packs and the built-in pack list | **Workstream G decides (G1).** D deletes nothing there. | none | DESIGN.md 6.9 gives packs and skill import to G. | G1 | in G |

**Packages this workstream does not decide**

| Package | Owner |
| :--- | :--- |
| `intochat/chat`, `intochat/settings`, `intochat/assistant` | Workstream C |
| `intochat/ui` shell and Command Center | Workstreams B and C. D changes only the tile filter it calls. |
| `nvidia/spark`, `apple/mlx`, `microsoft/foundry-local`, `ollama/ollama` | Workstream F (models and compute) |
| `intochat/perception`, `livekit/livekit`, `searxng/searxng`, `flutter/flutter`, `microsoft/aspire`, `microsoft/orleans`, `relatedb/relate`, `artcraft/docker` | Not assessed by this workstream's design. No decision is made here. Where one has a `software.json`, D3 deletes that file, and the D3 manifest test covers its manifest. |

## The app product briefs

A separate draft, [docs/plans/app-product-briefs](../app-product-briefs/00-index.md), says what each app is for and what state it is in at M1 and M2 (DESIGN.md section 15). It builds on this design and changes none of its milestones. This file does not re-plan it.

- Where the briefs differ from the decision table above, the last column of the Screens table shows both, and the row is marked "owner decides with the briefs".
- Until the owner approves the briefs, the steps below are built as the decision table says. No step waits for the approval.
- Once the owner approves them, the state of each app follows the briefs. This workstream keeps the mechanism (D1, D1a), the deletions (D3, D3a, D3b) and the claims sweep (D4, D4a). The state of a screen is one attribute value, set in D2.
- The shared work that no step covers, listed in section 7 of `docs/plans/app-product-briefs/00-index.md`, is planned with the briefs and adds nothing to the steps here. That includes the gaps that name steps of this workstream (D1a, D2a, D6). The master adopted two of the gaps, and both belong to other workstreams: step C-A9, and step F10 in M1.

## In scope / Not in scope

**In scope**

- A declared stage on the `[Screen]` attribute, carried by the existing `Headless` flag and one Preview marker, applied by one shared filter in all three tile lists, and refused at every opener.
- Setting the state of every package in the decision table and deleting the ones marked Delete.
- Binding Tasks, Files (hash), Memory, Calculator (layout), Markdraw and the Data Studio SQL tab. The last two are hidden instead if the owner takes cut 3 of DESIGN.md section 9.
- A delete in the in-memory memory graph, called from every forget path, so that Forget on the Memory screen is true (DESIGN.md 6.9).
- Making Notes, Browser, Marketplace, Data Studio, DevTools and Calls honest without adding features.
- Removing every untrue statement on these screens, in their descriptions, settings rows, tool descriptions and Files location labels, and supplying the list of untrue claims to the copy scanner that keeps them out. The scanner itself is workstream B's (step B11, DESIGN.md 6.9).
- Developer mode off by default in packaged builds and on in source and `--dev` runs, so DevTools is not listed for everyone who installs a build (DESIGN.md section 10, decision 12).
- Deleting connector tools that return canned text to the model.
- Rewriting or deleting specs and tests that are satisfied by finding demo strings or invented data.
- Deleting the 16 `software.json` files and the engineering manifest, regenerating the manifests that name missing scripts, with a test.
- Removing contributed settings fields that no code reads, for the packages in this workstream.
- Dock order: fixing the two Dock index collisions and the test that keeps indices unique (DESIGN.md 6.9 gives Dock order to this workstream).

**Not in scope**

- Building a string-literal scanner. Step B11 builds the one scanner; D4 supplies the claims list and D4a runs it there.
- Binding the Mesh Devices screen and its picture fixture. D only hides it. Step E7 does both.
- Deleting the Usage app. Step C-S5 does it, because its buttons sit in C's files.
- Knowledge packs, pack loading, signing, sharing and skill import. These are workstream G's. So are the strings and the settings fields of the knowledge package (G1, G13); no step here edits a file under `software/intochat/knowledge/`.
- The label of the vault sheet ("Vault", decided in step C-S1) and the person-only check on its secret prompt (step C-S1a). D2 edits only that screen's bundle.
- The Gallery bind (cut by the review).
- Model and compute parts of Settings, GPU figures, and the `nvidia/spark`, `apple/mlx` and `microsoft/foundry-local` settings rows. These are workstream F's.
- A message store for Spaces, invite links that lead somewhere, or any handler for `intochat://` links.
- Video tiles, call recording, or real media encryption in Calls. A shared call room between two machines.
- Anything that needs a desktop client attached to a kernel on another machine. That setup is a non-goal of the iteration (DESIGN.md section 3) and no step here proves it.
- Deleting or changing any type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`, and changing cloud-topology package defaults (DESIGN.md 6.13).
- A web search provider, reader mode, or browser back, forward and close.
- Wiring Drive, Calendar, GitHub or Linear tools to their real clients.
- Real Postgres, ClickHouse or vector queries in Data Studio.
- Notes voice capture, notebooks, or binding Notes to the recorder.
- New Assistant tools for notes, memory, calculator or knowledge.
- Making memory durable (A6), rebuilding the memory index after a restart (A8), the embedding model and the per-brain key (C-A5), delivering chat episodes into memory (C-A4), or the decision gate.
- How Settings renders contributed rows, Onboarding text, chat text.
- Live update of an open screen from a backend signal.
- Any change under `framework/src`.

## Steps

Sizes: S is under a day of agent work, M is one to three days, L is more. The days are sizes for planning, not promises.

**Count: 21 steps. 7 small, 13 medium, 1 large.** Small: D2a, D4a, D5, D6a, D8, D10, D14a. Medium: D1, D1a, D2, D3, D3a, D3b, D4, D6, D7, D9, D11, D12, D14. Large: D13. D15 is cut and not counted. D14a is optional and counted. D12 and D13 are counted as bound; each is S if the owner takes cut 3 of DESIGN.md section 9. The second reconciliation pass added no step, removed none and changed no size.

**Milestones.** M1: D1, D1a, D2, D2a, D3, D3a, D3b, D4, D5 (nine steps). M2: D4a, D6, D6a, D7, D8, D9, D10, D11, D12, D13, D14, D14a (twelve steps). No step of this workstream is in M0, M3 or M4.

One rule for every step below: a step that changes a screen which has a view fixture from step B1 (tasks, calculator, notes) updates that fixture and its golden in the same pull request. B1's helper fails the screen's spec otherwise.

### D1. Readiness as one declared property

**What.**

- Add an enum with `Ready`, `Preview`, `Hidden`, and a `Stage` property on `ScreenAttribute`. Ready is the default.
- In `SoftwareAppPackage.FromScreenAttribute`, a Hidden screen gets `Headless = true`. No new "hidden" field is added to the screen spec.
- Add one additive Preview marker to `SoftwareScreenSpec` and to `AppTile`, left out of the JSON when false.
- Write one filter and call it from all three tile lists. It keeps the existing behaviour of adding a skipped name to the "seen" set, so the runtime-app pass does not list the same screen again from its stored app record.
- The filter has to be reachable from both the marketplace package and the ui package. It therefore lives in the SDK beside `ScreenPackageRegistry`. The architecture tests keep package-to-package implementation references at zero (`tests/IntoChat.Architecture.Tests.Unit/IdealArchitectureRatchetFacts.cs:15`).
- Show Preview where tiles are really shown: the Command Center row subtitle (C#), a badge on the tray flyout tile (Dart), and Marketplace built-in cards (D11). **No title suffix.**
- Hardcoded id lists: remove `gallery` and `uikit` from the developer list once it is confirmed that no developer widget gallery screen is left, which ends the collision with Smart Gallery. Keep `usage` in the folded list until C-S5 deletes the app. `vault` is a retired alias of Settings (`sdk/IntoChat.Sdk.Sandbox/Apps/AppAliases.cs:18`) and `friends` has no screen; remove each only with a test that shows no tile can carry that id.
- Add an architecture test that fails when two screens declare the same Dock index. Two pairs collide today (fact 9), so the test lands with those two as its ceiling, in the repository's ceiling pattern, and D2 fixes both and lowers the ceiling to 0. Dock order belongs to this workstream (DESIGN.md 6.9); workstream B's step B8 changes no Dock value.

**Not built (cut by DESIGN.md 6.8 and the review):** a stage on the package descriptor, and a `ShowHiddenApps` switch. A developer who is working on a hidden screen sets it to Preview locally.

**Reuse.**

- `ScreenAttribute` (`sdk/IntoChat.Sdk.UI/Screens/ScreenAttribute.cs:41-58`).
- `SoftwareAppPackage.FromScreenAttribute` (`sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareAppPackage.cs:55-71`).
- `SoftwareScreenSpec.Headless` (`sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareScreenSpec.cs:24`); next free ids are 16 on the spec and 13 on `AppTile` (`sdk/IntoChat.Sdk.Sandbox/Catalog/IInstalledApps.cs:9-22`).
- The existing skip-and-mark-seen logic (`software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs:77-81`) and the runtime pass that honours it (`software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs:104-119`).
- The developer and installer rules in `AppVisibilityPolicy` (`software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:18-34,63-69`).
- The Flutter tile model and parse (`ui/lib/runtime/transport/kernel_client.dart:12-23,480-493`) and the flyout tile (`ui/lib/controls/overlays/ic_system_tray_flyout.dart:11-23`).

**Files.** `sdk/IntoChat.Sdk.UI/Screens/ScreenAttribute.cs`; `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareScreenSpec.cs`; `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareAppPackage.cs`; `sdk/IntoChat.Sdk.Sandbox/Catalog/IInstalledApps.cs`; a new filter file under `sdk/IntoChat.Sdk.Sandbox/Apps/`; `software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs`; `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs`; `software/intochat/ui/Internal/Shell/CommandCenterScreen.cs`; `ui/lib/runtime/transport/kernel_client.dart`; `ui/lib/shell/tray_flyout_screen.dart`; `ui/lib/controls/overlays/ic_system_tray_flyout.dart`; new tests in `tests/IntoChat.Architecture.Tests.Unit/`, a unit test project for the catalog, and `ui/test/`.

**Done when.**

- A unit test shows a screen declared Hidden has `Headless` true in its spec and is absent from `IInstalledApps.List()`, from the fallback tiles and from the Command Center registry entries.
- The same test, with a stored runtime app of the same name present, still does not list it.
- A screen declared Preview carries the marker on its tile in all three lists. A Ready tile's JSON has no such field.
- One test feeds the same default device configuration to all three lists and gets the same ids.
- The Command Center row of a Preview screen shows "Preview" in its subtitle. No title contains the word as a suffix.
- A Dart test parses a tiles payload with and without the marker and finds the badge on the flyout tile. The wire check (`dart run tool/generate_wire.dart --verify`) still runs as a gate, but it does not cover tiles, so it is not the proof of this field.
- The architecture test fails when a third pair of screens shares a Dock index. Its ceiling is 2 until D2.
- `git grep ShowHiddenApps` finds nothing, and `SoftwareDescriptor` has no stage.

**Size.** M. (The review sized the design's version L; with the package stage, the switch and the title suffix cut, it is M.)

**Depends on.** No step of this workstream. A `master` that holds this branch (A2 to A4, M0). Step B4, which changes how a page is presented, lands after this step and adds nothing to `ScreenAttribute` (DESIGN.md 6.9). The Dart change is in workstream B's folder and is reviewed by B's lane.

### D1a. A hidden screen is refused by every opener

Added by the review and required by DESIGN.md 6.8.

**What.**

- At the top of `ScreenViewResolver.ResolveAsync`, a screen whose declared stage is Hidden resolves as "not loaded". That one function serves view reads, view streams, screen actions and the screen directory, so the Assistant's screen tools (steps C-A3b and C-A3c, M2) are covered by the same check.
- In `WorkspaceEventStream`, a `WindowOpenRequested` whose app id is a Hidden screen is dropped before it reaches the client. Ids that are not apps (for example `onboarding:complete`) pass as today.
- `window_open` answers "not available" for a Hidden id and publishes nothing. It normalises the id first, because the model sends several forms (`app.notes`, `chat`, studio ids).
- The refusal reads the declared stage of the registered screen type. It does not read `Headless`, because onboarding and the vault sheet are unlisted and must still open.

**Reuse.**

- `ScreenViewResolver.ResolveAsync` and its existing "not loaded" result (`software/intochat/ui/Internal/Shell/Screens/ScreenViewResolver.cs:34-53,131-133`; the endpoint already turns it into "no live view" at `software/intochat/ui/Internal/Shell/Shared/ScreenViewEndpoints.cs:185`).
- `ScreenPackageRegistry.Registered`, which already holds each screen type (`sdk/IntoChat.Sdk.Sandbox/Apps/ScreenPackageRegistry.cs:21-33`); the attribute is already read from the type at `sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareAppPackage.cs:58`.
- `WorkspaceEventStream` loop (`software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs:67-82`).
- `AppAliases.Normalize` and `ScreenAlias` (`sdk/IntoChat.Sdk.Sandbox/Apps/AppAliases.cs:41-55`).
- `WindowOpenAIFunction` (`software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:370-432`). It holds only a brain id and sinks today. The hidden check needs no call to `IInstalledApps.List()`, which throws for a caller from another brain (`software/intochat/marketplace/Runtime/Workspace/Apps/InstalledAppCatalog.cs:41-46`); it reads the registry.

**Files.** `software/intochat/ui/Internal/Shell/Screens/ScreenViewResolver.cs`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceEventStream.cs`; `sdk/IntoChat.Sdk.Sandbox/Apps/ScreenPackageRegistry.cs`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs`; specs in `software/intochat/ui/Specs/` and `software/intochat/assistant/Specs/`.

**Done when.**

- Tests through the real endpoints show that for a screen declared Hidden, the view read, the view stream, a screen action and `IScreenDirectory.Read` and `Act` all answer "not available".
- The same calls succeed for onboarding and for the vault sheet.
- A test publishes `WindowOpenRequested` for a Hidden id and for `files`; the client stream carries only the second.
- A spec that runs through the Assistant's real caller pipeline calls `window_open` with `mesh`, `app.mesh` and an alias form. Each returns "not available" and no signal is published. With `files` one signal is published.
- The builder states in the pull request what the Flutter host shows for a refused view (this was not read for the design). It must not be an empty window.

**Size.** M.

**Depends on.** D1.

### D2. Apply the states to every package

**What.**

- **Screens Hidden:** Spaces, Mesh Devices, Gallery.
- **Screens Preview:** Notes, Browser, Marketplace, Data Studio, DevTools.
- **Screens Preview until their bind step lands:** Tasks, Memory, Markdraw. Each bind step (D6, D9, D13) sets its screen back to Ready. This keeps M1 honest while the seeded rows are still there.
- **Unlisted, still open:** onboarding and the vault sheet pass `headless: true` in their bundle. They do not declare Hidden. The two files are in the Settings package; the edit is made here and reviewed by workstream C's lane (DESIGN.md 6.9). This step changes the bundle only: it does not touch the sheet's label, which step C-S1 sets to "Vault" everywhere, or its secret prompt. The order of edits in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is fixed: this step first, then C-S1 and C-S1a, then pull request 2 of step B8.
- **Usage:** untouched. It stays unlisted through the folded-id list until C-S5.
- **Packages off by default:** add eight ids to `OsTopologyDefaults.LocalOptInSoftware`: `intochat/cloud`, `google/gmail`, `github/github`, `linear/linear`, `salesforce/crm`, `1password/connect`, `vaultwarden/server`, `clickhouse/clickhouse`. The list covers device topologies only. Cloud-topology defaults stay as they are (DESIGN.md 6.13); whether these eight are also off there waits for whoever answers for the private cloud repository and holds up nothing.
- Before each package is switched off, check that nothing resolves its grains without asking: the Kernel OAuth bridge, the Settings Connections pane, the Marketplace connector cards.
- **Gmail scopes:** in the same change, drop the two Gmail scopes from the shared Google connection and rename it so it no longer says Gmail. The OAuth bridge uses only the Drive package's connection contract; confirm it.
- **Dock order (DESIGN.md 6.9):** give Notes, Browser, Tasks and Gallery different Dock indices, so none collide, and lower the ceiling of D1's uniqueness test to 0.
- **Developer mode (DESIGN.md section 10, decision 12):** off by default in packaged builds; it stays on in source runs and in `--dev` runs. The visibility policy cannot tell a packaged build from a source build (fact 31), so two edits make this so:
  1. In the policy, an unset `IntoChatOS:DeveloperMode` key means off on device topologies, as it already does on cloud topology.
  2. The source launcher sets the key to true for the kernel it starts, on both of its paths: the direct kernel run and the `--dev` run through the Aspire host. Only the source entry calls that launcher (fact 31), so a packaged build never passes through it and keeps the unset key.
  - A value the person gives for the key wins over the launcher, in both directions.
  - The launcher file is in workstream A's lane. The edit is made here and reviewed by A's lane.
  - Tests that expect a Developer-category app on a default configuration are updated.
- **View fixtures:** if step B1 has landed with fixtures for Spaces or Gallery, remove those two fixtures in this pull request (B1's rule for a screen this workstream hides). If this step lands first, B1 leaves them out.
- Update the test that uses "github disabled" as its example of a setting that differs from the default.

**Reuse.** `OsTopologyDefaults.LocalOptInSoftware` and `DefaultsForTopology` (`os/IntoChat.OS/Boot/OsTopologyDefaults.cs:12-22`); `SoftwareConfiguration.EnabledKey` (`sdk/IntoChat/Software/SoftwareConfiguration.cs:14-22`); the `headless` parameter of `FromScreen` (`sdk/IntoChat.Sdk.Sandbox/Apps/SoftwareAppPackage.cs:32,48`); D1's `Stage`; the launcher's argument list for the kernel (`os/IntoChat.OS/Boot/LauncherCommand.cs:52`) and its existing test (`tests/IntoChat.Tests.Unit/LocalSetup/LauncherCommandFacts.cs:45`).

**Files.** `os/IntoChat.OS/Boot/OsTopologyDefaults.cs`; `software/intochat/spaces/Internal/SpacesScreen.cs`; `software/intochat/mesh/Internal/MeshDevicesScreen.cs`; `software/intochat/gallery/Internal/GalleryScreen.cs`; the screen files of Notes, Browser, Marketplace, Data Studio, DevTools, Tasks, Memory and Markdraw (one attribute value each, and Dock indices); `software/intochat/settings/Internal/Panes/OnboardingScreen.cs` and `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` (bundle only; reviewed by workstream C's lane); `software/google/drive/Internal/GoogleConnection.cs`; `os/IntoChat.Kernel/Connections/OrleansOAuthBridge.cs` (check only); `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs` (line 40, the developer mode default); `os/IntoChat.OS/Boot/IntoChatLauncher.cs` or `os/IntoChat.OS/Boot/LauncherCommand.cs` (the developer mode key on both launch paths; reviewed by workstream A's lane) and `tests/IntoChat.Tests.Unit/LocalSetup/LauncherCommandFacts.cs`; the architecture test from D1 (ceiling); `ui/test/fixtures/views/` (the Spaces and Gallery fixtures, if present); `tests/IntoChat.Tests.Unit/AspireHosting/DeploymentProfileFacts.cs` (lines 88-102).

**Done when.**

- A test calls `IInstalledApps.List()` on a default device configuration, with the developer mode key unset as in a packaged build, and gets exactly: Chat, Command Center, Calls, Marketplace (Preview), Files, Settings, ArtCraft and the studio tiles it registers, Notes (Preview), Browser (Preview), Tasks (Preview), Markdraw (Preview), Calculator, Data Studio (Preview), Memory (Preview). Spaces, Mesh Devices, Gallery, Usage, onboarding, the vault sheet, DevTools and every other Developer-category app are absent. The test is the proof, not a hand list of what a person sees.
- The same test with `IntoChatOS:DeveloperMode` set to true also lists DevTools (Preview).
- A test of the source launcher shows that the arguments it builds for the kernel carry `IntoChatOS:DeveloperMode=true` on the direct path and on the `--dev` path, and that a value the person gives is kept.
- The builder states in the pull request how the key reaches the kernel on the `--dev` path through the Aspire host. That hand-over was not read for this design.
- D1's architecture test runs with a ceiling of 0: no two screens share a Dock index.
- A test lists the active modules on a default device configuration and the eight packages are absent. With `Enabled=true` for one of them, it is present.
- Settings shows no rows contributed by the eight packages.
- A test reads the Google connection definition and finds no Gmail scope and no "Gmail" in its name.
- The Release build and the architecture tests are the gate for "the kernel still starts"; they were not run for this design.
- No file under `ui/test/fixtures/views/` belongs to a screen this step hides.

**Size.** M. (The review raised it from S: the Settings sheets and the Gmail scopes were missing.)

**Depends on.** D1, D1a. It waits for no decision: decision 12 and DESIGN.md 6.13 settle the two points that were open. On `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` this step's bundle edit lands before C-S1 (M1), C-S1a (M2) and pull request 2 of B8 (M2).

### D2a. Remove the openers of hidden screens

Added by the review.

**What.**

- Remove the Settings row "24h Friend Invite Code", which advertises pairing "for E2EE DMs and Spaces" and opens Mesh Devices. This workstream adds no row in its place. When pairing is bound (step E7, M3), workstream E adds whatever row it wants through C's pane structure (DESIGN.md 6.9). The file belongs to workstream C; the edit is made here and reviewed by C's lane, and C has no step for it. If step C-S1 has moved the row by then, it is removed where C-S1 put it.
- Search every `Intent(IntentKind.OpenWindow, ...)` and every `WindowOpenRequested` for the ids of Hidden screens and remove or repoint each control that would now open nothing. The search done for this design found one outside the hidden screens themselves: the Settings row above.
- Saved workspace state: a pin or a restored tab that points at a Hidden id is left out of the projected shell, so no dead entry appears.

**Reuse.** Pin and window projection (`software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:236-249`); D1a's hidden check.

**Files.** `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs` (lines 175-179); `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs`.

**Done when.**

- A screen test renders the Settings People pane and finds no control whose intent opens `mesh`, and no text that says "E2EE".
- A test projects a workspace whose stored pins and tabs include `spaces` and `mesh`; neither appears in the result.
- The pull request lists the result of the search for hidden ids, with each hit and what was done with it.

**Size.** S.

**Depends on.** D2. It waits for no step of workstream C; C's lane reviews the one edit in the Settings package.

### D3. Delete dead files and make manifests match the code

**What.**

- Delete all 16 `software.json` files.
- Delete `software/intochat/engineering`.
- Regenerate from their C# descriptors the manifests that name missing scripts (tasks, calculator, markdraw, spaces, data-studio, github, linear) and the Passenger manifest, which disagrees with the code on isolation. **Do not add an MCP entry to the Passenger manifest:** the MCP pool starts any package whose manifest has an active MCP entry (`os/IntoChat.OS/Provisioning/Mcp/McpClientPool.cs:45-57`), which could start Passenger a second way.
- Add an architecture test: for every package that has both a project file and a `package.manifest.json`, the id, isolation and neuron aliases match the descriptor, and every listed script is on disk.
- Delete `ICloudIntegrationBroker`, its grain and the spec step that reads it. It is a contract of the `intochat/cloud` package in this repository, not a type of the cloud SDK projects.
- Remove the two invented tool names from the Assistant spec fixture.
- Send to step A15 the document lines that still name what this step deletes. This workstream edits no document (DESIGN.md 6.9).

**Not here (DESIGN.md 6.13):** `PostgresTable` and the public SDK type `ISqlTable` both stay. `ISqlTable` may be used by the private cloud repository, nobody answers for that repository, and no merge waits on it. Deleting the pair is listed under "Decisions for the owner" as waiting for the cloud owner. No type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors` is deleted or changed by this workstream.

**Not here (DESIGN.md 6.9):** the knowledge pack list, the presets and the trust edges in `software/intochat/marketplace/Runtime/Workspace/Marketplace/BuiltInKnowledgePacksAndPresets.cs`. Workstream G decides them in G1.

**Reuse.** The manifest scan already in the architecture tests (`tests/IntoChat.Architecture.Tests.Unit/IdealArchitectureRatchetFacts.cs:206`); `SoftwareManifestCodec.SerializeDescriptor` (`sdk/IntoChat/Software/SoftwareContracts.cs:275-277`).

**Files.** the 16 `software.json` files; `software/intochat/engineering/`; the `package.manifest.json` of tasks, calculator, markdraw, spaces, data-studio, github, linear and `zaneris/passenger`; `software/intochat/cloud/Contracts/CloudContracts.cs`, `software/intochat/cloud/Internal/CloudDriveStorage.cs` (lines 120-121), `software/intochat/cloud/Specs/CloudDriveSteps.cs`; `software/intochat/assistant/Specs/Steps/SemanticToolBeltSteps.cs` (lines 64, 71); a new test in `tests/IntoChat.Architecture.Tests.Unit/`. Not touched: `software/postgres/postgres/Internal/PostgresTable.cs`, `software/postgres/postgres/PostgresSoftware.cs`, `sdk/IntoChat.Sdk.Data/ISqlTable.cs`.

**Done when.**

- `git ls-files 'software/**/software.json'` returns nothing.
- `git grep` finds no `ICloudIntegrationBroker`.
- The new manifest test exists and fails when a manifest names a script that is not on disk or an isolation that differs from the descriptor.
- The Passenger manifest has no MCP entry and its isolation equals the descriptor's.
- The pull request states the net lines deleted and says that `PostgresTable` and `ISqlTable` were left in place, and why.
- `git diff --stat` for the pull request shows no change under `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`.
- Gates: Release build, architecture tests, and the Native AOT publish of the Kernel.

**Size.** M. (The review found the design's single step too light and asked for three pull requests: this one, D3a and D3b.)

**Depends on.** D2. Decision 5 of DESIGN.md section 10 (licence to delete) for the deletions.

### D3a. Delete Qdrant, everywhere

Split out by the review.

**What.** Remove the package and every reference to it:

- `software/qdrant/qdrant/` (nine files);
- the solution entry and the Kernel project reference;
- the Aspire host: the resource class, the optional container and the reference wiring;
- tests: the AppHost reference facts, the E2E web shell host line, the zero-trash fact that names a Qdrant type, and the Qdrant assertion in the deployment profile facts;
- the comment line in the Kernel Dockerfile;
- Data Studio: the Qdrant source entry, the description, the tree and combo entries (D12 removes the vector tab itself; if D12 is not done yet, this step removes the Qdrant strings and leaves the tab for D12);
- the Data Studio spec and its fake databases, which name `qdrant` as a source;
- DevTools: the Qdrant icon mapping;
- the Marketplace catalog summary and feature line that mention Qdrant;
- the Assistant spec fixture line `qdrant_list_collections`;
- Flutter: the two `qdrant.svg` assets and the two resolver entries;
- the cluster unit file line that switches the package off. Workstream F owns that file (step F18, M2; DESIGN.md 6.9). This step does not edit it. It sends F the one-line removal, and the line stays until F18 lands; it sets a key that nothing reads once the package is gone.
- documents that name Qdrant: the lines are sent to step A15. This workstream edits no document (DESIGN.md 6.9).

**Reuse.** Nothing new. Memory keeps its pgvector store and in-memory graph (`software/intochat/memory/MemorySoftware.cs:54,57`).

**Files.** `software/qdrant/qdrant/`; `IntoChat.slnx` (142-143); `os/IntoChat.Kernel/IntoChat.Kernel.csproj` (107); `os/IntoChat.Kernel/Dockerfile` (14); `tools/IntoChat.Aspire/AppHost/AppHost.cs` (11-60, 100-105); `tools/IntoChat.Aspire/AppHost/Hosting/Resources/QdrantResource.cs`; `tests/IntoChat.Tests.Unit/Hosting/QdrantAndLiveKitAppHostReferenceFacts.cs`; `tests/IntoChat.Tests.E2E/Browser/Scenarios/WebShellHost.cs` (88); `tests/IntoChat.Architecture.Tests.Unit/ZeroTrashArchitectureFacts.cs` (130); `tests/IntoChat.Tests.Unit/AspireHosting/DeploymentProfileFacts.cs`; `software/intochat/data-studio/Internal/DataStudioScreen.cs`; `software/intochat/data-studio/Specs/`; `software/hanzhad/devtools/Internal/DevToolsScreen.cs` (258); `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs` (473, 480); `software/intochat/assistant/Specs/Steps/SemanticToolBeltSteps.cs` (57); `ui/lib/theme/ic_asset_resolver.dart` (33, 82); `ui/assets/icons/brands-svg/qdrant.svg`; `design/assets/icons/brands-svg/qdrant.svg`; `eng/spark/intochat-spark.service` (27; not edited here, F18 removes the line).

**Done when.**

- `git grep -i qdrant` returns only documents, plus the one unit-file line until F18 removes it.
- Gates: Release build, architecture tests, affected unit tests, the Native AOT publish of the Kernel, and the Flutter analyse and test commands.

**Size.** M.

**Depends on.** Decision 5 of DESIGN.md section 10 (licence to delete, which names the Qdrant package). A4 (M0), because the Data Studio spec that names `qdrant` arrives on `master` with this branch. It does not wait for F18: the unit-file line is F's to remove afterwards.

### D3b. Delete connector tools that answer with canned text

Split out by the review.

**What.** Delete the tool contributors of GitHub, Linear, Salesforce, Gmail, Google Drive and Google Calendar, with their registrations. Update the unit tests and the connector specs that assert on them. The real HTTP clients and connection grains stay. Every file is inside a package under `software/`; no type in `sdk/IntoChat.Sdk.Connectors` is deleted or changed (DESIGN.md 6.13).

**Reuse.** Nothing new.

**Files.** `software/github/github/Internal/GitHubContributors.cs`; `software/linear/linear/Internal/LinearContributors.cs`; `software/salesforce/crm/Internal/SalesforceContributors.cs`; `software/google/gmail/Internal/GmailContributors.cs`; `software/google/drive/Internal/GoogleDriveToolContributor.cs`; `software/google/calendar/Internal/GoogleCalendarContributors.cs`; the `*Software.cs` of each (registration lines); `tests/IntoChat.Tests.Unit/Stage08AuthAndMcpFacts.cs` (for example lines 92-107); `tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs`; the `Specs/` folder of each of the six packages.

**Done when.**

- A test builds the Assistant's tool list with all six packages switched on and finds no tool contributed by any of them.
- No remaining test or spec asserts on a canned tool answer.
- Gates: Release build, architecture tests, affected unit tests and specs.

**Size.** M.

**Depends on.** D2. Decision 5 of DESIGN.md section 10, which names the connector tools that return canned text.

### D4. Remove untrue statements and supply the list that keeps them out

**What.** Remove or reword every user-facing string, in this workstream's Ready and Preview screens, that claims something the code does not do. This includes bundle and descriptor descriptions, because Command Center and Marketplace show them, and tool descriptions, because the model reads them.

- **Calls:** the E2EE button, the SFrame inspector and its text, "E2EE" in the description. Keep the `MlsSFrameKeyProvider` class; an architecture test pins it (`tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:127`). Remove only its UI.
- **Calls, Flutter:** the engine label "LiveKit E2EE".
- **Files:** "FastCDC", "Encrypted ShardCid" and "Encrypted Mesh Relay Lease" in the location labels; the settings row that promises "FastCDC rollback"; the tool description that lists Google Drive, IntoChat Cloud and Mesh as mounted. Build the sidebar from the mounts that really exist.
- **Memory:** "CAS Grounded 100%", "384-D Pointer Only", "Cryptographically tombstoned", and "cryptographic Forget tombstones" in the description and heading.
- **Tasks, Notes, Browser, Data Studio, Markdraw:** descriptions that promise subtask counters, voice indexing, an "SSRF-safe reader", Qdrant, and optimistic concurrency the screen does not have.
- **ArtCraft:** derive the "All Apps (N)" label from the catalog count, and update the spec that expects 17.

**Not here (DESIGN.md 6.9):** the knowledge package. Its strings and its settings fields belong to workstream G: step G13 rewords the two description strings, and part B of step G1 deletes the settings fields. This step edits no file under `software/intochat/knowledge/`. It reports the three "Venn-Abers" hits it finds there in the pull request, with G named.

Then supply the list of untrue claims. This step builds no scanner: the one string-literal scanner is workstream B's, built in step B11 (DESIGN.md 6.9), and B11 is in M2. The list runs there in step D4a. In M1 the proof of this step is a search whose output is in the pull request.

- The list is one committed data file beside the architecture tests. It holds the terms, the files in scope, and every hit that is left after the sweep, each with its reason.
- Scope: the screens and descriptors this workstream ships as Ready or Preview. It does not cover all of `software/`.
- The terms are meant to be matched in **string literals only**. The existing whole-file scanner would hit CSS and comments on "100%".
- A hit that stays takes one of three reasons: "proven by test X"; "screen is Hidden" (Spaces and Mesh keep their strings until they are bound or rewritten); or "removed by D10, D11 or D12", for the strings on Preview screens that those steps take out in M2. The third reason is temporary and is gone when those steps have landed. The target is no hit without a reason.
- The Dart label is covered in this step by extending the existing Dart copy test. That file is in workstream B's folder and the change is reviewed by B's lane.
- Terms to start from: E2EE, SSRF, "Installed & verified", "Signed package", "verified package", "100%", "ryptograph", "tombston", "BDD Verified", "Venn-Abers", "Arc Browser", "Arc Spaces", "Encrypted ShardCid", "Encrypted Mesh". The code shows a FastCDC chunker in the storage SDK (`sdk/IntoChat.Sdk.Storage/Cas/FastCdcChunker.cs`), so the word is banned only in user-facing labels, not everywhere. "Venn-Abers" has no hit in this workstream's files today: its three hits are in the knowledge package, which is G's and outside this list's files. The term stays on the list so that it cannot appear on a screen or descriptor this workstream ships.
- Until D4a lands, what keeps a removed claim out is the screen tests of this step, the Dart test and review. Nothing else does.

**Reuse.** `ui/test/architecture/ui_copy_and_error_hygiene_test.dart`; `IStorageMounts`, which the Files screen already reads (`software/intochat/files/Internal/FilesScreen.cs:228`).

**Files.** `software/intochat/calls/Internal/CallsScreen.cs` (187, 245-269, 862-886); `ui/lib/runtime/media/call_media_controller.dart` (346, 359); `software/intochat/files/Internal/FilesCatalogBuilder.cs` (423-425), `software/intochat/files/Internal/FilesViewBuilder.cs` (311-320, 463-465), `software/intochat/files/Internal/FilesSettingsContributor.cs` (17), `software/intochat/files/Internal/FilesToolContributor.cs` (39); `software/intochat/memory/Internal/BrainMemoryScreen.cs` (108, 148, 218, 256, 392); `software/intochat/tasks/Internal/TasksScreen.cs` (122, 204); `software/intochat/notes/Internal/NotesScreen.cs` (147); `software/intochat/browser/Internal/BrowserScreen.cs` (102), `software/intochat/browser/BrowserSoftware.cs` (45); `software/intochat/data-studio/Internal/DataStudioScreen.cs` (144); `software/intochat/markdraw/Internal/MarkdrawScreen.cs` (87); `software/artcraft/suite/Internal/ArtCraftHubScreen.cs` (114) and `software/artcraft/suite/Specs/ArtCraftHostBridge.feature` (11); the claims list, one new data file in `tests/IntoChat.Architecture.Tests.Unit/`; `ui/test/architecture/ui_copy_and_error_hygiene_test.dart`. Not touched: every file under `software/intochat/knowledge/`.

**Done when.**

- The M1 proof is a search, and its output is in the pull request: a search of this workstream's Ready and Preview screens and descriptors for each term on the list finds only the hits the list names. The pull request states the count and, if it is not 0, each remaining hit and why.
- Every hit the list keeps names the test that proves the claim, "screen is Hidden", or the step (D10, D11 or D12) that removes it.
- The pull request adds no scanner: its only new file under `tests/IntoChat.Architecture.Tests.Unit/` is the data file.
- A unit test with zero cloud mounts renders the Files sidebar with no IntoChat Cloud, Google Drive or Shared via Mesh row.
- A screen test renders Calls and finds no E2EE control and no SFrame text.
- The Dart copy test fails if "LiveKit E2EE" is put back.
- Hits in files owned by other workstreams are listed in the pull request with the owner named, not skipped: five in `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs` and two in `software/intochat/chat/Internal/ChatHistory.cs` (the workstream design's count), and the "Enable E2EE Rooms" settings row in `software/intochat/chat/Internal/ChatSettingsContributor.cs:19`. All three are workstream C's, and step C-S6 (M1) removes or rewords them. Three more are workstream G's, in the knowledge package: the description in `software/intochat/knowledge/KnowledgeSoftware.cs:44` and the one in `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:6` (step G13), and the settings field label in `software/intochat/knowledge/Internal/KnowledgeSettingsContributor.cs:14` (step G1, part B).
- `git diff --stat` for the pull request shows no change under `software/intochat/knowledge/`.

**Size.** M. (The review sized the design's version L: all of `software/`, a per-claim proof list, Dart not covered. Scoped as above, and with the scanner left to B11, it is M: the sweep touches about twenty files and rebuilds the Files sidebar from real mounts.)

**Depends on.** D2. It does not wait for B11 (M2), and nothing in this step uses the scanner; D4a does.

### D4a. The claims list runs in B's scanner

Split from D4 by the reconciliation pass. DESIGN.md 6.9 gives the copy scanner to step B11, and B11 is in M2, so the check half of D4 cannot be in M1 (see Risks).

**What.**

- Feed D4's claims list to the scanner that B11 builds, as a second term list beside B11's list of internal terms, with its own baseline.
- The scope stays what D4 set: this workstream's Ready and Preview screens and descriptors. The terms are untrue only as claims on those screens; "100%" in another package is not a finding.
- The baseline is the hits D4's list keeps, each with its reason. Entries with the reason "screen is Hidden" leave the baseline when the screen is bound (Mesh Devices at E7) or rewritten.
- Where B11's scanner also reads the view fixtures of step B1, the claims list is applied there too, because a fixture shows text that is built at run time.
- D10, D11 and D12 remove the strings they name and take those hits out of the list, and out of the baseline once this step has landed, in their own pull requests. When all three have landed no entry carries the temporary reason.
- No second scanner is written. If B11's scanner cannot limit a term list to a set of files, that is raised with workstream B and fixed in B's scanner.

**Reuse.** B11's scanner and its baseline format; D4's claims list.

**Files.** The claims list from D4 and its baseline file in `tests/IntoChat.Architecture.Tests.Unit/`; one test entry that runs the list through B11's scanner.

**Done when.**

- The architecture tests run the claims list through B11's scanner at its baseline.
- Putting back a swept string, for example "E2EE" on the Calls screen, fails the test.
- The pull request states the baseline count and each entry with its reason. No entry names a step that has already landed.
- The repository holds one string-literal scanner for C# screens, B11's.

**Size.** S.

**Depends on.** D4, B11.

### D5. Calls: keep voice, remove what does nothing

**What.**

- Remove the Record control and its signal. Nothing records.
- Remove the camera and screen-share controls and the camera picker. No client renders video. The description says "voice".
- Replace "Copy Link" with "Copy room name". It becomes an ordinary button with a Copy intent, placed outside the dock, because dock actions carry no intent and changing that record means an SDK change, a Dart parser change and a wire regeneration.
- Show the room join and copy controls only when a LiveKit server is configured. On a default device none is, and voice is a local one-to-one transport, so a room name pasted on a second machine joins nothing. Without a server the screen presents voice with the Assistant only.
- This step does not edit `software/intochat/calls/Internal/CallsVoiceAndEndpoints.cs`. Step F12a (M2) later adds the cluster's "voice in use by" state there and shows it through the screen's existing "unavailable" text path; D5 leaves that path in place.
- Step C-A4 (M2) later edits the transcript episode in the Calls screen file (`software/intochat/calls/Internal/CallsScreen.cs:797`). Workstream C makes that edit after this step, and this workstream's lane reviews it.

**Reuse.** The Copy intent on `Button` (`sdk/IntoChat.Sdk.UI/Controls/Actions.cs:21-29,38`) and its Flutter handler (`ui/lib/runtime/host/ic_view_host.dart:43`); the configuration read that already tells whether a LiveKit server is set (`software/intochat/calls/Internal/CallsLiveKitRuntime.cs:616-622`).

**Files.** `software/intochat/calls/Internal/CallsScreen.cs` (33-35, 90-102, 302-336, 492, 537-541, 708-727); `software/intochat/calls/Specs/`.

**Done when.**

- A screen test renders Calls and finds no Record, camera or screen-share control.
- With a LiveKit server configured in the test, the copy control is a button whose intent is Copy and whose argument is the active room id.
- With none configured, no room join or copy control renders.
- No text on the screen contains `intochat://call`.
- Joining one room from two machines is **not** proven by this step. It needs a call server both machines can reach, and no step of this iteration provides one: shared rooms between people are a non-goal (DESIGN.md section 3).

**Size.** S.

**Depends on.** No other step. Voice only is settled by the master's non-goals. C-A4's edit in `software/intochat/calls/Internal/CallsScreen.cs` lands after this step and is reviewed by this workstream's lane.

### D6. Tasks: bind the screen to the ledger

**What.**

- Load the list from `ITasks.ListAsync` when the first window attaches, after every action of the screen itself, and on a new Refresh command.
- **Live update is not included.** The attach hook runs only for the first observer, so a second window, a second device, or a task the Assistant creates while a Tasks window is open shows up only after Refresh or the next own action. The screen's spec document says so.
- Toggle-done and status buttons call `ITasks.TransitionAsync`.
- On add, drop the invented-id fallback and show the error.
- Delete the welcome seed (its id `task-0001` can clash with the ledger's first id), and the four hardcoded developer tags; tags come from the records.
- Delete the subtask model, its signal, its counters and the words "subtask counters". The ledger has no subtasks.
- Stop keeping the list in screen state. Stored state from before this change is ignored, so seeded items do not come back.
- A task that is waiting for a person shows its question as text. Answering it is D6a.
- Delegation with no orchestrator shows an error. No run id is invented.
- Rewrite the tasks spec so it creates a task through the Assistant tool and sees it on the screen.
- Set the screen's stage back to Ready.

**Reuse.** `ITasks` (`software/intochat/tasks/Contracts/ITasks.cs:70-104`); the attach hook `OnViewObserverSubscribedAsync` (`sdk/IntoChat.Sdk.UI/Screens/Screen.cs:211`), used the same way by Chat (`software/intochat/chat/Internal/ChatScreen.cs:195`); the pattern of a screen calling its backend in Calculator (`software/intochat/calculator/Internal/CalculatorScreen.cs:130,156`); the existing create call (`software/intochat/tasks/Internal/TasksScreen.cs:364`).

**Files.** `software/intochat/tasks/Internal/TasksScreen.cs`; `software/intochat/tasks/Specs/`; `software/intochat/tasks/package.manifest.json` only if D3 has not already regenerated it.

**Done when.**

- Spec: a task created with the `tasks_create` tool appears on the screen at next open, and on an already open screen after Refresh.
- Spec: ticking it on the screen makes `tasks_list` return it as Completed.
- Spec: a `tasks_ask` question shows on the screen as text.
- A fresh install shows an empty state, not a welcome task.
- A test loads a stored `tasks-screen-v5` state that holds seeded items; the rendered list comes from the ledger only.
- `git grep` finds no `DefaultItems`, no `TaskSubtaskItem` and no `TasksToggleSubtask` in the package, and no invented run id.
- With no orchestrator, pressing delegate shows an error and the task's status does not change.
- The tile no longer carries the Preview marker.

**Size.** M.

**Depends on.** D1, D2. A6 (M1) for data that survives a restart; A6 is one milestone earlier, so the order holds while the milestones hold (see Risks). Step C-A3c adds Tasks to the Assistant's screen tool list only after this step.

### D6a. Tasks: answer a waiting question from the screen

Split out by the review, so that the bind is not held up by an unproven authority path. It can be dropped without making anything untrue.

**What.**

- Show the options of a waiting question as buttons that call `ITasks.AnswerAskAsync`. That method carries the existing person-only attribute, and the ledger refuses a caller the attribute's rule does not admit (fact 12). This step writes no check of its own and does not weaken that one.
- **Three mechanisms, and which one is the check (DESIGN.md 6.6).**
  1. The person-only check is the presence check of step E4b.
  2. The existing person-only attribute admits a caller on the loopback address as a person today (fact 30). E4b changes the attribute so that it requires the presence token, and audits its current uses. This step relies on that attribute, so it lands after E4b and gets the check E4b builds.
  3. The buttons carry the person-only mark from step C-S1, so the Assistant's screen tool (step C-A3c) refuses them and the Assistant cannot answer a question it asked. The mark only keeps the screen tool away from the buttons. It is never the check.
- Whether an answer pressed in the desktop shell reaches the ledger with the presence token, through the screen action endpoint and the screen grain, is not proven. Prove it first with a spec through that dispatch path. If the ledger refuses, show a message and keep the question.
- **What this step does not do.** Answering a task's question is not on the list of person-only actions in DESIGN.md 6.6, and this step adds nothing to that list. It keeps the attribute the method already has.

**Reuse.** `ITasks.AnswerAskAsync` and its attribute (`software/intochat/tasks/Contracts/ITasks.cs:93-97`); the ledger's check (`software/intochat/tasks/Internal/TaskLedger.cs:194-205`); `Caller.CanInvokePersonOnly` (`sdk/IntoChat.Sdk.Identity/Access/Caller.cs:75`), as step E4b changes it; the person-only mark of C-S1 and its refusal in C-A3c.

**Files.** `software/intochat/tasks/Internal/TasksScreen.cs`; `software/intochat/tasks/Specs/`.

**Done when.**

- A spec that goes from the screen action endpoint through the screen grain to the ledger shows that an answer pressed in the desktop shell, which holds the presence token, clears the pending question.
- The same spec shows the ledger's refusal as a message, with the question kept, for each caller that does not hold the presence token: a process that only connects on the loopback address, the Assistant's turn, and a remote peer.
- A spec shows that the Assistant's screen tool is refused on the answer buttons. Until C-A3c has landed, the spec asserts that the buttons carry the mark.
- If the first spec cannot be satisfied without weakening the check, the step stops there and the question stays read-only. The check is not weakened.

**Size.** S.

**Depends on.** D6. E4b (M2) for the person-only attribute that requires the presence token. C-S1 (M1) for the person-only mark. C-A3c (M2) for the refusal by the screen tool.

### D7. Files: a correct hash, on request

**What.**

- Stop computing SHA-256 on every selection.
- Show the provider's hash when the item carries one.
- Otherwise show a "Compute SHA-256" action. It reads the file in ranged chunks (for example 4 to 8 MB) and feeds an incremental hash. Ranged read is the path that already crosses the grain boundary. The streaming `OpenRead` is **not** used: the screen reaches local disk through a grain proxy, the stream type wraps a file stream with no serializer, and the contract marks it host-local only.
- Do not hold the screen grain for the whole file. Either run the hashing off the handler turn with a progress banner, or cap the size and say so for larger files. The builder picks one and states it.

**Reuse.** Ranged `Read` (`sdk/IntoChat.Sdk.Storage/IStorage.cs:25-26`; `software/intochat/files/Internal/LocalDiskStorage.cs:209-219`, which caps an unranged read at 64 MB); `Item.Hash` (`sdk/IntoChat.Sdk.Storage/Items.cs:54`); the existing hash cache (`software/intochat/files/Internal/FilesScreen.cs:141`).

**Files.** `software/intochat/files/Internal/FilesScreen.cs` (583-602); `software/intochat/files/Internal/FilesCatalogBuilder.cs` (322-345); `software/intochat/files/Internal/FilesViewBuilder.cs` (hash row and action); `software/intochat/files/Specs/`.

**Done when.**

- Unit test: selecting a file performs no read.
- Unit test: pressing Compute on a 70 MB test file returns the same digest as hashing the whole file, and no single read asks for more than the chunk size.
- Unit test: a second selection is handled while a hash is running, or, if a size cap was chosen, a file above the cap shows the stated message.
- A person on a Mac clicks through a folder of large files and the screen stays responsive. This needs a person.

**Size.** M. (The review raised it from S and marked the design's seam a blocker.)

**Depends on.** No other step. Step B7 (M2) edits other lines of the same two Files builders and is reviewed by this workstream's lane. Step C-A3c adds Files to the Assistant's screen tool list only after this step.

### D8. Calculator: the keypad fits its window

**What.**

- Replace the split-pane root with one column: display, keypad, tape below. All 20 keys fit the declared 380 by 540 window.
- Add a C# test that asserts the real view has a column root and 20 keys.
- Step B1 (M1) commits a view fixture of the real Calculator screen, and step B2 draws it in Flutter. This step is in M2, so it updates that fixture through B1's helper and its golden through B2's blessing command.
- Replace the Flutter test titled "Calculator render with 0 overflow", which renders no calculator, with one that loads the calculator fixture at 380 by 540. Name the test for what it renders.
- Fallback, only if B1 has not landed when this step starts: the Flutter test renders a hand copy of the view, and is switched to the fixture when B1 lands.

**Reuse.** The `Grid` and `Panel` nodes the screen already uses (`software/intochat/calculator/Internal/CalculatorScreen.cs:189-216`); B1's fixture helper and the calculator fixture under `ui/test/fixtures/views/`; B2's golden test.

**Files.** `software/intochat/calculator/Internal/CalculatorScreen.cs`; `software/intochat/calculator/Specs/` or its unit tests; `ui/test/fixtures/views/` (the calculator fixture); `ui/test/productivity_v5_suite_test.dart` (from line 116).

**Done when.**

- The C# test finds a column root, no split pane, and 20 key buttons.
- The Flutter test renders the calculator fixture at 380 by 540 and finds all 20 keys with no overflow error.
- A person opening Calculator sees the full keypad without scrolling. This needs a person.

**Size.** S.

**Depends on.** B1 and B2 (M1) for the fixture and its golden. No step of this workstream.

### D9. Memory: real search, no made-up results

**What.**

- Delete the three seeded items.
- Send the search text to `IMemory.SearchAsync` and rename the box "Search".
- On open, and on a new **Refresh** command, show the most recent records through **a listing of its own**: one new method on `IMemory`, newest first, that takes no query text and computes no embedding. **Blank-query recall is left unchanged**, because the chat path calls the same `SearchAsync`. Step G2a later makes this same method its `ListAsync`; there is one listing path, not two.
- **Forget is made true (DESIGN.md 6.9).** Today forget removes the entry and its vector, and the graph keeps the node's title and summary because the graph contract has no delete (fact 29). Add a delete to `IMemoryGraph` and implement it in `InMemoryZettelGraph`: it removes the node, its edges in both directions and its supersedes links. Call it from every forget path that `software/intochat/memory/Internal/BrainMemory.cs` holds when this step lands: `ForgetAsync`, and the forget-by-source method that step C-A4 adds for "forget this thread". Step G2a's forget of a pack scope reuses the same delete.
- Forget on the screen: show a success banner only when `ForgetAsync` returns true, and a failure message otherwise. With the graph delete in place the button may say "Forget" and the banner "Forgotten". Neither says that a source the memory pointed to, such as a chat transcript or a file, was deleted; forget does not touch those.
- Remove the Export button. It only writes a banner. Step G6 adds a "Verified" filter and a draft action to this screen afterwards (DESIGN.md 6.9).
- Stop keeping the list and the "tombstoned" ids in screen state. Stored state from before is ignored.
- Set the screen's stage back to Ready.

**Reuse.** `IMemory.SearchAsync` and `ForgetAsync` (`sdk/IntoChat.Sdk.Memory/IMemory.cs:100,104`); the screen's existing sync (`software/intochat/memory/Internal/BrainMemoryScreen.cs:396-420`) and forget call (`:367-370`); `BrainMemory.SearchAsync` (`software/intochat/memory/Internal/BrainMemory.cs:87-130`).

**Files.** `software/intochat/memory/Internal/BrainMemoryScreen.cs`; `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/InMemoryZettelGraph.cs`; `sdk/IntoChat.Sdk.Memory/IMemory.cs` (the listing method on `IMemory` and the delete on `IMemoryGraph`, nothing else); `software/intochat/memory/Specs/`; `ui/test/data_studio_and_memory_v5_test.dart`.

**Done when.**

- Spec: after `RememberAsync` of one item, opening the screen lists it; searching a word from it finds it.
- Spec: an item remembered while the screen is open appears after Refresh.
- Spec: forgetting it removes it from the list and from `SearchAsync` results; a second forget shows a failure message.
- Test: after a forget, the graph holds no node, no edge and no supersedes link for that id, and expanding the neighbours of an item that was linked to it no longer returns it.
- Test: the forget-by-source method of C-A4 leaves no graph node for the records it removes.
- The banner and button text contain no "tombstone" and no "cryptographic", and do not say a transcript or a file was deleted.
- A test shows that `SearchAsync` with a blank query returns what it returned before this change.
- A fresh install shows "Nothing remembered yet".
- A test loads a stored `memory-screen-v5` state that holds seeded items; none is rendered.
- `git grep` finds no `DefaultEpisodes`. No Export button renders.
- The tile no longer carries the Preview marker.

**Size.** M, at the upper end: the graph delete and the Refresh command were added by the reconciliation pass.

**Depends on.** D4. C-A4 and C-A5 land first: DESIGN.md 6.9 fixes the order of edits to `software/intochat/memory/Internal/BrainMemory.cs` as C-A4, C-A5, D9, A8, G2a. A8 (the index and graph rebuild after a restart) and G2a land after this step. G6 adds to the Memory screen after this step. C-A3c adds Memory to the Assistant's screen tool list only after this step.

### D10. Notes and Browser: honest Preview

**What.**

- **Notes:** delete the seeded developer pages, the "voice note" button with its two fixed transcripts, and the "Ask Assistant to Draft" button that inserts a fixed sentence. Keep the editor. Change Save to say what happens. Add one line: the Assistant cannot read these notes yet. **No sentence promises that notes are kept.** At `c12f420992` the kernel falls back to memory when no database is configured (`os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37`); saved state by default is step A6's (M1), and A6's proof, not this screen's text, is what says data survives a restart. For installs that already opened Notes, remove a stored seed page only if its id is a seed id and its text is unchanged.
- **Browser:** rename "Arc Browser" and "Arc Spaces" to "Browser". Remove Summarize Page, the Reader Mode toggle, the space chips and the two badges. Delete the Brave key and the MaxSearchResults settings rows, and the two search-provider secret declarations and their egress hosts. A search of the package found no code that reads them.
- **Not done (cut by the review):** running the typed address through the public-internet guard. It would block localhost, `.local` names and private addresses in a browser the user drives, and the cluster's boxes sit on private LAN addresses. The guard stays on Assistant-driven fetches.
- This step does not edit `software/intochat/notes/Internal/NotesRecorder.cs`. Step C-A4 (M2) edits the episode it captures (line 123). Workstream C makes that edit after this step, and this workstream's lane reviews it.

**Reuse.** The Notes screen state store (`software/intochat/notes/Internal/NotesScreen.cs:92`); the live web view (`ui/lib/controls/media/ic_web_viewport_io.dart`); the existing guard, unchanged (`software/intochat/browser/Internal/BrowserPolicy.cs`).

**Files.** `software/intochat/notes/Internal/NotesScreen.cs` (79-80, 95-130, 147, 160-167, 229, 248-263); `software/intochat/browser/Internal/BrowserScreen.cs` (82, 102-117, 163, 181-189, 230-242, 254-255); `software/intochat/browser/BrowserSoftware.cs` (20-30, 45, 50-55); the `Specs/` of both packages.

**Done when.**

- Screen test: Notes on a fresh install has one empty page and no voice or draft button.
- Test: text typed into Notes is still there after the screen grain is deactivated and activated again in the test host. Survival across a kernel restart depends on step A6 and is proven there, not here.
- Screen test: Browser renders no string containing "Arc", "SSRF" or "SkyDive".
- Test: a typed localhost or private address is handed to the web view unchanged. The existing test of the guard on Assistant-driven fetches is kept.
- Both tiles carry the Preview marker.

**Size.** S.

**Depends on.** D1, D4. C-A4's edit in `software/intochat/notes/Internal/NotesRecorder.cs` lands after this step and is reviewed by this workstream's lane.

### D11. Marketplace: only real installs

**What.**

- An id with no provisioner can no longer be "installed". Remove the Install button for such cards.
- Delete the strings "Installed & verified.", "Signed package from" and "Install verified package".
- Built-in apps show "Included" and come through D1's filter, so a Hidden screen has no card and a Preview screen shows its mark.
- ArtCraft studios keep the download path the code shows.
- Delete the static connector cards. Build connector cards only from the registered connector descriptors, which disappear when a package is off. A connector card opens Settings, Connections; it does not flip an installed flag.
- Remove the curated cards that have no install path (decision 5 of DESIGN.md section 10 names them).
- Remove the two catalog sources that name a host or a claim that does not exist: `registry.private.intochat.local` and "Official Store (BDD Verified)". Touch only the source list in that file.
- **Install by link (changed for DESIGN.md 6.9):** stop rendering its button and sheet, so nobody reaches a flow that says "Signed package" and downloads nothing. Do not delete or rebuild the handler. Skill import belongs to workstream G, whose step G7 replaces or deletes it.

**Reuse.** The provisioner branch, bound in code (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:535`, `:679-680`); the catalog read (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:422-432`); the registered connector descriptors the screen already receives (`software/intochat/marketplace/Internal/MarketplaceScreen.cs:127`); D1's filter.

**Files.** `software/intochat/marketplace/Internal/MarketplaceScreen.cs` (200, 263-265, 276-279, 365-387, 534-549); `software/intochat/marketplace/Internal/MarketplaceStoreCatalog.cs` (95, 133, 169, 468-486, 607, and the curated cards); `software/intochat/marketplace/Runtime/Workspace/Marketplace/BuiltInKnowledgePacksAndPresets.cs` (101-124 only); `tests/IntoChat.Tests.Unit/Marketplace/Wave8MarketplaceAndPresetsFacts.cs` (the sources assertion at line 61 only); `software/intochat/marketplace/Specs/`.

**Done when.**

- Spec: confirming install for an id with no provisioner is impossible; no command for it exists on the card.
- Spec: installing an ArtCraft studio still reports the downloaded version.
- No rendered string says "verified" or "Signed".
- Test: with `github/github` off by default there is no GitHub card; with its `Enabled` key true there is one, and it opens Settings.
- Test: a Hidden screen has no card.
- The install-by-link button and sheet do not render.
- The knowledge pack list, presets and trust edges in the shared file are unchanged by this step.
- A person sees only built-in apps, ArtCraft studios and connectors that lead to Settings. This needs a person.

**Size.** M.

**Depends on.** D1, D3b. Decision 5 of DESIGN.md section 10. Order in the marketplace folder (DESIGN.md 6.9): this step lands first; G1 part B and G4a list it as a dependency; from G6 on, workstream G owns `software/intochat/marketplace/Internal/MarketplaceScreen.cs`.

### D12. Data Studio and DevTools: honest Preview

**What.** This step binds the SQL tab. If the owner takes cut 3 of DESIGN.md section 9, Data Studio is set Hidden instead, only the DevTools part of this step is done, and the step is S. The step waits for no answer: it is built as a bind unless the cut has been taken.

- **Precondition:** commit `c12f420992` (routing SQL by named source) is on `master`. Step A4 (M0) lands this branch there.
- **SQL tab:** call `IDataStudio.QuerySqlAsync` with the selected source. Build the source list from `IDataSourceRegistry`. With Postgres off by default, ClickHouse off by default and Qdrant deleted, the real list on a default device is SQLite and RelateDB.
- Show a source as available only when its contributor reports real health. The three health constants become real checks or false.
- Remove the vector and graph tabs: three hardcoded hits, three hardcoded nodes, and a Run that prints "completed".
- Change "Connected" to "Saved (not tested)".
- Remove the temp-folder database fallback.
- Postgres `QueryReadOnlyAsync` and SQLite `ExecuteAsync` throw a clear "not supported" instead of returning empty results or 0. (The review noted the Postgres package is off by default on devices; this is done only because a bound Data Studio would list it when someone turns it on.)
- **DevTools:** label the Orleans, Agent DevUI and RelateDB cards from the same configuration flags the visibility policy already reads. **No HTTP probe** (cut by the review: it would have the kernel call its own HTTP surface from a grain through an egress client). Build the two MCP argument payloads with a serializer.

**Reuse.** `IDataStudio.QuerySqlAsync` and its source routing (`software/intochat/data-studio/Internal/DataStudio.cs:23-24,43-46`); `IDataSourceRegistry` with `SqlNeuronType` (`sdk/IntoChat.Sdk.Data/IDataSourceRegistry.cs:14,23`); the configuration flags in `AppVisibilityPolicy.LocalBacked` (`software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:63-69`); the Aspire MCP check in DevTools (`software/hanzhad/devtools/Internal/DevToolsScreen.cs:97,124,394,409`).

**Files.** `software/intochat/data-studio/Internal/DataStudioScreen.cs` (129-130, 144-147, 198, 224-245, 261-263, 285-286, 327-369, 385-399, 421-456); `software/postgres/postgres/Internal/PostgresDatabase.cs` (19-29); `software/postgres/postgres/Internal/PostgresContributors.cs` (15); `software/sqlite/sqlite/Internal/SqliteDatabase.cs` (78-86); `software/sqlite/sqlite/Internal/SqliteContributors.cs` (15); `software/clickhouse/clickhouse/Internal/ClickHouseContributors.cs` (16); `software/hanzhad/devtools/Internal/DevToolsScreen.cs` (164-192, 378-421); `software/intochat/data-studio/Specs/`.

**Done when.**

- Spec: running `SELECT 1` on the SQLite source through the screen returns one row, and the call goes through `IDataStudio`.
- Spec: selecting a source with no SQL engine shows the refusal message from the backend.
- No vector or graph tab renders. No string says "Connected" for a source that was not tested.
- Test: Postgres read and SQLite execute throw "not supported".
- DevTools test: with no Aspire and the dashboards off in configuration, no card says "Active".
- Both tiles carry the Preview marker. The DevTools tile is listed only with developer mode on (D2).

**Size.** M if bound; S if Data Studio is hidden.

**Depends on.** D1, D2, D3a. A4 (M0) for `c12f420992` on `master`.

### D13. Markdraw: bind the screen and the tool to the canvas

**What.** This step binds the screen and the tool. If the owner takes cut 3 of DESIGN.md section 9, it deletes the canned tool, sets the screen Hidden, and is S. The step waits for no answer: it is built as a bind unless the cut has been taken.

- **Board identity:** one default board per brain for this iteration. One constant is used by the screen and by the tool. Nothing lists boards. Each install has its own brain id from step E2 (M1).
- The screen reads and writes `IMarkdrawCanvas` (snapshot, upsert node, connect, remove node, apply revision) instead of its own arrays. It reloads on first attach, after its own actions and on a Refresh command.
- Export SVG calls the grain's export and the banner names the saved file.
- Remove the Rectangle, Decision, Connector and Text tabs. They only store a string.
- Replace the canned `markdraw_compose` with a tool that takes nodes and edges and saves through the same grain. It supplies its parameter schema. Its return value keeps feeding the inline diagram card in chat.
- In Flutter, let the SVG card use the available height so the drawing can be read. Leave `IcGraphCanvas` as a node list and name it so.
- Rewrite the stale-revision scenario to test the grain, not the screen's own counter.
- Stop keeping nodes and edges in screen state. Stored state from before is ignored.
- Set the screen's stage back to Ready.

**Reuse.** `IMarkdrawCanvas` (`software/intochat/markdraw/Contracts/IMarkdrawCanvas.cs:47-67`); the canvas grain (`software/intochat/markdraw/Internal/MarkdrawCanvas.cs:92-120`); `MarkdrawSvgRenderer`, already used by the tool (`software/intochat/markdraw/Internal/MarkdrawToolContributor.cs:56`); the tool registration (`software/intochat/markdraw/MarkdrawSoftware.cs:55`); the schema field on tool descriptors (`sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:5-9`); the card payload the chat already renders (`software/intochat/markdraw/Internal/MarkdrawToolContributor.cs:58-59`).

**Files.** `software/intochat/markdraw/Internal/MarkdrawScreen.cs` (66-77, 87, 100-107, 124-131, 191-247); `software/intochat/markdraw/Internal/MarkdrawToolContributor.cs` (14-60); `software/intochat/markdraw/Specs/MarkdrawSteps.cs`; `ui/lib/controls/media/ic_markdraw_card.dart`.

**Done when.**

- Spec: a diagram composed by the Assistant tool with two named nodes and one edge appears on the screen at next open, and after Refresh on an open screen, with those names.
- Spec: adding a node on the screen is returned by the grain's snapshot.
- Spec: Export writes an SVG file to storage and the banner names it.
- Spec: the tool's result still renders as the inline card in chat.
- A test loads a stored `markdraw-screen-v5` state with seeded nodes; none is rendered.
- `git grep` finds no default node array in the screen and no fixed node list in the tool.
- The tile no longer carries the Preview marker.

**Size.** L if bound (the review raised it from M: board identity, a new tool schema and the Flutter card). S if hidden.

**Depends on.** D1, D2. The Dart change to the card is in workstream B's folder and is reviewed by B's lane.

### D14. Settings rows that nothing reads

**What.** For every package in this workstream, delete contributed settings fields whose value no code reads. Found so far: Gallery MaxIndexedItems, Spaces MaxChannelsPerSpace and MaxMembersPerSpace, Browser MaxSearchResults, the 1Password endpoint, the Vaultwarden endpoint. A crude search in the design found 35 of 43 declared keys with no reader by string key; some may be bound through an options class, so trace each through its options class before deleting. The repository has 57 `SettingField` entries under `software/` today.

This step edits the contributors in this workstream's packages only. How Settings renders contributed rows, and the toggles in Chat, Settings and Assistant, are workstream C's (DESIGN.md 6.9). The settings fields of the knowledge package are workstream G's: part B of step G1 deletes them.

**Reuse.** The manifest test from D3 keeps manifests in step after fields are removed.

**Files.** The settings contributor of each package in this workstream, for example `software/intochat/spaces/Internal/SpacesSettingsContributor.cs` (13-14), `software/intochat/gallery/Internal/GalleryScreen.cs` (275), `software/intochat/browser/Internal/BrowserScreen.cs` (254), and the contributors of `1password/connect` and `vaultwarden/server`.

**Done when.**

- The pull request holds a list that names every deleted settings key and, for every key kept, the line that reads it.
- The list has been compared with the list of dead toggles that step C-S1 makes, so no key is handled twice or missed between the two.

**Size.** M.

**Depends on.** D3. Step C-S1 (M1) for the pane structure through which contributed rows are shown, and for its list of dead toggles. Decision 5 of DESIGN.md section 10 for the deletions.

### D14a. Passenger: one proof against the real binary (optional)

Split out by the review. It makes nothing more honest; it is a proof that Passenger is what the table says. It can be dropped.

**What.** One opt-in integration test, skipped without network, that downloads the pinned Passenger release, checks its hash and lists its tools over stdio. Before writing it, read how `/mcp/passenger` has been served since `4657532f61` and confirm there is one launch path.

**Reuse.** The pinned version, hashes and verify step (`software/zaneris/passenger/Internal/PassengerBinary.cs:9-11,78,106,118-122`).

**Files.** `software/zaneris/passenger/Specs/`.

**Done when.** On a Mac with network the opt-in test shows at least one Passenger tool name. Normal test runs skip it. This needs a machine with network access to a third-party release.

**Size.** S.

**Depends on.** D3.

### D15. Gallery bind: cut

**Cut by the review.** Gallery stays Hidden (D2). Nothing untrue is shown, and Files already lists the same files.

Why the bind is not cheap: the Flutter grid draws only bundled assets. Loading thumbnails by local file path reaches only a client that shares a disk with the kernel. It does not reach the web shell, and on macOS the Flutter process needs its own folder permission, separate from the kernel's consent. The scan also walks every mount with no limit today.

If the owner wants Gallery later, the bind needs a way for the kernel to serve thumbnails, and the scan cap enforced first. That is a new design, not this step.

**Size.** None. (Was M.)

## Review findings and how each was resolved

The review's verdict was "sound with fixes". It raised 22 problems (1 blocker, 14 major, 7 minor), 12 missing steps, 12 items it judged oversized or unneeded, and 11 size corrections. All 57 are below. Where the reconciliation pass changed how a finding is resolved, the row says so.

### Problems

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| P1 | major | A stage on the package descriptor would be a fourth "is it on" mechanism that only one reader honours. | **Changed D1 and D2.** No package stage. Eight ids go into the existing default-off list. Also required by DESIGN.md 6.8. |
| P2 | major | Hidden would duplicate the existing `Headless` flag; the filter must keep marking skipped names as seen. | **Changed D1.** Hidden sets `Headless`. Only a Preview marker is added. The seen-set behaviour is kept and tested with a stored runtime app. Also required by DESIGN.md 6.8. |
| P3 | major | There is no dock in Flutter; the flyout shows eight tiles and the first word of a title; the wire check does not cover tiles. | **Changed D1.** Real surfaces are named: Command Center subtitle, flyout badge, Marketplace cards. No title suffix. A Dart parse test is the proof. |
| P4 | major | Hidden screens stay reachable; a Settings row opens Mesh Devices. | **Added D1a and D2a.** Refusal at the one resolver and the one window-open stream; the Settings row is removed; openers are searched. Also required by DESIGN.md 6.8. |
| P5 | minor | Refusing in `window_open` is not a one-line check. | **In D1a.** The tool reads the screen registry, normalises ids, and is proven through the real caller pipeline. It does not call the tile list that throws for a foreign caller. |
| P6 | major | The expected launcher list was wrong: onboarding, the vault sheet and ArtCraft studios are tiles; developer mode is on by default. | **Changed D2.** The two sheets are unlisted. "Done when" is a test over the tile list. Developer mode is off by default in packaged builds from D2 and stays on in source and `--dev` runs (DESIGN.md section 10, decision 12), so the list of a packaged build has no DevTools unless the key is set. |
| P7 | major | Hiding Gmail leaves the shared Google connection asking for Gmail scopes. | **In D2.** Scopes dropped and the connection renamed in the same change. |
| P8 | major | The Qdrant file list covered 3 of about 14 touchpoints. | **Added D3a** with every touchpoint found, and "done when" set to a repository-wide search. |
| P9 | major | Usage is marked Delete but no step deletes it; removing the folded-id list would list it again. | **Handed to C-S5**, as DESIGN.md 6.10 and 6.9 direct, because the buttons sit in C's files. D1 keeps `usage` in the folded list until then. `friends` and `vault` are handled one by one in D1. |
| P10 | minor | Deleting the tool contributors breaks tests not listed; `ISqlTable` is a public SDK type. | **In D3b** (test files listed) and **D3** (`ISqlTable` and `PostgresTable` are left in place; their deletion waits for the cloud owner and holds up nothing, DESIGN.md 6.13). |
| P11 | major | The claims check could not reach ceiling 0 and was larger than M. | **Changed D4, added D4a.** Scoped to this workstream's Ready and Preview screens and descriptors; string literals only; a baseline at the count after the sweep; "screen is Hidden" as a reason; Dart covered by the existing Dart test; descriptions included. D4 builds no scanner: its M1 proof is a search whose output is in the pull request, and the list runs in B11's scanner in D4a (DESIGN.md 6.9). The knowledge package's strings are reported to workstream G, not edited. |
| P12 | major | The Calls "done when" could not be proven; dock actions have no intent; Copy Link copies nothing. | **Changed D5.** "Done when" covers only what the step controls. The copy control is an ordinary button. Room controls show only with a server configured. The key provider class is kept. |
| P13 | major | Tasks: the attach hook runs for the first observer only; the person-only call is unproven; subtasks have no backend. | **Changed D6, added D6a.** Refresh command; live update stated as not included; subtask model deleted; list no longer kept in screen state; the answer buttons are their own step behind a spec, after step E4b. |
| P14 | blocker | The Files hash seam (`OpenRead` through a grain proxy) will not work, and hashing in the handler holds the grain. | **Changed D7.** Ranged reads with an incremental hash; off the handler turn or capped. `OpenRead` is not used. |
| P15 | minor | No Dart test can render the real C# view today. | **Changed D8.** A C# test, and a Flutter test over the calculator fixture that B1 commits in M1. A hand copy is the fallback only if B1 has not landed. |
| P16 | major | Changing blank-query search changes the chat path; forget leaves the graph node. | **Changed D9.** The screen gets its own listing method; blank-query recall is tested as unchanged. D9 adds a delete to the in-memory graph and calls it from every forget path, so Forget is true (DESIGN.md 6.9). The earlier resolution, wording the banner "Removed from recall" and listing a full forget as a need, is withdrawn. |
| P17 | major | The guard on the address bar blocks LAN use; the Notes sentence promised durability. | **Changed D10.** Guard dropped from the address bar. No durability sentence. The restart proof is left to A6. |
| P18 | minor | "Hidden packages have no card" had no seam; cards are static entries. | **Changed D11.** Static connector cards deleted; cards built from live descriptors; built-in cards through D1's filter. |
| P19 | minor | Data Studio built on uncommitted work; the DevTools probe calls the kernel's own HTTP surface. | **Changed D12.** The work is now commit `c12f420992` on this branch; the step waits for A4 to land it on `master`. The step is a bind unless the owner takes cut 3 of DESIGN.md section 9. DevTools labels come from configuration flags. |
| P20 | major | Markdraw board identity is undefined; the step is more than M. | **Changed D13.** One default board per brain, one constant on both sides. Size L. The inline card is kept. Hiding is cut 3 of DESIGN.md section 9. |
| P21 | minor | An MCP entry in the Passenger manifest may start it a second way. | **Changed D3.** The manifest is regenerated from the descriptor only. No MCP entry. D14a reads the launch path first. |
| P22 | minor | Thumbnails by file path work only when client and kernel share a disk. | **D15 cut.** Gallery stays Hidden. |

### Missing steps

| # | Missing step | What the design now does |
| :-- | :--- | :--- |
| MS1 | Delete Usage and repoint its two buttons in one pull request. | **C-S5** does it (DESIGN.md 6.9, 6.10). Shown in the decision table. Not a D step. |
| MS2 | Remove the Settings row that opens Mesh Devices; audit every opener. | **Added D2a.** |
| MS3 | Drop the Gmail scopes and name when Gmail is hidden. | **In D2.** |
| MS4 | Mark onboarding and the vault sheet as not listed. | **In D2**, as unlisted but still open. They are not declared Hidden, because a Hidden screen is refused (DESIGN.md 6.8) and these must open. |
| MS5 | Owner decision on the developer mode default. | **In D2.** Off by default in packaged builds, on in source and `--dev` runs; it goes ahead as recommended under DESIGN.md section 10, decision 12. |
| MS6 | Owner decision: Data Studio hide or bind; Markdraw the same. | **D12 and D13 are binds, in M2.** Hiding either is cut 3 of DESIGN.md section 9, which the owner may take. Neither step waits for an answer. |
| MS7 | Say whether the eight packages are also off on cloud topology. | **Stated in D2:** device topologies only. Cloud-topology defaults stay as they are and wait for the cloud owner (DESIGN.md 6.13). |
| MS8 | A Refresh command on each bound screen. | **In D6, D9 and D13.** The first edit listed D9 here without a Refresh command in the step; D9 now names the command, reloads through its listing method, and has a "done when" line for it. |
| MS9 | Stop keeping backend lists in screen state. | **In D6, D9 and D13**, each with a test that loads old stored state. |
| MS10 | Fix bundle and descriptor descriptions, not only in-screen strings. | **In D4**, with the files listed. The knowledge package's two descriptions are step G13's. |
| MS11 | Coordinate the Qdrant line in the cluster unit file with workstream F. | **In D3a**: F18 removes the line; D3a does not edit F's file and does not wait for it. |
| MS12 | A Dart test for the tile parse and badge. | **In D1.** |

### Cut or reduced as oversized or unneeded

| # | Item | Outcome |
| :-- | :--- | :--- |
| U1 | Stage on the package descriptor | Cut. Eight ids in the default-off list (D2). |
| U2 | Hidden as a second flag beside `Headless` | Cut. Hidden sets `Headless` (D1). |
| U3 | `ShowHiddenApps` switch | Cut. A developer sets a screen to Preview locally. |
| U4 | Title suffix "Preview" | Cut. Marker and badge only (D1). |
| U5 | Guard on the Browser address bar | Cut (D10). |
| U6 | DevTools HTTP probe | Cut. Labels from configuration flags (D12). |
| U7 | Gallery bind | Cut (D15). |
| U8 | Passenger network test | Split out as optional D14a. |
| U9 | Tasks ask-and-answer UI | Split out as D6a, behind a spec and after step E4b. |
| U10 | Postgres SQL neuron changes | Reduced. Done only inside D12 when Data Studio is bound. Not done if Data Studio is hidden. |
| U11 | Markdraw tool rewrite and Flutter card | Kept in D13 at its true size (L), with hiding as the owner's cheap alternative. Not accepted as "Preview plus delete the tool": a Preview screen that still shows seeded arrays and an Export that exports nothing would not be honest. |
| U12 | Claims check over all of `software/` | Reduced to this workstream's shipped screens (D4), and run in B11's scanner, not a second one (D4a). |

### Size corrections

| # | Correction | Applied |
| :-- | :--- | :--- |
| Z1 | Step 1: L as written, M with the simplifications | D1 is M; the hard refusal is its own step D1a (M). |
| Z2 | Step 2: M with the Settings row, the two sheets and the Gmail scopes | D2 is M; D2a is S. |
| Z3 | Step 3: L, or three pull requests | Three steps: D3 (M), D3a (M), D3b (M). |
| Z4 | Step 4: M only if scoped | D4 is M, scoped. D4a, the run in B11's scanner, is S. |
| Z5 | Step 5: S, plus an SDK and Dart change if the copy control stays in the dock | D5 is S; the control leaves the dock. |
| Z6 | Step 7: S becomes M | D7 is M. |
| Z7 | Step 8: M if the Dart test must render the real view | D8 is S: the path from a C# view to a Flutter test is B1 and B2's, which land a milestone earlier. |
| Z8 | Step 9: M holds with the separate read | D9 is M. |
| Z9 | Step 13: L if bound, S if not | D13 is L if bound, S if hidden. |
| Z10 | Step 12: blocked until the other change is on `master` | D12 names the commit as a precondition. M if bound, S if hidden. |
| Z11 | Steps 6, 10, 11, 14: fair after the fixes | D6 M, D10 S, D11 M, D14 M. |

### Changed to obey DESIGN.md section 6

| Section | What changed in this workstream |
| :--- | :--- |
| 6.8 | No package stage and no new switch. Hidden sets `Headless`; packages use the default-off list and the `Enabled` key. Hidden screens are refused at every opener (D1a, D2a). Onboarding and the vault sheet are unlisted without being Hidden, so they still open. The rewritten 6.8 says the same, so this file and the master no longer differ here. |
| 6.9, knowledge packs and skill import | D3 no longer deletes the pack list, presets or trust edges; G1 decides them. D11 stops rendering install-by-link and leaves the flow to G7. |
| 6.9, `software/intochat/marketplace/Internal/MarketplaceScreen.cs` | D11 first. G1 part B and G4a list D11 as a dependency. G owns the file from G6. |
| 6.9, Mesh Devices screen | Hidden in D2. E7 binds it, adds its picture fixture and sets it Ready. Any Settings row for pairing is E's, added through C's pane structure. |
| 6.9, Memory screen | D9 binds it and removes Export. G6 adds its filter and draft action afterwards. |
| 6.9, `software/intochat/memory/Internal/BrainMemory.cs` | Edited in the order C-A4, C-A5, D9, A8, G2a. D9 adds a delete to the in-memory graph and a Refresh command. A8 owns the rebuild after a restart; C-A5 owns the embedding model, the fallback and the per-brain key. |
| 6.9, Settings package and `software/intochat/chat/Internal/ChatScreen.cs` | D2a's Settings row change and D2's two bundle edits are made by D and reviewed by C's lane. D14 edits only this workstream's contributors. The Usage buttons go with C. |
| 6.9, Dock order | D2 owns it, with D1's uniqueness test. B8 changes no Dock value. |
| 6.9, copy scanner | B11 builds the one scanner. D4 supplies the list of untrue claims and proves its sweep in M1 by a search; D4a runs the list in B11's scanner with its own baseline. D4 builds no scanner and does not wait for B11. |
| 6.9, knowledge package | Its strings and settings fields are G's (G13, G1 part B). D4 and D14 edit no file of that package; D4 reports the three hits it finds there. |
| 6.9, the vault sheet | `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is edited in the order D2 (bundle only), C-S1 and C-S1a, then pull request 2 of B8. The label is "Vault", set in C-S1. |
| 6.9, Calls and Notes files | C-A4's edits in `software/intochat/calls/Internal/CallsScreen.cs` and `software/intochat/notes/Internal/NotesRecorder.cs` are made by workstream C after D5 and D10 and reviewed by this workstream's lane. |
| 6.9, `ScreenAttribute` | D1 lands first; B4 follows and adds nothing to the attribute. |
| 6.9, cluster unit file | The Qdrant line is removed by F18. D3a does not edit the file. |
| 6.9, documents | D sends its corrections to A15 (D3, D3a) and edits no document. |
| 6.10 | Usage is deleted in C-S5, not here. |
| 6.1 | Notes makes no durability promise (D10); Tasks and Memory depend on A6, one milestone earlier, for data that survives a restart. |
| 6.6 | Answering a task's question is not on the list of person-only actions, and D6a adds nothing to it. D6a relies on the existing person-only attribute on the ledger's answer method. Step E4b makes that attribute require the presence token, so D6a depends on E4b. C-S1's mark on the buttons keeps the Assistant's screen tool away and is not the check. |
| 6.13 | Nothing in the cloud SDK projects is deleted or changed. `ISqlTable` and `PostgresTable` stay. The eight default-off packages are off on device topologies only. Each open point waits for the cloud owner and holds up no milestone. |
| Section 10, decision 12 | From D2, developer mode is off by default in packaged builds and stays on in source and `--dev` runs. |
| Section 15 | The app product briefs are pointed to in one section. The Screens table shows both states where they differ, marked "owner decides with the briefs". |

## Decisions for the owner

Approving DESIGN.md accepts the recommendations in its section 10, decisions 1 to 12. The questions this workstream still has are mapped to those decisions below. **No step of this workstream waits for an answer.** Each goes ahead as recommended unless the owner objects.

| # | Question | Decision in DESIGN.md section 10 | Options | Recommendation, and what happens with no answer |
| :-- | :--- | :--- | :--- | :--- |
| D-a | Which unfinished connector packages stay in the repository? (gmail, github, linear, salesforce, 1password, vaultwarden, clickhouse) | **5**, licence to delete | (a) Keep all seven, off by default. (b) Keep github and linear off by default, delete the other five. (c) Delete all seven. | (a). D2 switches them off, which is one line per package and loses no work. Their canned tools are deleted either way (D3b); decision 5 names those. (b) and (c) are further deletions the owner can ask for. |
| D-f | Delete the Qdrant package? | **5**, which names the Qdrant package | Delete it with its unused container, or keep it off by default. | Delete (D3a). It holds no Qdrant client and memory does not use it. |
| D-i | Marketplace cards with no install path (about 34 by the design's count): delete, or keep as "Planned"? | **5**, which names them | Delete, or keep visible with a "Planned" label and no Install button. | Delete (D11). A store full of things that cannot be installed reads as broken. |
| D-b | Should developer mode default to off? | **12**, smaller decisions that go ahead as recommended | Keep today's default (on everywhere except cloud), or default off in packaged builds and on in source and `--dev` runs. | Off by default in packaged builds, on in source and `--dev` runs (D2). Otherwise DevTools and every Developer-category app is listed for everyone who installs a build. |
| D-c | Data Studio: bind the SQL tab, or hide it? | None. It is cut 3 of DESIGN.md section 9. | Bind as Preview (M), or hide (S). | Bind, in M2 (D12). Hidden only if the owner takes the cut. Either is honest. The app product briefs propose Hidden at both milestones; owner decides with the briefs. |
| D-d | Markdraw: bind, or hide? | None. It is cut 3 of DESIGN.md section 9. | Bind screen and tool to the canvas (L), or hide the screen and delete the canned tool (S). | Bind, in M2 (D13). Hidden only if the owner takes the cut. A half-state is not offered. The app product briefs propose Hidden at M1 and a rebuild to Ready at M2; owner decides with the briefs. |

**Decided with the app product briefs.** The state of each app at M1 and M2, wherever the Screens table marks a row "owner decides with the briefs". The briefs list their own decisions in section 10 of `docs/plans/app-product-briefs/00-index.md`. No step here waits for them: until the owner approves the briefs, each step is built as the decision table says.

**Waits for the cloud owner (decision 10).** Nobody answers for the private cloud repository. Under DESIGN.md 6.13 none of these holds up a step or a milestone; each stays as described until someone answers.

| # | What waits | What ships meanwhile |
| :-- | :--- | :--- |
| D-e | Whether the eight default-off packages are also off on cloud topology. | Off on device topologies only (D2). Cloud-topology defaults are not changed. |
| D-g | Whether `ISqlTable` and `PostgresTable` may be deleted. `ISqlTable` is a public SDK type. | Both stay (D3). |
| D-h | Building the real upload behind the IntoChat Cloud drive against the private cloud service. | The package is off by default on devices (D2) and its row is gone from the Files sidebar when no such mount exists (D4). Today a person who saves to "IntoChat Cloud" may believe the file left the machine encrypted; neither is true. |

**Removed from this list, because they are settled.**

| # | Was | Settled by |
| :-- | :--- | :--- |
| D-j | Calls: voice only, or build video tiles now? | DESIGN.md section 3: video calls are a non-goal. D5 keeps voice. |
| D-k | Spaces: hide the screen? | DESIGN.md section 3 and decision 3: shared rooms between people wait for a later iteration. Spaces stays Hidden (D2). |
| D-l | Gallery: keep hidden? | DESIGN.md section 9, cut 3, records that Gallery is already hidden. D15 stays cut. |
| D-m | Name of the browser app? | DESIGN.md section 12 leaves wording to the builder and has the owner review copy at each milestone. D10 uses "Browser"; another company's product name goes whichever name is picked. |
| D-n | Delete the Usage app? | DESIGN.md 6.10, and decision 5 names it. Step C-S5 deletes it. |

The app product briefs raise three of these again in another form: Calls Hidden at M1, deleting the Spaces and Gallery windows in place of hiding them, and the browser app's name. Those are decided with the briefs and are shown in the Screens table.

## Calls the designer made

- No change under `framework/src`.
- The stage is declared on the `[Screen]` attribute only. Hidden is carried by `Headless`. Packages use the default-off list and the `Enabled` key.
- The refusal of a Hidden screen reads the declared stage, not `Headless`, because onboarding and the vault sheet must be unlisted and still open.
- Preview is shown on the tile and in the Command Center subtitle. It is not a title suffix and is not injected into a screen's content, because wrapping a screen's root changes its layout in the Flutter host.
- Tasks, Memory and Markdraw carry Preview between D2 and their bind step. This was added while editing, so that M1 does not show seeded rows under an unmarked tile. It is one attribute value per screen.
- Bound screens reload when the first window attaches, after their own actions and on Refresh. Live push from a backend signal is not designed, because no proven path delivers a backend signal to an open screen.
- Notes stays a local editor marked Preview.
- The Postgres SQL neuron refuses queries. Running arbitrary SQL against the database that holds the brain's own state is a security question, not polish.
- Connector tools are deleted, not wired to their real clients. The approval flag on a tool is read by no code today, so a real send or write tool would run without asking.
- Spaces and Mesh are hidden at screen level only. Both packages host services that must stay loaded.
- Markdraw, if bound, uses one default board per brain.
- Forget in Memory is made true by a delete in the graph (DESIGN.md 6.9). Its text still does not claim that a transcript or a file was deleted.
- The Calls copy control is an ordinary button, and room controls show only when a server is configured.
- Install-by-link is no longer rendered, and its code is left for workstream G rather than deleted here.
- Gallery stays hidden and its bind is cut.
- The 16 `software.json` files, the engineering manifest, `ICloudIntegrationBroker` and the settings fields that nothing reads are deleted without a separate question to the owner. Decision 5 of DESIGN.md section 10 does not name them; its "delete all; everything stays in git history" is read as covering them.
- Decision 12 of DESIGN.md section 10 says developer mode is off "in packaged builds". The visibility policy cannot tell a packaged build, so D2 makes it so with two edits: an unset key means off on device topologies, and the source launcher, which a packaged build never passes through, sets the key on for the kernel it starts.
- D6a writes no person-only check of its own. It relies on the existing person-only attribute on the ledger's answer method and gets the presence check when step E4b changes that attribute.
- "Venn-Abers" stays on D4's claims list although its only hits today are in the knowledge package, which is workstream G's. The term guards the screens and descriptors this workstream ships.
- Until the owner approves the app product briefs, every step is built as this file's decision table says. The briefs change a state only after that approval.
- D9's recent-records read is a new method, not a flag on the search query, so that step G2a can make it its one listing path.
- D9's graph delete is called from every forget path in the memory neuron, including the one C-A4 adds, so that "forget this thread" is as true as the button on the Memory screen.

## Risks

- Nothing was built or run. Every statement about behaviour is read from code.
- **D4a is not in M1.** DESIGN.md section 8 puts "D1 to D5" in M1, but the check half of D4 uses the scanner of step B11, which is in M2. The sweep and the claims list are D4, in M1; the check is D4a, in M2.
- Between D4 and D4a nothing automatic stops a removed claim from coming back, other than the screen tests of D4 and the Dart copy test.
- **M1 marks, it does not fix.** At the end of M1 the Preview screens (Tasks, Memory, Markdraw, Notes, Browser, Marketplace, Data Studio) still hold seeded rows and controls that do nothing, behind the Preview mark, until D6 to D13 in M2.
- Hidden screens (Spaces, Mesh Devices, Gallery) keep untrue strings in their source, listed with the reason "screen is Hidden". If one is set back to Preview or Ready without a rewrite, those strings are shown again. The baseline entry in D4a is the guard.
- **Person and loopback.** DESIGN.md 6.6 says a process that only connects on the loopback address is an agent, not the person. The code at `c12f420992` gives such a caller the kind "person" in the open posture (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:57-72`), and the tasks ledger's person-only check accepts that kind (`software/intochat/tasks/Internal/TaskLedger.cs:194-205`). Step E4b makes the existing person-only attribute require the presence token, and D6a depends on E4b for that reason. If D6a were built before E4b, a local process could answer a task's question through the screen action endpoint. Every other control on these screens stays open to a local process, as today; DESIGN.md 6.6 leaves that unchanged.
- **The attribute and the list.** DESIGN.md 6.6 says nothing outside its list is person-only. The code marks the ledger's answer method person-only (`software/intochat/tasks/Contracts/ITasks.cs:93`, checked at `software/intochat/tasks/Internal/TaskLedger.cs:202`), and answering a task's question is not on the list. The ruling is applied as written: D6a keeps the attribute and gets E4b's check. Whether the attribute stays on that method is for E4b's audit of its uses. If the audit takes it off, D6a's second "done when" line changes with it.
- **Developer mode.** Decision 12 of DESIGN.md section 10 says "off by default in packaged builds" and on in source and `--dev` runs. The visibility policy cannot tell a packaged build from a source build: its default is keyed on topology only (`software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:40`). D2 therefore sets the key in the source launcher (`os/IntoChat.OS/Boot/IntoChatLauncher.cs:77` for the direct run and `:84` for the `--dev` run), which only the source entry calls (`intochat.cs:10`). A kernel started from source some other way has the key unset and developer mode off: `dotnet run` on the kernel project, a test host, or the Aspire host started without the launcher. How the `--dev` path hands the key on through the Aspire host was not read.
- **The knowledge package keeps its claim for a while.** D4 edits no file of that package. Its description says "Venn-Abers DecisionGate" (`software/intochat/knowledge/KnowledgeSoftware.cs:44`) until step G13 (M4), and its settings field label says "Venn-Abers" (`software/intochat/knowledge/Internal/KnowledgeSettingsContributor.cs:14`) until part B of step G1 (M2). Wherever the descriptor's description or that settings row is shown, the claim is shown until then.
- **The vault sheet has four editors.** `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is edited by D2, C-S1, C-S1a and pull request 2 of B8, in that order. D2 and C-S1 are both in M1. If C-S1 lands first, D2's bundle edit is rebased on it and changes nothing else in the file.
- **C-A4 sits between D10 and D9.** C-A4's edits in the Calls screen file and the notes recorder land after D5 and D10, and C-A4 lands before D9 on the memory file. If C-A4 is one pull request, D10 is built before D9, and a late D10 holds up D9.
- **The app product briefs.** Until the owner approves them, D2 and the steps after it are built as the decision table says. If the approval changes a state after D2 has landed, the change is one attribute value per screen. The briefs ask for D8 in M1; it stays in M2 here, after B1 and B2, unless the owner decides otherwise with the briefs.
- **Dock test.** DESIGN.md 6.9 gives D1 the uniqueness test and D2 the Dock order, but two pairs of screens collide today (`software/intochat/notes/Internal/NotesScreen.cs:90` and `software/intochat/browser/Internal/BrowserScreen.cs:82`; `software/intochat/tasks/Internal/TasksScreen.cs:97` and `software/intochat/gallery/Internal/GalleryScreen.cs:67`). The test therefore lands with a ceiling of 2 and reaches 0 in D2.
- Switching a package off removes its grains. Code that resolves them without asking may throw. Each of the eight is checked before it is switched off (D2).
- The refusal in D1a sits in the path of every screen. A mistake there hides a screen that should open. The tests for onboarding and the vault sheet are the guard.
- What the Flutter host shows for a refused view was not read. D1a must confirm it is not an empty window.
- The workstream design's reading found at least 20 test and spec files that assert on demo strings or invented data. Rewriting them is real work, and a test that also covers a real backend could be deleted by mistake.
- **Saved data.** A6 is in M1 and the bind steps are in M2. If A6 slips behind D6 or D9, bound Tasks and Memory lose their data on restart; the screens are then honest and empty after each restart. Memory's search index and graph are held in memory until A8, which lands after D9: between the two, a restart empties recall even with A6 in place.
- If step E2 slips behind A6, data made in a preview build, including tasks, notes and memories, may be reset (DESIGN.md 6.2).
- Tasks that the old screen created but never reached the ledger disappear when the screen starts reading the ledger.
- The screen spec and the tile are serialized records. The new fields are additive, but state already stored by installed apps should be checked once.
- The claims list is a word list. It can flag a true statement. Every hit that is kept must name the test that proves it.
- `c12f420992` is on this branch, not on `master`. D3a and D12 wait for A4 to land it. Its spec names `qdrant` as a source, which D3a must change.
- `software/intochat/memory/Internal/BrainMemory.cs` has five editors: C-A4, C-A5, D9, A8 and G2a. DESIGN.md 6.9 fixes that order. D9's graph delete can cover the forget-by-source method of C-A4 only if C-A4 has landed first.
- D9 adds a method to `IMemoryGraph`, a contract in `sdk/IntoChat.Sdk.Memory`. The only implementation found in this repository is the in-memory one (`software/intochat/memory/MemorySoftware.cs:57`). The private cloud repository could not be searched for another.
- D8 relies on B1 and B2 having landed in M1. If they have not, it falls back to a hand copy of the view, which proves less.
- D11 touches the marketplace folder, which workstream G also edits. DESIGN.md 6.9 fixes the order (D11, then G1 part B and G4a, then G from G6); if that order is not kept the pull requests conflict.
- Leaving the install-by-link handler in place, unreachable, until G7 is a short stay of dead code. It is named here so it is not forgotten.
- `PostgresTable` and `ISqlTable` stay as code with no caller in this repository until someone answers for the private cloud repository.
- D12 changes Postgres `QueryReadOnlyAsync` and SQLite `ExecuteAsync` from an empty answer to a refusal. A caller in the private cloud repository that relies on the empty answer could not be ruled out.
- The Passenger proof (D14a) needs network access to a third-party release. It stays opt-in.

## Needs from other workstreams

Each row names the step on the other side and its milestone. "Lane review" means the edit is made by this workstream and reviewed by the lane that owns the file; there is no step on the other side.

| From | Step | What |
| :--- | :--- | :--- |
| A | A2 to A4 (M0) | A `master` that holds this branch, including `c12f420992`. D1 starts from it; D3a and D12 need that commit there. |
| A | A6 (M1) | Saved data by default, so bound Tasks, Memory and Notes keep their data across a restart. |
| A | A8 (M2) | The rebuild of the memory index and graph after a restart. It edits `software/intochat/memory/Internal/BrainMemory.cs` after D9. A forgotten entry is no longer in the ledger it rebuilds from, so it does not bring back a node that D9's delete removed. |
| A | A15 (M4) | Takes the document corrections this workstream sends: lines that name Qdrant, the `software.json` files, the engineering manifest, and the claims removed in D4. This workstream edits no document. |
| A | Lane review | The launcher edit in D2: the source launcher sets developer mode on for the kernel it starts, on its direct path and its `--dev` path (`os/IntoChat.OS/Boot/IntoChatLauncher.cs`, `os/IntoChat.OS/Boot/LauncherCommand.cs`). |
| B | B1, B2 (M1) | The view fixture helper, the fixtures of Tasks, Calculator and Notes, and their goldens. B1 leaves out Spaces and Gallery once D2 hides them. D8 uses the calculator fixture in place of a hand copy. |
| B | B4 (M1) | Lands after D1 and adds nothing to `ScreenAttribute`. |
| B | B7 (M2) | B's edits to the Files call sites (`software/intochat/files/Internal/FilesViewBuilder.cs:125-126`, `software/intochat/files/Internal/FilesCatalogBuilder.cs:414`, `:422`) are made by B and reviewed by this workstream's lane. They land after D4, which edits the same two files. |
| B | B8 (M2) | Changes no Dock value and adds no uniqueness test; D2 and D1 own both. Window titles are built from the app id in Flutter, so a Preview mark does not reach the native title bar; that is B's to decide. Its pull request 2 edits `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` after D2, C-S1 and C-S1a, and uses the label "Vault". |
| B | B11 (M2) | The one string-literal scanner for C# screens. It must take a second term list that is limited to a set of files, with its own baseline. D4a (M2) runs D4's claims list in it. D4 (M1) does not wait for it: D4's proof is a search. |
| B | Lane review | The Dart changes in D1 (tile model and flyout badge), D4 (the Dart copy test) and D13 (the diagram card). |
| C | C-S1 (M1) | The pane structure through which contributed settings rows are shown; the person-only mark that D6a puts on its buttons; the list of dead toggles, compared once with D14's list of dead keys. It sets the label "Vault" and edits the vault sheet after D2's bundle edit. |
| C | C-S1a (M2) | The person-only check on the secret prompt, in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`, after D2 and C-S1. This workstream asks only for that order. |
| C | C-S5 (M1) | Deletes the Usage app and repoints its two buttons. D1 keeps `usage` in the folded-id list until then. |
| C | C-S6 (M1) | Removes or rewords the claims D4 finds in C's files: five in `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`, two in `software/intochat/chat/Internal/ChatHistory.cs`, and the "Enable E2EE Rooms" row in `software/intochat/chat/Internal/ChatSettingsContributor.cs:19`. |
| C | C-A3b, C-A3c (M2) | The Assistant's screen tools. D1a's refusal covers them. C-A3c refuses a control that carries the person-only mark (D6a), and adds Tasks, Files and Memory to its list only after D6, D7 and D9. |
| C | C-A4, C-A5 (M2) | Land before D9 on `software/intochat/memory/Internal/BrainMemory.cs`. Once D9 lands, C-A4's forget-by-source removes graph nodes through D9's delete, and the wording of "forget this thread" follows D9. C-A4's edits in `software/intochat/calls/Internal/CallsScreen.cs` (line 797) and `software/intochat/notes/Internal/NotesRecorder.cs` (line 123) are made by C after D5 and D10 and reviewed by this workstream's lane. |
| C | C-A1 (M2) | The approval loop, before any connector write tool is made real. No step of this iteration makes one real. |
| C | Lane review | D2 (the bundles of onboarding and the vault sheet) and D2a (one Settings row). C has no step for either. |
| E | E7 (M3) | Binds the Mesh Devices screen, adds its picture fixture in B1's format and sets it back to Ready. Any Settings row for pairing is added by E through C's pane structure. The screen's "screen is Hidden" entries leave the D4a baseline in that pull request. |
| E | E4b (M2) | Makes the existing person-only attribute require the presence token, and audits its current uses. One use is the ledger's answer method (`software/intochat/tasks/Contracts/ITasks.cs:93`). D6a lands after E4b and writes no check of its own. |
| E | None | Nothing else is asked of E. No step of this iteration adds a "Shared via Mesh" mount to Files, a handler for `intochat://` links other than E7's pairing code, or a call server for voice rooms shared between people (a non-goal, DESIGN.md section 3). |
| F | F18 (M2) | Removes the Qdrant line from the cluster unit file (`eng/spark/intochat-spark.service:27`). D3a does not wait for it. |
| F | F12a (M2) | Adds the "voice in use by" state to the Calls voice path after D5. D5 leaves the existing "unavailable" text path for it. |
| F | F's own lane | The model and compute parts of Settings, GPU figures, and the `nvidia/spark`, `apple/mlx` and `microsoft/foundry-local` settings rows. Nothing here touches them. |
| G | G1 (M2) | Decides the ten knowledge pack files, the built-in pack list, the presets and the trust edges. Its part B edits the marketplace folder and lists D11 as a dependency. Part B also deletes the knowledge package's settings fields, among them the "Venn-Abers" field label that D4 reports and does not edit. |
| G | G4a (M2) | Edits the marketplace folder and lists D11 as a dependency. |
| G | G2a (M2) | Lands after D9 and A8 on `software/intochat/memory/Internal/BrainMemory.cs`. It makes D9's listing method its `ListAsync`, and its forget of a pack scope reuses D9's graph delete. |
| G | G6 (M4) | From this step G owns `software/intochat/marketplace/Internal/MarketplaceScreen.cs`. It adds the "Verified" filter and the draft action to the Memory screen, after D9. |
| G | G7 (M4) | Replaces or deletes the install-by-link handler that D11 stops rendering. |
| G | G13 (M4) | Rewords the two description strings of the knowledge package (`software/intochat/knowledge/KnowledgeSoftware.cs:44`, `software/intochat/knowledge/IntoChat.Software.Knowledge.csproj:6`). D4 reports them and does not edit them. |
| Owner | The app product briefs | The state of each app where the Screens table says "owner decides with the briefs". No step waits. |
| Cloud owner | DESIGN.md section 10, decision 10 | The three items listed under "Waits for the cloud owner". None holds up a step. |

## Changes in the reconciliation pass

### First pass

Each line names the ruling (R1 to R16), the section of the rewritten DESIGN.md, or the item of the consistency report (CR) or the builder check (BC) behind it. Where a line of this list and the second list differ, the second list holds.

| Change | Behind it |
| :--- | :--- |
| Header: a "Read at" line names both commits once. Milestone lines list every step id; M2 is named as in the master. | R12, R16, CR 7.15 |
| Goal: limited to listed screens and to the packages that were assessed; three limits stated (eight packages not assessed, the check's scope and count, seeded rows behind Preview until M2). | CR 7.9, 7.10, 7.16; DESIGN.md section 3, G5 |
| Facts 29 to 31 added: the memory graph has no delete; a loopback caller is given the kind "person"; the developer mode default is keyed on topology only. | R9, R1, R14 |
| Steps: the count by size is stated once (21: 7 S, 13 M, 1 L). One rule added for steps that change a screen with a B1 fixture. | R12, CR section 6 |
| D1: the Dock uniqueness test stays here and lands at a ceiling of 2; B8 changes no Dock value. "Depends on" names A2 to A4 and B4. | R9, CR 3.1 |
| D1a and D6a: the stale reference "C-A3" is now the real step ids in workstream C (C-A3b, C-A3c). | Found in this pass; C's file has no step C-A3 |
| D2: owns Dock order and brings the test to 0. Developer mode is off by default on devices, with the tile-list proof changed to match. Cloud-topology defaults are left alone. Fixtures of Spaces and Gallery are removed if B1 has landed. Edits in the Settings package are made here and reviewed by C's lane. | R9, R14, R13, BC 6, BC 7, CR 3.1 |
| D2a: no longer waits on an agreement with C; E adds any pairing row through C's pane structure. | R9 (Settings rows) |
| D3: `PostgresTable` and `ISqlTable` are no longer deleted; nothing in the cloud SDK projects is touched; document lines go to A15. "Depends on" names decision 5. | R13, R9, BC 6 |
| D3a: does not edit or wait for the cluster unit file; F18 removes the line. Document lines go to A15. "Depends on" names decision 5 and A4. | R9, R7, R16 |
| D3b: states that no type in `sdk/IntoChat.Sdk.Connectors` is deleted. | R13 |
| D4: builds no scanner. It does the sweep and supplies the claims list. "Whichever lands first builds it" is gone. A third, temporary reason marks hits on Preview screens that D10, D11 and D12 remove in M2. | R9, CR 3.2, CR 7.10 |
| D4a added (S, M2): the claims list runs in B11's scanner. | R9, R16, CR 3.2 |
| D5: leaves the voice path for F12a; the line that handed shared rooms to workstream E is replaced by the non-goal. | R2, R9 |
| D6: "Depends on" names A6 in M1 and C-A3c. | R16, R5 |
| D6a: answering a task's question is not one of the seven person-only actions; the step keeps the ledger's check, uses C-S1's mark and C-A3c's refusal, and does not use E4b. | R1, BC 1 |
| D7: "Depends on" names B7's later edits to the same files and C-A3c. | R9 |
| D8: uses the calculator fixture of B1 and the golden of B2, which land a milestone earlier; the hand copy is only a fallback. | R16, R9 |
| D9: adds a delete to the in-memory graph, called from every forget path; adds the Refresh command that the review table claimed; the recent-records read is one listing method that G2a reuses; the order on `software/intochat/memory/Internal/BrainMemory.cs` is fixed. | R9, CR 3.16, CR 4.8 |
| D10: "the Sparks" is now "the cluster's boxes"; the durability sentence refers to A6 in M1. | R7, R16 |
| D11: the order in the marketplace folder is stated: D11, then G1 part B and G4a, then G from G6. | R9, CR 3.10 |
| D12, D13: built as binds in M2; hiding is cut 3 of DESIGN.md section 9, and neither step waits for an answer. D12 depends on A4 and D2. | R14, R16, BC 7, CR 2.2 |
| D14: names C-S1 and decision 5. | R9 |
| D15 and the Gallery row: no longer argue from a client attached to a kernel on another machine. | R9 |
| Decision table: DevTools is listed only with developer mode on; Mesh Devices names E7's fixture; Passenger and Postgres rows reworded. | R14, R9, R12, R13 |
| Review tables: P6, P10, P11, P15, P16, P19, P20, MS5 to MS8, MS11, U12, Z4 and Z7 now say what the steps do. MS8 was marked resolved without the fix in D9. | CR 4.8, R9, R13, R14 |
| "Changed to obey DESIGN.md section 6": rows added for `software/intochat/marketplace/Internal/MarketplaceScreen.cs`, `software/intochat/memory/Internal/BrainMemory.cs`, Dock order, the copy scanner, documents, 6.13 and decision 12; the 6.6 row corrected; the 6.8 row notes that the master now agrees. | R1, R8, R9, R13, R14, CR 1.8 |
| "Decisions for the owner": mapped to decisions 5, 10 and 12 of the renumbered section 10. D-e, D-g and D-h moved to "waits for the cloud owner". D-j, D-k, D-l, D-m and D-n removed as settled. | R2, R13, R14, BC 6, BC 7 |
| "Needs from other workstreams": one row per step on the other side, with its milestone; the "Owner" row is now the cloud owner. | R9, R13, R16 |
| Risks: added D4a and M1, what M1 leaves behind Preview, Hidden strings, person and loopback, developer mode, the Dock test, saved data and A8, an E2 slip, the `IMemoryGraph` change, D8's fallback, and the two items that cannot be checked against the private cloud repository. | R16, R1, R14, R9, R5, R13, CR 7.10, CR 7.16 |
| Wording: bare file names replaced by repository-relative paths throughout; "works", "passes" and "quickly" removed where they read as claims. | R12, CR 5.5 |

### Second pass

Each line names the ruling of the second set (R17 to R48) and, where there is one, the item of the recheck report (RR) behind it.

| Change | Behind it |
| :--- | :--- |
| D6a: the list of person-only actions is no longer called "the seven". The step relies on the existing person-only attribute on the ledger's answer method, so it now depends on E4b, which makes that attribute require the presence token. The three mechanisms are named and C-S1's mark is stated as never the check. "Done when" names the callers that do not hold the presence token. | R18; RR 1.4, 7.1 |
| Fact 12 names the attribute and the ledger's check by line. The 6.6 row, review rows P13 and U9, the E rows of "Needs", "Calls" and the risk "Person and loopback" say the same. A risk records that the code marks a method person-only that the list in DESIGN.md 6.6 does not name. | R18 |
| D2: developer mode is off by default in packaged builds and stays on in source and `--dev` runs. The unset key means off in the policy, and the source launcher sets the key for the kernel it starts. Fact 31, "Reuse", "Files", two "done when" lines, the DevTools row, "In scope", P6, MS5, D-b, "Calls", "Risks" and the A row of "Needs" follow. | R20; RR 1.6 |
| D4: its M1 proof is a search whose output is in the pull request; it does not wait for B11 and uses no scanner. D4a runs the list in B11's scanner with its own baseline. The B11 row of "Needs" says so from this side. | R22; RR 3.11, 4.2, 7.4 |
| D2: the order of edits in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is stated (D2, then C-S1 and C-S1a, then pull request 2 of B8), and D2 changes no label; the label is "Vault". A C-S1a row and the B8 row in "Needs", "Not in scope" and a risk follow. | R23, R18; RR 3.1 |
| D4 no longer edits the knowledge package: its "Knowledge" bullet and three files are removed, the three hits are reported to G (G13, G1 part B), and a "done when" line checks that nothing under that folder changed. The knowledge row of the decision table, "Not in scope", D14, MS10, "Needs" rows G1 and G13 and a risk follow. | R24; RR 3.2 |
| D5 and D10: C-A4's edits in `software/intochat/calls/Internal/CallsScreen.cs` and `software/intochat/notes/Internal/NotesRecorder.cs` are made by C after these steps and reviewed by this workstream's lane. The C-A4 row of "Needs" and a risk on the order D10, C-A4, D9 follow. | R25; RR 3.3 |
| Wording: "already real", "already bound", "Real." and "are real" used as claims in the decision table, in D4 and in D11 now read "the code shows ..." or "bound in code". The size scale says once that days are sizes for planning, not promises. | R46, R12; RR 5.6, 5.7 |
| The app product briefs: a header line, one short section, a last column in the Screens table that shows the briefs' state beside this workstream's and marks each differing row "owner decides with the briefs", notes on D-c and D-d, one paragraph under "Decisions for the owner", one "Calls" line, one risk and one "Needs" row. No step, size or milestone changes. | R48; DESIGN.md section 15 |
| Steps: the count by size is restated (21: 7 S, 13 M, 1 L; unchanged), and the milestone of every step is listed beside it (M1 nine, M2 twelve). | R16 as amended, R12; RR section 6 |
| Not changed, because the rulings do not touch this file's steps: restore (R17), the key store (R19), the VPN range (R21), R26 to R45 and R47. This file names no tunnel seam, so it has no "peer id" to replace (R30). | R17, R19, R21, R26 to R45, R47 |
