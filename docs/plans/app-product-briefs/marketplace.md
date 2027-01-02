# Marketplace

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Preview |
| **Size of this app's own work** | M |

## Verdict

Today this is a picture of a store, not a store. The screen shows 29 hand-typed cards with invented versions (MarketplaceStoreCatalog.cs:38-537), and the only real thing behind them is the ArtCraft studio download. Install on a connector, skill, pack or pasted link only adds an id to the screen's own state (MarketplaceScreen.cs:551-561, 615-677); nothing is signed in, downloaded or checked, while badges say 'SignedOfficial'. The one real download has no integrity check, cannot be undone from here, and also starts without this screen whenever a studio window is opened (ui/lib/features/studios/artcraft_install_stage.dart:33-50). The install backend the first brief leaned on (IAppStore) has no tests, no caller for its write verbs and does not list studios. Hide the screen in the first honest build, then bring it back as one small true list: install and uninstall studios by the person's own click.

## What it is for

Marketplace is where the owner of this computer installs and uninstalls things IntoChat can download. At M2 that means ArtCraft studios only; knowledge packs join later with workstream G.

**Closest known product:** Closest to the extensions list in Raycast or VS Code: one list, Install, Uninstall. Not the Mac App Store: there is no seller, payment or review. AI-native part, later: the Assistant finds a missing studio mid-task and asks the person to install it.

**The jobs it must do for real:**

1. See which ArtCraft studios can be installed and which are already on this computer, with the real downloaded version.
2. Install a studio by the person's own click: the download shows a live percent and a plain result, then Open.
3. Uninstall a studio after a confirm: its files are deleted and the row offers Install again.

**Why these states:** M1 Hidden: every install except the studio download is a flag flip, and D11, the step that removes those, is not in M1. Hiding is one attribute value after D1 and D1a and loses nothing: studios still install on first open and Command Center lists and opens apps. M2 Preview: install and uninstall of studios are real and the screen is rebuilt, but the download is not checked against a hash, there is no update, and packs arrive later with workstream G. Ready comes after M2, once the download is checked.

## What is real and what is fake today

**Real**

- Paths are under /Users/jefftilley/Downloads/intocaht-vlad/intochat. File names alone mean software/intochat/marketplace, or software/artcraft/suite for ArtCraft files.
- Studio download works: latest GitHub release, zip download, unpack with a path-escape guard (software/artcraft/suite/Internal/ArtCraftBundleProvisioner.cs:150-332, 334-408).
- The screen calls it on confirm (Internal/MarketplaceScreen.cs:535-537) and reads installed state from disk, not from its own state (167-177).
- Download progress already exists: the provisioner updates a fraction while copying and GetStatus returns it (ArtCraftBundleProvisioner.cs:245-256, 65-69). No screen shows it.
- A stubbed download test exists and can be reused (software/artcraft/suite/Specs/ArtCraftBundleProvisionerFacts.cs:73-123).
- Open works through an OpenWindow intent (MarketplaceScreen.cs:311). Search and the tab filter work over the card list (Internal/MarketplaceStoreCatalog.cs:686-714).
- The real list of apps on this computer is IInstalledApps.List: built-in screens, studio tiles and brain-made apps (Runtime/Workspace/Apps/InstalledAppCatalog.cs:39-91).
- The catalog grain saves listings and skill entries and scans a skill on publish (Runtime/Workspace/Marketplace/MarketplaceCatalog.cs:31-63, 84-111).
- An install backend for brain-made apps exists (AppStore.cs:43-118; AppInstaller.cs:44-114). Only List has a caller (software/intochat/ui/Internal/Shell/Screens/ScreenDirectory.Helpers.cs:62). No test names it.
- The bundle safety scanner and skill signing are real code with specs (Specs/BundleSafetyScanner.feature:4-12; Specs/SkillBundleSigningTrustFacts.cs).
- The screen is a C# Screen drawn by the shared Flutter host. No Marketplace-specific Dart exists (search of ui/lib: two icon names only).

**Fake or untrue**

- 29 hand-typed cards are the catalog, with invented versions '1.6.0' and 'Latest' (MarketplaceStoreCatalog.cs:38-537). The screen bundle says '2.2.0' (MarketplaceScreen.cs:143); the package is 1.0.0.
- Connector, skill, pack and link installs only add an id to screen state (MarketplaceScreen.cs:551-561). No sign-in, no download, no check.
- The install also writes a listing under publisher 'installed' and swallows any error (MarketplaceScreen.cs:686-711). Whether the write guard rejects it was not run.
- Install by Link downloads nothing. It builds a card from the URL text: version '1.0.0', summary 'Signed package from <host>' (MarketplaceScreen.cs:615-677).
- Badges 'SignedOfficial', 'Latest · GitHub' and 'Built-in' are fixed words. Nothing is signed or checked (MarketplaceScreen.cs:284-294, 326).
- Permission lines are typed per card, including 'Download the latest verified GitHub web bundle' (MarketplaceStoreCatalog.cs:51-56, 583-588, 605-610).
- 'Installed & verified.' is written to State.Status (MarketplaceScreen.cs:534, 560), but Render never reads Status (160-271). It is dead text, not a visible claim.
- No hash or signature check before a studio is unpacked, and a pinned fallback URL is used when the GitHub call fails (ArtCraftBundleProvisioner.cs:20-38, 231-281, 451-455).
- Studios cannot be uninstalled: the button is hidden when a provisioner handles the card (MarketplaceScreen.cs:316-317) and the provisioner has no remove verb (ISoftwarePackageProvisioner.cs:15-22).
- Uninstall on other cards acts at once and only drops the id; Undo re-adds it (MarketplaceScreen.cs:317, 572-600).
- 'Launch' is offered for a studio that is not downloaded (MarketplaceScreen.cs:313-315). Opening the window then downloads it (ui/lib/features/studios/artcraft_install_stage.dart:33-50).
- The TinyASR card describes a plugin with no package in software/ (MarketplaceStoreCatalog.cs:112-131). Two E2E tests pin it (Stage07PlatformAcceleratorsAndWaveACapstoneE2EFacts.cs:57-66, 157).
- That test's 'survives restart' check proves nothing for Marketplace: it looks for 'community-tinyasr', which the static card always prints (same file, 98-102).
- Ten knowledge packs are built from a name string with typed node counts and a text 'signature' (Runtime/Workspace/Marketplace/BuiltInKnowledgePacksAndPresets.cs:25-77, 126-141).
- Org policy never runs: no class implements ISoftwareAllowancePolicy except a test stub (sdk/IntoChat.Sdk.Sandbox/Marketplace/MarketplaceSourceContracts.cs:23; Wave8MarketplaceAndPresetsFacts.cs:126).
- The install record is an empty method that discards every argument (Runtime/Workspace/Marketplace/AppInstallerHelpers.cs:75-85). Nothing records who installed what.
- Three catalog sources sit in screen state and are never drawn (BuiltInKnowledgePacksAndPresets.cs:101-124; MarketplaceScreen.cs:53). D11 lists two as naming a host or claim that does not exist.
- Skill bundle bytes are kept in a static in-memory dictionary and are lost on restart (Runtime/Workspace/Marketplace/MarketplaceBlobStore.cs:10). G11 moves them.

## Design frame against the real screen

- How read: design from the committed file design/IntoChat.figcraft (document.json, read in memory), page 4228. Real = the Render code. The app was not run; live tools were not retried.
- Page name says '5 Tabs'; its header text and four window frames show 4 (node 4228 vs 14056; frames 14077, 14128, 14179, 14230). Code has 4 tabs (MarketplaceScreen.cs:189-198).
- All four frames show the same six cards; the Installed frame shows GitHub with an Install button (nodes 14261-14265). Code filters per tab (MarketplaceStoreCatalog.cs:692-702).
- Frame card: 48 px icon, title, one plain description, one button (nodes 14098-14102, 14283). Code: 36 px icon, publisher and version, a pill or badge, up to 3 buttons (MarketplaceScreen.cs:284-318).
- Frame copy is plain: 'Spreadsheets, formulas & Excel workbooks.' (node 14100). Code copy is technical: 'Local-first XLSX spreadsheet & formula studio...' (MarketplaceStoreCatalog.cs:46).
- Frame tabs are 122x32 pills with radius 999 (node 14087); code uses the Tabs control (MarketplaceScreen.cs:189-198). The frame has no refresh button; code adds one (204).
- Frame draws a Windows title bar reading 'IntoChat Marketplace · Discover' (nodes 14078-14082). Code titles the view 'Marketplace' (MarketplaceScreen.cs:270).
- Consent sheet is white (node 14060) while the windows are dark (node 14077), so one page mixes both modes. Sheet radius 18, row radius 12 (nodes 14060, 14063).
- Consent rows are two lines, title plus hint (nodes 14063-14071). Code shows one line per permission, each in its own panel (MarketplaceScreen.cs:348-355).
- Consent text: 'intochat/github · v1.4.0 · SignedOfficial' (node 14062). Code: 'Official Connector · v1.6.0 · SignedOfficial' (MarketplaceScreen.cs:332). Neither version nor signing is real.
- The frame still shows 'Install by Link' (node 14095) and connector cards with Install. Both go, so the frame must be redrawn with the screen.
- Not designed at all: the list + detail layout, light windows, loading, empty, error, download progress, uninstall confirm, narrow window.

## Target screen at M2

```text
Window title: Marketplace                      page frame from B4
+------------------------------------------------------------------------+
| ( All | On this computer )                                  filter row |
| (!) Could not download PdfCraft. Nothing was installed.   [Try again]  |
+------------------------------+-----------------------------------------+
| [ Search                   ] | [icon]  GridCraft                       |
|                              | Spreadsheets and Excel workbooks.       |
|  [ic] DeckCraft              |                                         |
|       Slides and decks       | Not on this computer.                   |
| >[ic] GridCraft              | [ Install ]                             |
|       Spreadsheets           |                                         |
|  [ic] PdfCraft          42%  | Downloaded from GitHub.                 |
|       Edit PDF files         | The download is not checked yet.        |
|  [ic] FigCraft       0.21.0  |                                         |
|       Design screens         | ---- while installing ----              |
|  [ic] PhotoCraft     0.25.0  | [===========>           ] 42%           |
|       Edit photos            |                                         |
|  ...                         | ---- when installed ----                |
|                              | Version 0.20.0                          |
|  list column                 | [ Open ]     Uninstall                  |
+------------------------------+-----------------------------------------+
Under 720 px wide the two panes stack. Uninstall opens a confirm dialog.
```

- Parts: page frame (host default from B4), one filter row, a list column and a detail pane. MasterDetail (sdk/IntoChat.Sdk.UI/Controls/Layout.cs:140) gives both panes and the search field.
- Filter row: one SegmentedControl (Controls/Inputs.cs:586) with 'All' and 'On this computer'. Nothing else in the row. No tabs, no refresh, no link button.
- Rows: ListItem (Controls/Display.cs:60) with icon, title and a one-line description. Trailing text only when it says something: the version when installed, a percent while installing.
- Detail pane: plain nodes. Title, description, a state line, one primary Button (Install or Open), a quiet Uninstall, and ProgressBar (Display.cs:161) while installing.
- Errors: one Banner (Display.cs:152) under the filter row with Try again. Empty search: EmptyState (Display.cs:31). Uninstall confirm: ContentDialog (Controls/Overlays.cs:30).
- Under 720 px wide MasterDetail stacks the panes itself (ui/lib/controls/layout/ic_master_detail.dart:32). No separate narrow layout is written.
- Rows come from IInstalledApps.List tiles that a provisioner can handle: 15 studios today. No typed card list. Built-in apps and connectors are not listed here.
- The version shown comes only from GetStatus. The tile's hard-coded '1.6.0' (software/artcraft/suite/ArtCraftSuiteSoftware.cs:176) is never shown.
- Screen state: filter, search text, selected id, pending uninstall id, last error. Everything else is read each time, so the screen cannot disagree with the disk.
- Keeping an open screen current uses what exists: re-read on open (Screen.cs:211) and a grain timer while the window has viewers (Screen.cs:209; same call as ChatScreen.cs:314).
- Person actions to verbs: browse and search = IInstalledApps.List + GetStatus; Install = EnsureInstalledAsync; Uninstall = RemoveAsync (new); Open = the existing OpenWindow intent.
- Control keys an agent can read: marketplace.filter, marketplace.search, marketplace.row.{id}, marketplace.install, marketplace.open, marketplace.uninstall.
- Keyboard: Enter runs the primary action of the selected row; Esc closes the dialog. Shortcut labels come from B7's client-resolved text, not from screen code.
- No FigCraft frame exists for this layout. It departs from page 4228 (pills and cards) and must be drawn there first.

## Changes a person will notice

- Up to 40 primary buttons on one page: every card has Install or Open (MarketplaceScreen.cs:311-312). One primary action, in the detail pane, for the selected row.
- Header is a loose row of search, tabs, a button and an icon button (MarketplaceScreen.cs:180-204). Replace with one filter row; search lives in the list column.
- Each permission sits in its own panel inside a modal (MarketplaceScreen.cs:348-355). No consent sheet in M2: the detail pane says in one line what Install does.
- Uninstall acts at once today (MarketplaceScreen.cs:317). Ask first with ContentDialog: Uninstall and Cancel.
- Install blocks with no progress: the handler awaits the whole download (MarketplaceScreen.cs:537). Start it, return, show the percent in the row and the detail pane.
- Errors show raw exception text under 'Marketplace notice' (MarketplaceScreen.cs:208-215, 458). Say what failed, what did not change, and offer Try again.
- Dismiss on the error banner sends the cancel-consent signal (MarketplaceScreen.cs:215). Use the banner's own dismiss (Banner.OnDismiss, Display.cs:159).
- Empty result is a Panel with a button, and the spec forbids EmptyState (MarketplaceScreen.cs:228-236; Specs/MarketplaceSteps.cs:193-200). Use EmptyState.
- Hard-coded numbers: 3 columns, gap 16, padding 16, modal widths 540 and 500 (MarketplaceScreen.cs:239-242, 257, 266, 299). Rows and the page frame (B4) remove them.
- 'Launch' on a studio that is not downloaded starts a download without saying so (MarketplaceScreen.cs:313-315). Show Install until it is on disk, then Open.
- A hidden cap of 40 cards drops the rest without telling the person (MarketplaceStoreCatalog.cs:36, 713). No cap in M2.
- No declared window size, no minimum size, no keyboard path (MarketplaceScreen.cs:122; ScreenAttribute defaults are 0). Declare sizes; define Enter and Esc.
- Screen says Category 'Workspace' with Dock 3; the manifest says 'System' (MarketplaceScreen.cs:122; package.manifest.json:9). Pick one. Suggested: System, no Dock slot.
- The refresh button (MarketplaceScreen.cs:204) goes. Status is re-read on open and on a timer while the window is open.

**Wording**

- 'Search apps, ArtCraft studios & connectors...' -> 'Search'
- Tabs 'Discover', 'Apps & Studios', 'Connectors', 'Installed' -> one filter: 'All' / 'On this computer'
- 'Install & Allow' -> 'Install'
- 'Launch' (on a studio that is not downloaded) -> removed; 'Open' appears once it is installed
- 'Installed & verified.' -> deleted (it was never drawn)
- 'SignedOfficial', 'Latest · GitHub', 'Built-in', 'Official Connector · v1.6.0', 'Zone C · GPL-3.0' -> removed; the only fact shown is the downloaded version
- 'Marketplace notice' + raw error -> 'Could not download GridCraft. Nothing was installed.' with 'Try again'
- 'Failed to download GridCraft from GitHub.' -> 'Could not download GridCraft. Nothing was installed.'
- 'No matching packages' + long subtitle -> 'Nothing found' / 'Try another word.' / 'Clear search'
- 'Download the latest verified GitHub web bundle into ~/.intochat/software/artcraft/gridcraft' -> 'Downloaded from GitHub. The download is not checked yet.'
- 'Local-first XLSX spreadsheet & formula studio with live Assistant cell citations.' -> 'Spreadsheets and Excel workbooks.'
- Studio tile text 'High-Performance Spreadsheet & Pivot Engine (.xlsx, ...)' -> one plain line per studio, written once in the ArtCraft catalog (D4)
- 'Uninstalled GridCraft.' + 'Undo' -> ask first: 'Uninstall GridCraft? The app's files are deleted from this computer.' Uninstall / Cancel
- Bundle text 'Clean 4-tab App Store for IntoChat apps, ArtCraft studios, and official connectors.' -> 'Install and uninstall ArtCraft studios.'
- Package text 'Unified catalog for Apps, Knowledge Packs, and Skills governed by IntoChat Cloud distribution.' -> 'Installs and uninstalls add-ons on this computer.'
- Design window title 'IntoChat Marketplace · Discover' -> 'Marketplace'

## How an agent uses it

**Today**

- No typed tools: the package registers no ISoftwareToolContributor (search of software/intochat/marketplace: not found).
- The built-in Assistant has no screen tools yet (C-A3b and C-A3c are M2). It does have window_open (software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:387).
- So the Assistant can open a studio that is not downloaded, and the window then downloads it unasked (artcraft_install_stage.dart:33-50). Read from code, not run.
- Outside agents on the kernel MCP endpoint can read and press this screen (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:51, 64). An E2E test does it (McpScreenUserJourneysFacts.cs:163-213).
- On that path confirm-install calls the studio download directly, with no approval step (MarketplaceScreen.cs:519-537). Read from code, not run.
- neurons_call also exists there (os/IntoChat.Kernel/Mcp/Tools/NeuronTools.cs:47). AppStore refuses Install and Update for a caller that is not a person (AppStore.cs:85-86, 94-95).
- Which caller an Assistant tool call carries: not found. A contributed tool receives only a brain id (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19).
- The approval flag on a tool is declared and never read (search for RequiresApproval in software, sdk, os: declarations only). C-A2 fixes that.
- The screen bundle declares two operations, open and refresh (MarketplaceScreen.cs:145-149). Neither changes data.

**Target tools**

- M2: marketplace_list(installed?: bool, cursor?, limit?: max 50) -> {kind:'marketplace.list', items:[{id, title, description, installed, version?, installing?}], nextCursor?}. Read-only; does not ask.
- Later: marketplace_install(id) -> {kind:'marketplace.item', id, installed:true, version}. Asks first, every time: it installs code. Needs C-A1 and C-A2.
- Later: marketplace_uninstall(id) -> {kind:'marketplace.deleted', id}. Asks first, every time: it deletes files. Needs C-A1 and C-A2.
- All three call what the screen calls: IInstalledApps.List, then the provisioner's GetStatus, EnsureInstalledAsync and RemoveAsync. Errors: not_found, unavailable, not_allowed.
- Generic screen tools: screen_act never works here; Marketplace is on the fixed never list (C-A3c). screen_read works only if the owner adds it to the screen tool list (C-A3b).
- Not tools of this app: opening an item (window_open), 'what apps do I have' (apps_list, Command Center), importing a pack file (person only, G7).

**Example**

M2. Person: "Is there something for spreadsheets?"
1. marketplace_list({}) -> items include {id:"gridcraft", title:"GridCraft", installed:false}.
2. Assistant: "GridCraft is not on this computer yet. Open Marketplace and press Install." It installs nothing itself.
3. The person presses Install. The row shows the percent, then the version.
4. A later marketplace_list({installed:true}) includes gridcraft with that version.
Later, with marketplace_install({id:"gridcraft"}): the chat shows one approval card naming GridCraft and its source, with Allow once and Deny. Only the person can answer it. After Allow once the same download runs and the open Marketplace window shows the percent on its next timer tick.

## Speed and load

- Every render checks the disk once per card (MarketplaceScreen.cs:167-177 -> ArtCraftBundleProvisioner.cs:71-75). Read status once per refresh or timer tick and keep it in a field.
- Each search keystroke is written to storage: LiveChange plus Show (MarketplaceScreen.cs:188, 478). Use ShowEphemeral for search text (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59).
- The whole catalog is rebuilt on every render and again in every FindCard call (MarketplaceScreen.cs:164, 682-684). Gone with the typed catalog.
- Screen state stores full copies of apps, skills and packs and rewrites them on each Show (MarketplaceScreen.cs:447-454). Keep view state only.
- Install holds the screen for the whole download (MarketplaceScreen.cs:537). Do not await it; the provisioner already de-duplicates a running download (ArtCraftBundleProvisioner.cs:147).
- Opening the screen calls every connector descriptor one after another (MarketplaceScreen.cs:396-407). Gone with the connector cards.
- The timer runs only while the window has viewers, and a tick publishes only when the view text changed (Screen.cs:63-66, 209). Nothing polls while the window is closed.
- The link field also saves every keystroke (MarketplaceScreen.cs:376, 611-612). Gone with the feature.

## Work

**For M1**

1. Set Stage = Hidden on MarketplaceScreen (MarketplaceScreen.cs:122). Needs D1 and D1a. In D2 this moves Marketplace from the Preview list to the Hidden list.
2. Keep the package loaded. It hosts the launcher list (InstalledAppCatalog.cs:16), the catalog grain, AppStore and AppVisibilityPolicy. Only the screen is hidden.
3. Delete the three handlers nothing sends: set-skill-filter, select, request-uninstall (MarketplaceScreen.cs:79-83, 94-95, 488-494, 568-569).
4. Delete the TinyASR card with its Zone C badge and licence panel (MarketplaceStoreCatalog.cs:31-32, 112-131; MarketplaceScreen.cs:290-291, 324-326, 335-346).
5. Delete the screen's AllowancePolicy property and its two checks (MarketplaceScreen.cs:139, 501-508, 524-532) with the one test that sets it (Wave8MarketplaceAndPresetsFacts.cs:103-130).
6. Delete the dead status texts, 'Installed & verified.' among them (MarketplaceScreen.cs:474, 534, 548, 560, 583, 598). Nothing draws State.Status.
7. Fix E2E tests that open the hidden screen: McpScreenUserJourneysFacts.cs:97-98 and 162-215; Stage07PlatformAcceleratorsAndWaveACapstoneE2EFacts.cs:57-75, 98-102, 148-163.
8. Remove 'marketplace' from the shared E2E screen list in the one change that edits it for all hidden apps (KernelFullSystemDurabilityFacts.cs:12).
9. Correct the package text that promises Knowledge Packs, Skills and 'IntoChat Cloud distribution' (Software.cs:64; package.manifest.json:8). D4 owns the wording pass.
10. Do not touch the pack list, presets, trust edges or the install-by-link handler in M1. G1 and G7 own them (DESIGN.md 6.9).

**For M2**

1. Draw the list + detail frame on FigCraft page 4228 (design/IntoChat.figcraft) before building. No B step draws new frames; see needs_new_shared_work.
2. SDK: add one verb, RemoveAsync, to ISoftwarePackageProvisioner (sdk/IntoChat.Sdk.Sandbox/Apps/ISoftwarePackageProvisioner.cs:15-22). No list verb is needed.
3. ArtCraft: implement it in software/artcraft/suite/Internal/ArtCraftBundleProvisioner.cs. Delete the studio from every folder the lookup reads (Contracts/IArtCraftStudio.cs:253-302). Needs A7.
4. Rewrite software/intochat/marketplace/Internal/MarketplaceScreen.cs as a view. Rows are IInstalledApps.List tiles that a provisioner can handle; status comes from GetStatus.
5. Screen state keeps only filter, search text, selected id, pending uninstall id and last error. Saved through grain state (A6). Leave the old serializer ids unused, not reused.
6. Build it from controls that exist: SegmentedControl, MasterDetail with its built-in search, ListItem, Banner, ProgressBar, EmptyState, ContentDialog.
7. Install starts the download and returns. A grain timer re-reads status while the window has viewers and publishes with ShowEphemeral (Screen.cs:59, 209).
8. Uninstall asks first with ContentDialog, the pattern C-C5 uses for thread delete (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30). Only then call RemoveAsync.
9. In the same change delete Internal/MarketplaceStoreCatalog.cs and the old signals, handlers, consent sheet, link sheet, undo banner and state fields.
10. Add Internal/MarketplaceToolContributor.cs with one read-only tool, marketplace_list, and register it in Software.cs ConfigureServices (Software.cs:72-112).
11. Replace Specs/AppStoreExperience.feature and its .feature.cs, Specs/MarketplaceSteps.cs:170-266 and ui/test/marketplace_v5_store_test.dart with a real spec, a B1 fixture and B2 goldens.
12. E2E: restore the screen read (McpScreenUserJourneysFacts.cs:97-98) and replace the fake GitHub journey with install and uninstall on a stubbed download.
13. Declare window sizes on the [Screen] attribute (none today, MarketplaceScreen.cs:122) and set Stage = Preview. Proposed: 1040x720, minimum 720x520.
14. Agree file order with workstream G: G1 and G4a edit this package in M2, and G owns MarketplaceScreen.cs from G6 on (G-knowledge.md:647).

**Later**

- Check each download against a published hash before unpacking. The studio release pipeline (github.com/storytold) must publish hashes first; this repository cannot do it alone.
- Then set Stage = Ready and drop the line 'The download is not checked yet.'
- Assistant write tools marketplace_install and marketplace_uninstall, asking the person every time. After C-A1 and C-A2 are proven and a tool call carries who is asking.
- Update for an installed studio. Today an installed studio is never refreshed: the window skips the install when a copy is present (artcraft_install_stage.dart:41-47).
- Cancel for a running download. The provisioner ignores its cancel token today (ArtCraftBundleProvisioner.cs:147), so no Cancel button ships before that is fixed.
- Knowledge packs on this screen: 'My pack' (G6), 'Install from file' (G7), 'From paired devices' (G11). Workstream G builds them at M4.
- Apps written inside a brain and published to the catalog: IAppStore Install, Update, Remove. The backend exists with no tests; it needs its first tests before any screen uses it.
- Connections, only if Settings hands the job back. Settings owns them and Connect is hidden this iteration (C-S4).
- The name: 'Marketplace' promises sellers and reviews. Revisit when packs from other people can be installed (G11).

## What gets deleted

**Safe to delete in M1**

- MarketplaceSetSkillFilter, MarketplaceSelectItem, MarketplaceRequestUninstall and their handlers (MarketplaceScreen.cs:79-83, 94-95, 488-494, 568-569). Searched software, sdk, os, tests, ui: no sender.
- TinyASR card and the IsZoneCIsolated and LicenseSpdx card fields (MarketplaceStoreCatalog.cs:31-32, 112-131), with the Zone C badge and panel (MarketplaceScreen.cs:290-291, 324-326, 335-346).
- Deleted with it: the TinyASR steps in Stage07PlatformAcceleratorsAndWaveACapstoneE2EFacts.cs:57-75, 98-102, 148-163. The Settings restart checks in that test stay (39-55, 93-96).
- MarketplaceScreen.AllowancePolicy and its two checks (MarketplaceScreen.cs:139, 501-508, 524-532). Deleted with it: the fact and stub at Wave8MarketplaceAndPresetsFacts.cs:103-130. Nothing else sets it.
- Status texts written to State.Status: 'Installed & verified.', 'Marketplace refreshed.', 'Uninstalled.', 'Restored.' (MarketplaceScreen.cs:474, 534, 548, 560, 583, 598). No reader found.
- Marketplace_InstallsCreativeStudioExperience (McpScreenUserJourneysFacts.cs:162-215) and the read at 97-98: both open the hidden screen. D1a's tests prove the refusal. M2 puts real ones back.

**Delete only together with its replacement**

- Internal/MarketplaceStoreCatalog.cs (727 lines): with the M2 rewrite. MarketplaceCustomLinkItem is a saved state field and a JSON context entry (MarketplaceScreen.cs:41, 117).
- Old screen signals and handlers (MarketplaceScreen.cs:85-113, 496-677): with the rewrite and the tests that send them (Specs/MarketplaceSteps.cs:176-260; ui/test/marketplace_v5_store_test.dart:58-196).
- Specs/AppStoreExperience.feature, its generated AppStoreExperience.feature.cs and MarketplaceSteps.cs:170-266: with the new M2 spec. Steps at 57-168 serve three other features and stay.
- ui/test/marketplace_v5_store_test.dart (201 lines of hand-built JSON): only when a B1 fixture and B2 goldens of the real screen replace it. It is the only two-size render test today.
- PersistInstallToCatalogAsync, RemoveInstallFromCatalogAsync and the 'installed' publisher branch (MarketplaceScreen.cs:686-724, 441-445): with the old confirm handlers.
- MarketplaceOpen's Input, View, Section and NormalizeTab (MarketplaceScreen.cs:68, 726-732): with the tabs. The bundle's 'open on the requested tab' operation (147) changes in the same edit.
- KnowledgePacks, Presets, trust edges and the pack verbs (IMarketplace.cs:39-45): G1 deletes them, not this brief. Wave8MarketplaceAndPresetsFacts.cs:24-56 goes with G1.
- DefaultSources and the Sources state field (BuiltInKnowledgePacksAndPresets.cs:101-124; MarketplaceScreen.cs:31, 53): with the rewrite, after G1. ListSources and UpsertSource then have no user.
- SDK types left without a user after that: MarketplaceSourceDescriptor and PresetOperatorBundleValidator (MarketplaceSourceContracts.cs:15, 31). Keep their tests until then; check the cloud wire first.
- Counter MarketplaceTabViews (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:84): with the tabs and the listener at MarketplaceSteps.cs:48. MarketplaceSafetyScans stays; the real scanner uses it.
- The hub's own 'Install Latest' button and handler (software/artcraft/suite/Internal/ArtCraftHubScreen.cs:187-188, 287-301): when Marketplace Install ships. The ArtCraft brief owns that file.
- IAppStore write verbs, AppInstaller and the /apps install, update, import, delete routes (AppsEndpoints.Install.cs:16-17; AppsEndpoints.cs:76-77): keep or delete with the brain-made apps decision.
- ShippedInstall and FeatureCatalog.BootSet (Runtime/Workspace/Features/FeatureCatalog.cs:110-121, 219-248): no caller found by search. Delete with that same decision, after a Release build.

## Done when

1. M1 test: IInstalledApps.List() on a default device has no Marketplace tile; view read, screen action and window_open for 'marketplace' all answer 'not available' (D1a's harness).
2. M1: a repo search for 'community-tinyasr', 'Zone C', 'set-skill-filter' and 'request-uninstall' finds nothing. Release build and architecture tests pass.
3. M2 spec, stubbed download and temp install root (as ArtCraftBundleProvisionerFacts.cs:73-123): Install returns at once; a later view generation shows a percent, then the downloaded version.
4. M2 spec: with the stub failing, the view shows 'Could not download PhotoCraft. Nothing was installed.', the row still offers Install, and the temp root holds no studio folder.
5. M2 spec: Uninstall shows the dialog; Cancel keeps the folder; Uninstall deletes it from every lookup root; a fresh screen activation shows Install for that row.
6. M2 spec: marketplace_list returns the same ids and installed flags as the rows; after Install by click the next call says installed:true. No install or uninstall tool is registered.
7. M2: the screen's B1 fixture holds none of 'verified', 'Signed', 'Official', '1.6.0', 'PIN-Vault', 'Zone C' or a file path. Ten search signals cause zero writes to the state store.
8. M2: B2 goldens pass in both default themes at 1040x720 and 720x520 with zero overflow, and the [Screen] attribute declares those sizes.

## Depends on

**Steps of the existing plan**

- D1: the Stage property (Ready, Preview, Hidden). M1 sets Hidden here, M2 sets Preview.
- D1a: a hidden screen is refused by view read, screen action, screen directory and window_open. Without it Hidden only unlists.
- D2: applies the states. This brief asks D2 to list Marketplace under Hidden until the M2 rewrite lands.
- D4: the wording pass for bundle and package descriptions, and one plain line per studio (ArtCraftSuiteSoftware.cs:161-163).
- A3: merges security pull request #1125 (marketplace bundle verification) before other work in this folder.
- A6: the screen's view state (filter, search, selection) is saved through grain state (A6).
- A7: one home folder. Install and Uninstall must agree where a studio lives (ArtCraftBundleProvisioner.cs:502 and IArtCraftStudio.cs:289 are on A7's list).
- B1, B2: a view fixture and goldens for the new screen. B3, B4: row fill and page frame, so the screen sets no padding or widths by hand.
- B11: the copy check. It already lists 'PIN-Vault'; the new screen must pass with no baseline entry.
- C-C5: the ContentDialog confirm pattern, reused for Uninstall.
- C-A2: contributed tools honour the approval flag. Not needed for marketplace_list; required before any write tool.
- C-A1 and C-A3c: the approval loop and the never list. They decide how the Assistant may ever install. Both are M2 and must be proven first.
- G1 and G4a: edit this package in M2 (pack code; write verbs off the shared surface). G6, G7, G11 add pack sections to this screen after M2.

**Where the existing plan already covers this app, and where this brief differs**

- D2 puts Marketplace in Preview at M1. This brief says Hidden at M1: D11, the step that removes the fake installs, is not in M1 (DESIGN.md section 8), so Preview would ship them.
- D11 (only real installs) is absorbed by the M2 rewrite. Same goals: no install without a provisioner, no 'verified' text, no typed cards, no link sheet. The card grid is deleted, not pruned.
- D11 keeps built-in apps as 'Included' cards. This brief drops them: Command Center owns the list of apps (cross-app ruling), and a row with no action adds nothing.
- D11 keeps connector cards that open Settings. This brief drops them: Settings owns Connections (C-S4) and Connect is hidden there this iteration.
- D11 leaves the install-by-link handler for G7. The rewrite deletes it with the old screen. G7 allows that: it removes the modal only 'if D11 has not yet'.
- D1 shows the Preview mark on 'Marketplace built-in cards'. With no built-in cards here, that surface goes; the mark stays in Command Center and the tray flyout.
- C-A3c puts Marketplace on the screen_act never list. Kept. It is the one fixed exception to 'every app through the generic screen tools'; the Assistant's path here is typed tools.
- DESIGN.md owner decision 5 (delete about 34 store cards that cannot be installed) is carried out here by deleting the whole typed catalog. It still needs the owner's yes.
- G6, G7 and G11 plan 'My pack', 'Installed' and 'From paired devices' on this screen at M4. They attach to the M2 filter row. This brief builds none of them.
- F-spark.md does not mention this app. Nothing here touches the cluster.

**Shared work no step covers yet**

- A FigCraft frame for the list + detail layout before the screen is built. B9a only aligns values and B10 only exports pictures; no step draws a new frame. Needs owner decision 9.
- window_open on a studio that is not downloaded must not start a download unasked. The window installs on open today (artcraft_install_stage.dart:33-50). D1a only covers Hidden ids.
- One tool result and error shape, and a tool name check (app prefix, fixed verbs). C-A2 covers approval only. Needed so marketplace_list is not a hand-written JSON string.
- A tool call must carry who is asking. A contributed tool gets only a brain id (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19). Needed before install or uninstall tools.
- A shared way for an open screen to follow a backend change does not exist; only ChatScreen has its own observer (ChatScreen.cs:195-200, 762-775). M2 here uses a timer and does not need it.
- Published hashes for studio releases (github.com/storytold). Outside this repository. Until they exist no download can be checked and this app stays Preview.
- One owner for the other studio install paths: the hub's button (ArtCraftHubScreen.cs:287-301) and POST /api/artcraft/{id}/install (ArtCraftWebEndpoints.cs:95-120). Suggested: the ArtCraft brief.

## Size and risks

M1 is S: one attribute value, five small deletions and three test edits. M2 is M: a screen rewrite of about 300 lines on controls that exist, one new provisioner verb in the SDK and the ArtCraft package, one read-only tool, and replaced specs. It is M only because install and uninstall tools, connections, update, paging, packs and the IAppStore route are cut or moved to Later. The first brief said L and the checker said XL; both counted that wider scope. About 730 lines of typed catalog are deleted at M2 (the checker's 915 also counts the 188-line pack file, which G1 owns). Nothing was built or run for this brief; every finding is from reading code.

- Unchecked code: a studio zip from GitHub is unpacked with no hash or signature check (ArtCraftBundleProvisioner.cs:231-281). True today with or without this screen. Stay Preview until fixed.
- Hiding the screen does not stop studio downloads. Any open of a studio window downloads it, including one the Assistant opens with window_open.
- Once the screen is back, an outside agent on the MCP endpoint can press Install with no approval. That endpoint's security belongs to workstream E.
- GitHub rate limits or no network: the code falls back to pinned versions that may be old or missing (ArtCraftBundleProvisioner.cs:20-38, 451-455). The error text must say what happened.
- Uninstall may miss a copy: lookup reads three folders, the provisioner writes one (IArtCraftStudio.cs:253-302; ArtCraftBundleProvisioner.cs:494-503). A studio window may also be open.
- Old saved screen state (alias app.marketplace.state, 19 fields) must still load after fields go. Leave serializer ids unused. Not tested for this brief.
- Three lanes edit this folder: this brief, workstream G (G1, G4a, then G6 on) and security pull request #1125. Without an agreed order, expect merge conflicts.
- IMarketplace is [Shareable, Public] (Contracts/Marketplace/IMarketplace.cs:19) and the cloud repository was not available. Removing verbs needs G4a's care and a check of the cloud wire.
- Another session is working in this tree. File and line numbers were read on 2027-01-02 on branch mac-optimizations and may have moved.
- After the cut this is a 15-row studio manager. If the owner expects a real store at GoLive, that is a different and much larger project.

## What the check changed

- Verdict changed from 'ship reduced on IAppStore' to Hidden at M1 and Preview at M2. IAppStore has no tests, no caller for Install, Update or Remove, and does not list studios. The checker was right.
- The owning contract is no longer IAppStore. M2 uses what is real: IInstalledApps for the studio tiles and ISoftwarePackageProvisioner for status, install and one new verb, remove.
- Six tools cut to one at M2 (marketplace_list). Install and uninstall are Later and ask every time. marketplace_remove became marketplace_uninstall; 'what apps do I have' moved to Command Center.
- Invented kit parts removed: Page, Toolbar, Section, Inspector, VirtualList, Footer, InlineStatus, Follow. The layout uses MasterDetail, ListItem, SegmentedControl, Banner, ProgressBar, ContentDialog.
- Connections dropped from this app: Settings owns them (C-S4). Built-in apps dropped from the list: Command Center owns it. Both follow the cross-app rulings.
- Found in the existing plan and missed by the first brief: C-A3c puts Marketplace on the Assistant's never list for screen_act. The agent path here is typed tools only.
- 'Installed & verified.' is not shown to anyone. It is written to State.Status, which Render never reads. Now listed as dead text to delete, not as a visible lie.
- 'Progress reporting is missing' was wrong; the provisioner already reports it. 'About 1,650 lines of fake catalog' was wrong; the two files are 727 + 188 = 915 lines.
- Confirmed and kept from the checker: a studio window downloads on open, so removing 'Launch' here does not stop unasked downloads. Listed as new shared work.
- Unsafe deletions fixed: pack arrays belong to G1; SDK type tests stay until the types go; the Flutter test stays until a real fixture replaces it; the feature's generated twin is named.
- Dropped 'org policy' and 'who added it'. No policy class and no install record exist (AppInstallerHelpers.cs:75-85), so both were new builds presented as wiring.
- Done-when lines restated so a spec can prove them: grain level, stubbed download, temp install root, named sizes. The '1 second', '256 KB' and 'no GitHub text' lines were removed.
- One checker point overturned: it asked to keep the Stage07 restart check for Marketplace. That check only finds a string the static card always prints (lines 98-102), so it proves nothing.
- A new list verb on the provisioner (checker's missing work) is not needed: studio tiles already come from IInstalledApps.List (InstalledAppCatalog.cs:86-90).
