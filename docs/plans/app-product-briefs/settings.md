# Settings

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Not ready today: 19 of 21 stored switches do nothing else, the Connections buttons only print a line, and download rows invent progress when the backend is silent. General and Appearance open with built-in defaults instead of your saved values, and no code in the app applies the theme you pick. The pane GoLive depends on, AI, is real underneath, but it shows box names and a LAN address, and its Test button never calls a cloud account. The design file has no frame for the cluster at all. The existing plan already fixes the base (C-S1 to C-S6, B6, F14); this brief removes what those steps leave fake and gives the screen a target shape.

## What it is for

Settings is where one person chooses what answers their chats (the private cluster, this computer or a cloud account), makes IntoChat look and sound like theirs, and keeps the keys and data it holds.

**Closest known product:** macOS System Settings: a sidebar and plain form panes. The difference: the Assistant can read the same panes and change the same values, and it asks first.

**The jobs it must do for real:**

1. Choose what answers: see the private cluster's real state, connect it, pick where chats may run and which model does each job. Must work with the cluster off.
2. Make it yours: your name, the assistant's name and language, light or dark, theme, companion. A change shows in every open window.
3. Keep keys and data safe: add, replace or remove a key in a sheet only the person can use; see where data is stored; back it up; keep the app updated.

**Why these states:** Settings is the only place to connect the cluster and add a key, so it cannot be hidden. It is Ready at M1 only if the M1 list lands: every fake control deleted, and Connections, People and Danger taken out of the sidebar. If that slips, declare Preview with step D1, not Ready. M2 stays Ready: the panes are rebuilt on existing controls, Connections returns bound (C-S4), the cluster card arrives (F14) and the typed tools ship.

## What is real and what is fake today

**Real**

- Files: Settings screens are in software/intochat/settings/Internal and its Panes folder. ModelRegistry.cs is in software/intochat/assistant/Internal. Read at commit c12f420992.
- The preferences grain stores names, theme and language and announces each save (UserSettings.cs:265-276; sdk/IntoChat.Sdk.Settings/IUserSettings.cs:86-102).
- Appearance writes mode, theme, density and motion to that grain (AppearanceScreen.cs:94-121). The value is stored; see today_fake for what is missing.
- The AI pane reads the router and writes the mode, the model per job and the cluster address (AiProvidersScreen.cs:1492, 1336, 1083, 1269).
- The cluster is found from a stored address or a search on the local network (software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:34-43).
- Model download, pause, resume and remove call the provisioner (AiProvidersScreen.cs:1127, 1152, 1180, 1212).
- Keys: the list shows name and last 4 characters, remove works, and the vault refuses callers that are not the person (SettingsScreen.cs:747-755, 386-396; VaultPolicy.cs:57-67).
- The key sheet keeps the typed value out of stored state and out of the view (SecureVaultWindowScreen.cs:56-57, 98).
- Updates: status on open, check, auto on or off, restart to update (GeneralSettingsScreen.cs:79, 215, 232, 254).
- Display name goes to preferences, handle and bio to the profile, the assistant's name to the agent directory (GeneralSettingsScreen.cs:143, 170, 178; AiProvidersScreen.cs:234-235).
- Companion on or off and mascot are stored by a real grain (Preferences/Companion.cs:23-43). Its pane cannot be reached today.
- Voice model selects and the Caramel switch set the hear, speak and talk models in the registry (SettingsScreen.cs:477-480, 673-695, 728-740).
- The Downloads switch grants and revokes folder access through the lease broker (SettingsScreen.cs:426-450).
- Plan and billing rows call a real cloud billing client (Software.cs:73-74; AiProvidersScreen.cs:1538-1550).
- Backup export writes an encrypted archive and verify reads it back (BackupExportWorker.cs:114, 223). There is no restore.
- The content area already has a page frame: 24 px padding and a 920 px cap (ui/lib/controls/navigation/ic_navigation_view.dart:80-84).
- Outside agents already read and press Settings through screen_read and screen_act, child panes included (tests/IntoChat.Tests.E2E/Kernel/Stage06SettingsAndOnboardingUxE2EFacts.cs:40-57).

**Fake or untrue**

- 19 of 21 switches only store a flag in the screen and answer 'Updated <flag>.' (SettingsScreen.cs:452-482). Only the Downloads access and Caramel voice switches do work.
- Four panes cannot be reached: Apps, ArtCraft, Notifications and Companion are in the switch (SettingsScreen.cs:248-257) but the name mapper never returns them (1090-1103).
- Connections: connect, probe, sync and disconnect only set a text (ConnectionsScreen.cs:195-197). The list is hardcoded (51-58). Refresh asks the wrong grain type and hides the error (221, 227).
- Download rows invent progress when the provisioner is silent: 25% at 38 MB/s, and on resume 'passed SHA-256 verification and is Ready' (AiProvidersScreen.cs:1136-1137, 1189-1198).
- 'Test' is not a test. It sends nothing to a cloud account and ignores the target unless it is ollama or llamacpp (ModelRegistry.cs:326-359).
- Saving a key in the AI pane ignores the vault's answer and always says saved, then shows 'Connected' with no call (AiProvidersScreen.cs:1376, 1397, 441).
- The key sheet says 'Saved' even when no vault exists, and its second write ignores the result (SecureVaultWindowScreen.cs:172, 191, 220).
- Theme is stored but not applied. Nothing in ui/lib calls the theme setters (ui/lib/theme/ic_theme.dart:119-148). B6 fixes this.
- General and Appearance open with built-in defaults, not the saved values. Neither reads the grain on open (GeneralSettingsScreen.cs:17-18, 74-82; AppearanceScreen.cs:13-21).
- A handle or bio edit sends the screen's defaults and an empty pinned-apps list, and the profile stores them (GeneralSettingsScreen.cs:170, 178; Preferences/UserProfile.cs:19-36).
- Write errors are dropped and a success text is shown (GeneralSettingsScreen.cs:276-281 with 144; AppearanceScreen.cs:125-130 with 95).
- Voice latency test times a model lookup and prints a fixed '0 MB GPU VRAM' (SettingsScreen.cs:704-726). The 'Cloud Realtime' option id exists nowhere else in the code: not found.
- Quota row always says 'Within Cap': its inputs are never set (AiProvidersScreen.cs:1565-1591). 'Upgrade plan' opens the pane it is on (1628). 'Add BYO key' sets an id nothing reads (1629).
- Hardware meters: used GPU memory is never set (AiProvidersScreen.cs:384) and 'System RAM' shows the server process size (375-377).
- Five AI values are written and never read: auto-route, live-thinking, prefer-local, routing-profile, ollama endpoint (AiProvidersScreen.cs:1300, 1315, 1329, 1356, 1363).
- Reset Cache and Delete Account only print a message (SettingsScreen.cs:489-490). pgAdmin and SQLite import do the same (590-613).
- Team invites cannot reach the cloud: nothing registers ICloudInvitePort outside a spec (software/intochat/settings/Specs/TeamInviteFacts.cs:25, 78).
- Language: General saves codes such as uk-UA, the shared list uses names such as Norsk (GeneralSettingsScreen.cs:85-88; SettingChoices.cs:48-56). Interface translation: not found.
- Storage: the Columnar meter is never set and the 16 GB quota is a constant (SettingsScreen.cs:72, 75). The engine label is wrong when state is in memory (A-base.md fact 6).
- Assistant name has two stores. The pane writes the agent directory, which screens read. The tool writes preferences, which no screen reads (ChatScreen.cs:884-892; DigitalBrainToolFunctions.cs:405).
- Rows other packages contribute to the Connections and AI sections are never drawn; the row drawer is called for six sections only (SettingsVaultAndAccessPanes.cs:70, 106, 141, 205).

## Design frame against the real screen

- How read. Design: the committed file design/IntoChat.figcraft, pages 4110 (12a) and 28655 (12b), read in memory, not extracted. Real: the C# screen code. The live screen was not read.
- Cluster: the two Settings pages contain no text with cluster, Spark, PGX or DGX (0 matches). The GoLive feature has no design frame. Code shows a cluster row (AiProvidersScreen.cs:493-511).
- Sidebar: frame has Apps & Studios, Vault & Secrets, Storage & Files, People & Mesh, Notifications & Shortcuts. Code has Voice & Calls, Storage & Studios, People & Team, no Apps (SettingsScreen.cs:177-189).
- Keys: the frame says all keys are 'sealed in Vault & Secrets' with '+ Add Key' buttons. Code has five key fields typed in the AI pane (AiProvidersScreen.cs:448-454, 601-607, 1041-1047).
- Key sheet: frame asks to unlock with a PIN ('Unlock & Seal Key'). Code has a name field and a value field and no PIN (SecureVaultWindowScreen.cs:87-105).
- Mode: the default frame shows Auto / Fast / Deep. The v1.7 frame and the code show Local Only / Local First / Balanced / Cloud Frontier (AiProvidersScreen.cs:184-190). The frames disagree.
- Appearance: frame has segmented controls, 4 presets and the mascot picker on one pane. Code has 3 dropdowns and 7 presets, and the picker cannot be reached (AppearanceScreen.cs:70-80).
- Danger: frame has Clear cache and Wipe vault with a confirm sheet. Code has Export, Reset cache, Delete account and no confirm (SettingsWorkspaceAndSystemPanes.cs:336-350).
- Connectors: frame lists Linear, Slack, Discord, Notion. Code lists Google Calendar, Google Workspace, GitHub, Linear, Remote MCP (ConnectionsScreen.cs:51-58).
- Window: frame is 1160x720 with its own title bar and window buttons drawn as text. Code asks 940x660 and the plan keeps the native title bar (SettingsScreen.cs:165; DESIGN.md section 11).
- Both sides show internal words: ILightModel, Q4_K_M, SHA-256, WDA_EXCLUDEFROMCAPTURE, PostgreSQL 18 + pgvector. design/DESIGN.md:55 says to hide such words.
- A third frame, 'Settings v1.8 Master-Detail', is a stub: boxes holding component names such as 'MemoryMeter' and 'DownloadProgressRow'. It is not a layout to copy.

## Target screen at M2

```text
+--------------------------------------------------------------------------+
| Settings                                                                 |
+----------------+---------------------------------------------------------+
| General        | AI                                           [ Test ]   |
| AI           < |                                                         |
| Appearance     | PRIVATE CLUSTER                                         |
| Secret Vault   | <cluster name>   Ready. 2 of 4 chat slots in use.       |
| Connections    | <address>        LAN only, names are not verified       |
| Storage        |                                   [ Change address ]    |
|                |                                                         |
|                | WHERE CHATS RUN                                         |
|                | [Private only | Private first | Balanced | Cloud first] |
|                |                                                         |
|                | MODEL FOR EACH JOB                                      |
|                | Quick replies      [ Auto                          v ]  |
|                | Everyday chat      [ Auto                          v ]  |
|                | Hard problems      [ Auto                          v ]  |
|                |                                                         |
|                | MODELS ON THIS COMPUTER                                 |
|                | Qwen3 8B   5.2 GB   64%, 28 s left    [Pause] [Cancel]  |
|                | CLOUD ACCOUNTS                                          |
|                | OpenAI      key ends 9c4e   Tested     [Test] [Remove]  |
|                | Anthropic                              [ Add key ]      |
+----------------+---------------------------------------------------------+
```

- Built only from controls that exist: NavigationView, SettingSection, SettingRow, SegmentedControl, Select, Toggle, TextBox, Button, StatusPill, Banner, DownloadProgressRow, ContentDialog, EmptyState.
- Page frame: nothing new. NavigationView already pads the content 24 px and caps it at 920 (ic_navigation_view.dart:80-84). B4 does not change roots of this kind.
- Sidebar: the NavigationView items. Six at M2: General, AI, Appearance, Secret Vault, Connections, Storage. No search box. No Danger item.
- One toolbar row per pane: the pane title and at most one primary button in one row, as the vault pane does today (SettingsVaultAndAccessPanes.cs:54-63). B3 keeps it on one line.
- Lists are SettingSection blocks of SettingRow lines. There is no detail pane: Settings is sidebar plus one form column.
- Panes stay child screens, as C-S1's pane structure says. A, B, E, F and H add their rows through it. No new kit part is needed.
- General: You (name, handle, bio). Assistant (name, language). Updates (version, auto switch, Check, Restart only when one is ready). Shortcuts (three read-only rows).
- AI: as sketched. The Plan block shows only when signed in to IntoChat Cloud. One row says whether the search model for memory is installed (C-A5a).
- Appearance: Light or dark (Match system, Light, Dark), Theme, Reduce motion, Companion switch, mascot grid. A note says warm-ink is always dark (B6).
- Secret Vault: one row per key with account name, 'ends 9c4e', Replace, Remove. Below it, keys other packages ask for, each with Add key. EmptyState when there are none.
- Connections: what C-S4 builds. Real status, Probe, Disconnect. No Connect button.
- Storage: where data is kept (A6), sizes as plain numbers, 'Let the assistant read Downloads' switch, Back up and Restore (A12).
- Key sheet: Account (chosen by the row that opened it) and Key. Save and Cancel. Esc cancels. It is the only place a key is typed.
- Status text shows only when something is not normal: cluster not reachable, key not tested or failed, update waiting, save failed. No 'Optional', 'Ready' or 'Encrypted' badges.
- Cluster words come from F7 and F14 only. Until F14 the card says 'Connected, N models' or 'Not reachable', which is all the desktop knows today (IntoChatClusterDiscovery.cs:9).
- Remove key and Disconnect ask once in a ContentDialog (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30) that names what will stop working.
- How an open pane shows an agent's change, with what exists: screen_act runs the pane's own handler, so the pane redraws itself (ScreenDirectory.cs:139-161).
- For typed tools: the tool writes through the contract, then sends the pane a refresh, as the key sheet does to Settings today (SecureVaultWindowScreen.cs:237-248).
- A change made elsewhere, such as the model picker in Chat, shows when the pane is next selected. Theme changes reach every window through B6's event.
- Window stays an inspector, 940x660, minimum 720x520 (SettingsScreen.cs:165). Goldens for both sizes come from B1 and B2.

## Changes a person will notice

- Open every pane with the saved values, never with built-in defaults.
- When a save fails, say what happened and that nothing changed. Show no success text for a save that worked: the control already shows the new value.
- One place per setting. The assistant's name is edited in General only; today AI edits it and General has a second, unreachable handler (AiProvidersScreen.cs:527-536).
- A key is typed in the key sheet only. 'Add key' on an account row opens the sheet with that account chosen.
- Text fields get the visible Save from C-S2. Drop 'press Enter' from placeholders.
- Cluster trouble is one sentence and one action. Today the row holds two status pills, Test and Refresh (AiProvidersScreen.cs:493-500).
- Remove the Refresh buttons (AiProvidersScreen.cs:426, 500, 637; ConnectionsScreen.cs 'Refresh All'). A pane re-reads when it is selected.
- Download rows show only the provisioner's numbers, with Pause and Cancel. If the provisioner does not answer, show the error.
- Model lists offer only what can answer now, with Auto first.
- Mode and 'Where chats run' are segmented controls. Theme stays a select.
- Remove key and Disconnect ask once and name what will stop working. These are the only confirms in Settings.
- Fix the Files link: 'Manage Custody' asks for pane 'local-access', which is unknown and lands on General (FilesViewBuilder.cs:448). Point it at Storage.
- Calls links that ask for 'voice' land on AI once the Voice pane is folded in. Chat and Memory links to 'connections' work again when C-S4 lands.
- Say 'changed by Assistant' nowhere until the grain records who changed a value. It does not today: not found.
- Keyboard: Tab follows reading order, Esc closes the key sheet (B8), focus is always visible.

**Wording**

- 'AI & Providers' -> 'AI'
- 'API Keys & Vault', 'PIN-Vault' (no PIN exists in code) -> 'Secret Vault'
- 'Appearance & Desktop' -> 'Appearance'; 'Storage & Studios' -> 'Storage'; 'Shortcuts & Alerts' -> 'Shortcuts'
- 'IntoChat Spark / Private Server URL' with placeholder 'http://192.168.50.38:8000/v1' -> 'Cluster address', no example address (AiProvidersScreen.cs:508-510)
- 'Intelligence Mode' -> 'Where chats run'
- 'Local Only / Local First / Balanced / Cloud Frontier' -> 'Private only / Private first / Balanced / Cloud first'
- 'Fast', 'Everyday', 'Deep Reasoning' with '· Active: engine · model' -> 'Quick replies', 'Everyday chat', 'Hard problems' with 'Now: <model name>'
- 'Setup Needed' -> 'Nothing can answer yet. Connect the cluster or add a model.'
- 'Refreshed · No AI engine detected.' -> removed with the Refresh button
- 'Connected' right after a key is saved -> 'Saved, not tested' (until C-S3)
- 'Saved openai key to PIN-Vault.' shown whatever the vault answered -> 'Key saved.' on success; 'Key not saved. Nothing was changed.' on failure
- 'Key: NAME · Revision #2 · Encrypted in PIN-Vault' -> 'ends 9c4e'
- 'Rotate' -> 'Replace'; '+ Add Secret' -> 'Add key'; 'Save to Vault' -> 'Save key'
- 'PIN-Vault requires direct owner presence. Assistant cannot rotate secrets.' -> 'Only you can change a key. Nothing was changed.'
- 'Isolated PIN-Vault Window. Only you see this window. Assistant never sees what you type.' -> 'Only you can see this. The assistant cannot read it.'
- 'Display Language (English — US)' / 'Applies to Chat, Settings, and all built-in software.' -> 'Assistant language' / 'The assistant replies in this language.'
- 'Automatic Updates (v1.2.3)' -> 'Update automatically', with 'Version 1.2.3' as plain text
- 'Check GitHub Releases for signed delta updates.' -> no subtitle; button 'Check for updates' (A13 removes 'signed')
- 'Follow System Light / Dark Mode' -> 'Light or dark' with 'Match system', 'Light', 'Dark'
- 'WarmPaper Editorial Theme' / 'Default low-glare warm surface palette with crisp hairline dividers.' -> 'Theme'
- 'Show Floating 60fps Lottie Companion' -> 'Show companion'; 'Living Mascots (10 FigCraft 60fps Lottie)' -> 'Companion'
- 'Storage & Sovereign Custody' / 'Unified Postgres-wire persistence, RelateDB property graph...' -> 'Storage', with the real engine and folder from A6
- 'Lease Local Downloads Folder' / 'Leased' -> 'Let the assistant read Downloads' / 'Allowed'

## How an agent uses it

**Today**

- One built-in tool, settings_update, can change theme mode, assistant name, language and display name (DigitalBrainToolFunctions.cs:387-423).
- It cannot finish from chat: it stops at an approval request and no code sends the answer back (C-core-loop.md facts 1 and 2; TurnPipeline.cs:295-312).
- Even once approved, the grain parks any change from a caller that is not a person (UserSettings.cs:39-62). Only an example script applies parked changes (examples/scripts/...require-confirmation.cs:38).
- Its assistant name goes to preferences, which no screen reads. Chat and the AI pane read the agent directory (ChatScreen.cs:884-892).
- Outside agents on the MCP endpoint can read and press Settings with screen_read and screen_act, and can call its contracts directly. A test does this today (Stage06 E2E:40-57).
- The built-in Assistant has no screen tools yet. C-A3b and C-A3c add them in M2, with Settings on the default list and a card for every press.
- window_open can open Settings but cannot choose a pane: the signal carries no pane (sdk/IntoChat.Sdk.UI/Signals/WindowSignals.cs:5-8). The pane is set by a client special case.
- The Settings package registers no tool contributor (software/intochat/settings/Software.cs:55-77). There is no tool to read settings or the AI setup.
- An agent cannot list, add, replace or remove a key: the vault policy refuses it (VaultPolicy.cs:57-67; SettingsScreen.cs:363-370). This is right and stays.
- When the tool changes the theme, an open Appearance pane keeps its stale copy: it never reads the grain (AppearanceScreen.cs:13-21).

**Target tools**

- settings_read() -> {kind:'settings.item', displayName, handle, assistantName, language, mode, theme, reduceMotion, companion, version}. Read only. Does not ask.
- settings_update({displayName?, assistantName?, language?, mode?, theme?, reduceMotion?}) -> the same item. Asks first: it replaces a saved value. Verbs: IUserSettings.Patch; name: RenamePrimaryAsync.
- settings_ai_read() -> {kind:'settings.ai', cluster:{state,name,models}, mode, jobs:[{job,model,now,ready}], accounts:[{id,name,connected}]}. Read only. Does not ask.
- settings_ai_update({mode?, job?, model?}) -> the settings.ai item. Asks first: it can send chats off the computer or pick a paid model. Verbs: SetProfileAsync, BindRoleAsync.
- settings_ai_test({target?}) -> {kind:'settings.ai_test', ok, message, model, latencyMs}. Asks first only when the target is a cloud account. Per-account test needs C-S3.
- Person only, no tool and refused by screen_act: cluster address and 'Use this cluster', add, replace or remove a key, restart to update, restore a backup, approval answers.

**Example**

User: "Is my cluster up? If it is, keep everything private and go dark."
settings_ai_read() -> cluster 'Connected', mode 'balanced'
settings_ai_update({mode:'private-only'}) -> chat shows a card; the person presses Allow once; the tool returns the new state
settings_update({mode:'dark'}) -> a second card; Allow once; every open window turns dark (B6)
The open AI pane now shows 'Private only' and Appearance shows 'Dark', without reopening. On Deny nothing changes and the reply says so.

## Speed and load

- Opening AI runs up to six key checks, a router read, an agent read, a hardware probe and a billing call one after another (AiProvidersScreen.cs:1452-1556). Run them side by side; drop the probe.
- The billing call has a 10 s timeout and sits in the open path (Software.cs:73; AiProvidersScreen.cs:1538-1550). Load it after the pane shows, and only when signed in.
- The same full reload runs again after every key save and remove (AiProvidersScreen.cs:1398, 1424). Reload the accounts block only.
- Each render reads process memory and garbage-collector figures (AiProvidersScreen.cs:372-377). Goes away with the hardware meters.
- Opening Storage walks every file under state, models and cas on the screen's own turn (SettingsScreen.cs:275-277, 650-671). Use A6's status record or measure off the turn.
- Every render asks the service container for all contributed settings rows (SettingsScreen.cs:244, 775-787). Ask once when a pane is selected.
- Status messages are saved to storage through Show (for example SettingsScreen.cs:482). Messages are not state: use ShowEphemeral for them.
- AI screen state has 71 stored fields, most of them copies of router data (AiProvidersScreen.cs:21-92). In M2 keep view state only and read the rest on open.
- The cluster card refreshes on F14's timer, which runs only while someone is looking and does not save state. Do not add a second poll.
- Sidebar search makes a server round trip per keystroke (SettingsScreen.cs:297-299). Goes away with the search box.
- Budget to hold in the B2 golden run: each pane renders at 720x520 with no overflow. A view-size or timing budget is not set here; no measurement exists yet.

## Work

**For M1**

1. Do C-S1 as written. On top of it, take three panes out of the sidebar: Connections (message-only until C-S4), People (no invite backend is registered) and Danger (nothing real is left in it).
2. Delete the state-only controls C-S1 does not name: voice sensitivity slider, Launch on startup, Google Drive mount, the latency probe and its fixed '0 MB GPU VRAM' badge, the 'Cloud Realtime' voice option.
3. AI pane: delete invented download progress, the hardware meters, the quota row with its three buttons, Automatic routing and Live thinking switches, the FLUX info row and the made-up model name lists.
4. AI pane: the Ollama address field becomes a read-only status row. The typed address is stored in a variable nothing reads (AiProvidersScreen.cs:1300).
5. General and Appearance read the saved values when they open (IUserSettings.Read, IProfile.Read, ICompanion.Read). Today they show 'Owner' and warm-paper until edited.
6. Fix the profile write: read the profile first, so a handle or bio edit no longer overwrites name, pinned apps and avatar (GeneralSettingsScreen.cs:170, 178).
7. Show failures. General, Appearance, the AI key save and the key sheet report success without checking the result. Say what failed and that nothing changed.
8. After a key is saved the badge says 'Saved, not tested', not 'Connected'. The real test is C-S3 in M2.
9. Storage pane: delete the pgAdmin and SQLite buttons (they only print a line), the Columnar meter and the fixed 16 GB quota. Show A6's real engine and folder. Sizes as plain numbers.
10. Hide 'Export backup' and 'Verify archive' until A12. Today there is no restore and the key file is written next to the data (BackupExportWorker.cs:377-390).
11. Language row: rename to 'Assistant language' and use one list. No interface translation was found, so 'applies to all built-in software' is untrue.
12. Key list: drop 'Revision #N'. The number counts screen events, not vault versions (SettingsScreen.cs:313).
13. Repoint or remove links into removed panes in the same change: Chat and Memory open 'connections', Calls opens 'voice', Files opens 'local-access', which does not exist.
14. Words: apply C-S6 and A13, rename the vault to 'Secret Vault' on every line, and drop box and hardware names from pane text. Sidebar: General, AI, Appearance, Voice, Storage, Secret Vault, Shortcuts.
15. Make manifest and code agree: isolation SandboxScript vs HostTrusted, version 1.0.0 vs bundle 2.4.0, and the '14 sections' text (package.manifest.json:9; Software.cs:47; SettingsScreen.cs:193-197).
16. Rewrite the specs that pin fake behaviour in the same change: AiSettingsAndOnboardingUx.feature scenarios 1 and 2, settings.feature:19-23, and the E2E lines listed under delete_with.

**For M2**

1. AI pane (AiProvidersScreen.cs): order it as the sketch. Cluster card first (F14), then Where chats run, Model for each job, Models on this computer, Cloud accounts, Plan only when signed in.
2. Model lists: Auto first, then only models the router reports as able to answer. Today every catalog model is offered, installed or not (AiProvidersScreen.cs:998-1024).
3. Fold voice into 'Model for each job' (Listening, Speaking), options from the registry. Delete the Voice pane and its hardcoded lists (SettingsWorkspaceAndSystemPanes.cs:11-105).
4. One way to add a key: 'Add key' on an account row opens the key sheet with the account chosen. Remove the five key fields typed in the AI pane. C-S3's test runs after the sheet saves.
5. Key sheet (SecureVaultWindowScreen.cs): one name per account, so a key is stored once, not under a free-text name and again under the provider slot (lines 174, 186-192). Frame and cancel from B8.
6. Key sheet: send the key once, on Save, through C-S2's Save control. Today it travels as a signal field on every keystroke (lines 39-43, 100-101).
7. Connections pane back in the sidebar when C-S4 lands. Secret Vault draws the secret slots other packages ask for; value-less 'Managed' rows are no longer drawn.
8. General (GeneralSettingsScreen.cs): You, Assistant (name moves here from AI, language), Updates, Shortcuts as three read-only rows with B7's labels. The Shortcuts pane goes.
9. Appearance (AppearanceScreen.cs): mode as three segments, Theme select, Reduce motion, companion switch and mascot grid on the same pane. Density only if the owner keeps it (B6).
10. Storage: A6 status, plain sizes measured off the screen's turn, Downloads access switch, and backup with restore and its passphrase row from A12.
11. Sidebar: General, AI, Appearance, Secret Vault, Connections, Storage. Remove the search box. Give every control a stable key such as settings.ai.mode.
12. Person-only mark (C-S1) on the cluster address field, F10's 'Use this cluster', every key control, Restart to update and Restore backup.
13. Add a SettingsToolContributor with the five tools below and register it in Software.cs. Results and errors are JSON strings built with a source-generated context (Native AOT).
14. In the same change delete the Assistant's built-in settings_update and the grain's own parked-change path, so one approval (C-A1, C-A2) decides. See delete_with.
15. After a tool writes, the contributor sends a refresh to the open pane, the way the key sheet already updates Settings (SecureVaultWindowScreen.cs:237-248). Panes also re-read when selected.
16. Specs in Settings/Specs and the C-A0a host: tool changes the grain; open pane shows it; a click is seen by the read tool; the update tools wait for Allow; marked controls refuse screen_act.

**Later**

- People pane returns with a true pairing row when E7 lands (M3). Cloud team invites return only when a real ICloudInvitePort is registered.
- Backup to a paired Spark: workstream H adds its panel through the pane structure (M4).
- Cluster card access line changes from 'LAN only' to 'paired device' with F15 (M3).
- Connect for outside accounts (Google, GitHub, Linear). C-S4 hides Connect in this iteration.
- 'Copy diagnostics' in General and a real 'Delete my data' action. No step in the existing plan owns either.
- 'Allow for this chat' (C-A1a) is never offered for Settings, by that step's own rule.
- Interface translation. Until it exists the language row only sets the assistant's language.
- Merging the six screen grains into one. Only if a measurement after M2 shows pane switching is slow.

## What gets deleted

**Safe to delete in M1**

- RenderApps, RenderArtCraft (SettingsVaultAndAccessPanes.cs:80-143), RenderNotifications (SettingsWorkspaceAndSystemPanes.cs:263-285) and their switch branches. Unreachable; no user outside the package.
- The 19 state-only cases of the flag handler (SettingsScreen.cs:452-476). Keep files.lease-downloads and voice.caramel2-mlx; an E2E test sends the second (Stage07 E2E:51). State field ids stay reserved.
- TriggerDangerActionSignal, Reset Cache and Delete Account (SettingsScreen.cs:109-110, 485-492; SettingsWorkspaceAndSystemPanes.cs:341-350). No user outside the package.
- SetAutoRoute, SetPreferLocalAi, SetLiveThinkingTelemetry and their two switches (AiProvidersScreen.cs:98-99, 131-135, 517-526, 1312-1317, 1353-1365). No user outside the file.
- SelectAiProvider, SearchAiProviders, SetDefaultIntoChatModel and the 'Add BYO key' button (AiProvidersScreen.cs:104-105, 152-156, 219-222, 330-342, 1057-1063, 1629). No user outside the file.
- Engine Backing control and handler (AiProvidersScreen.cs:170-171, 192-197, 276-314, 501-505). Already in C-S6. No user outside the file.
- The FLUX info row and the made-up model names (AiProvidersScreen.cs:397-399, 466-468, 953-961). No user outside the file.
- SetLaunchOnStartupSignal and its row; SetGeneralAssistantName, ToggleCompanionOrb and SelectCompanionMascotSignal handlers, which have no control (GeneralSettingsScreen.cs:35-36, 47-54, 100-104, 147-163, 182-199).
- SetMinimizeToTraySignal and its row (CompanionSettingsScreen.cs:29-30, 58-62, 106-108). Already in C-S1. No user outside the file.
- The 'Cloud Realtime' voice option (SettingsWorkspaceAndSystemPanes.cs:29). Its id 'cloud-realtime' is not found anywhere else in sdk or software.
- The 'Revision #N' text and counter (SettingsVaultAndAccessPanes.cs:22; SettingsScreen.cs:313). No user outside the package.
- Search covered software, sdk, os, tests, ui and examples for each signal name and type name above.

**Delete only together with its replacement**

- Voice latency probe (SettingsScreen.cs:124-125, 704-726): with AiSettingsAndOnboardingUx.feature:9-12, its steps (AiSettingsAndOnboardingUxSteps.cs:114-136) and Stage06 E2E lines 57 and 63.
- Voice sensitivity slider and SetVoiceVadSensitivitySignal: tests/IntoChat.Tests.Unit/Modules/Chat/ChatWireBindingFacts.cs:56-62 uses it as its sample; give that test another numeric signal.
- Invented download progress (AiProvidersScreen.cs:1136-1137, 1189-1198): with a rewrite of AiSettingsAndOnboardingUx.feature:3-7, which passes only because of it (Steps:50-72).
- Hardware meters (AiProvidersScreen.cs:372-395 and state ids 28-33): with the two meter asserts at AiSettingsAndOnboardingUxSteps.cs:109-110.
- Quota row and buttons (AiProvidersScreen.cs:1565-1633): with the part of tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs that renders it, in the same change as C-S5.
- pgAdmin and SQLite import signals (SettingsScreen.cs:133-137, 590-613): with Stage09 E2E lines 100-101. The Columnar meter and fixed quota: check Stage09 line 67 first.
- Export and Verify buttons hidden at M1: Stage09 E2E lines 71 and 93 press them. BackupExportWorker.cs stays; an architecture test requires the file and A12 rebuilds on it.
- Connections, People and Danger sidebar items: with settings.feature:19-23 and SettingsSteps.cs:135-188, which walk nine sections, and Stage06 E2E:49, 185, which expects 'nav:voice' (M2).
- People pane and invite handlers (SettingsScreen.cs:26-34, 142-161, 789-1088; SettingsWorkspaceAndSystemPanes.cs:107-261): with Specs/TeamInviteFacts.cs, and E's agreement. SDK invite types stay.
- Ollama address field and SetOllamaEndpoint (AiProvidersScreen.cs:116-117, 410-415, 1295-1310): with a way to clear the stored 'ollama' override it also sets (ModelRegistry.cs:849-854).
- The Assistant's settings_update (DigitalBrainToolFunctions.cs:387-423): with the new contributor, CapabilityIndex.cs:32, two V110 facts files and ui/lib/controls/display/ic_turn_activity.dart:166.
- The grain's parked-change path (UserSettings.cs:27-111; IUserSettings.cs:104-126, 138-142): with examples/scripts/assistant-setting-change-require-confirmation.cs, once C-A1 and C-A2 decide approval.
- The five key fields in the AI pane and SaveProviderKey (AiProvidersScreen.cs:448-454, 601-607, 1041-1047, 1367-1399): with 'Add key' opening the sheet, and C-S3 moved to the sheet's save.
- Voice pane and its lists (SettingsWorkspaceAndSystemPanes.cs:11-105): with the voice jobs added to the AI pane, Calls links repointed (CallsScreen.cs:395, 973, 989) and Stage06 E2E updated.
- Search box and SearchSettings (SettingsScreen.cs:94-95, 234-237, 297-299): with settings.feature:23. Two kit tests use the signal name only as sample data; leave them.
- Drawing of value-less contributed rows (SettingsVaultAndAccessPanes.cs:245-253): with D14's list. Keep ISettingsContributor, SettingsSectionId and the 38 contributor classes; tests pin the enum.

## Done when

1. M1: a settings spec selects every sidebar item and gets a distinct pane. The sidebar has no Connections, People or Danger item, and every pane name the mapper accepts leads to a pane that exists.
2. M1: a spec presses every switch, select and segment on every pane and reads the new value back from the contract that owns it (preferences, profile, companion, model registry, lease broker).
3. M1: a spec saves a name, mode and theme, deactivates the screens, opens General and Appearance again and finds the saved values in the view, not 'Owner' or warm-paper.
4. M1: with a provisioner that does not answer, pressing Download shows an error on the row. No row shows Downloading or Ready.
5. M1: with a vault that refuses, saving a key shows 'Key not saved' and the list is unchanged. With one that accepts, the list shows one row ending in the last 4 characters and the view holds no key text.
6. M2, in the C-A0a host: settings_update with mode dark shows a card; after Allow once the grain reads Dark and the open Appearance pane shows Dark selected; after Deny nothing changed.
7. M2, same host: a click on a 'Where chats run' segment is returned by the next settings_ai_read; settings_ai_update waits for Allow; screen_act on the address field or a key control is refused.
8. M2: B2 goldens of all six panes and the key sheet, light and dark, at 940x660 and 720x520, show no overflow, and the copy check (D4, B11) reports no hit in the Settings package.

## Depends on

**Steps of the existing plan**

- A6: real storage engine and folder for the Storage pane; saved grain state so settings survive a restart. Settings data is saved through grain state (A6).
- A12: backup that can be restored, and its passphrase row. Export returns to the screen only with it. A13: remove 'signed' from three update strings.
- B6: the chosen theme reaches every window and the title bar. Without it Appearance stores a value and nothing changes. Owner decision on density.
- B1, B2: fixtures and goldens for the panes, with child views. B3: a row with a text field stays on one line. B7: shortcut labels resolved on the client. B8: key sheet frame, cancel path, name.
- C-S1: reachable panes, dead switches gone, pane structure, person-only mark. C-S2: visible Save on text fields. C-S5: Usage app gone, billing stays here. C-S6: wording.
- C-S3: a real test per cloud account, for the Test button and settings_ai_test. C-S4: Connections bound. C-A5a: the row for the memory search model.
- C-A0a, C-A1, C-A2: the test host, the approval card and the approval flag on contributed tools, for the two update tools. C-A3b, C-A3c: screen read and act on Settings.
- D1: the readiness property. D2, D2a: onboarding and key sheet unlisted; the Settings row that opened Mesh Devices removed. D4: copy check. D14: one list of dead settings keys.
- F7: truthful cluster states. F10: confirm a found cluster before use. F14: the cluster card. F11a, F12a: names and the busy message the card shows. F16: neutral defaults.
- E7 (M3): real pairing, before a People pane returns.

**Where the existing plan already covers this app, and where this brief differs**

- C-S1 covers reachable panes, about 19 switches, Reset Cache, Delete Account, labels. This brief goes further at M1: three panes leave the sidebar and five more dead controls go.
- C-S1 item 2 shows contributed rows as a label with a badge. This brief disagrees: a row with no control is noise. Draw only rows that do something (secret slots).
- C-S2 and C-S3 keep key fields in the AI pane. This brief keeps them for M1 and moves key entry to the key sheet in M2, so a key is typed in one place. C-S3's test then runs on the sheet's save.
- C-S4 binds Connections in M2. Agreed. Difference: the pane is out of the sidebar in M1, because until then every button in it only prints a line.
- C-S5 and DESIGN.md 6.10 keep billing in Settings. Followed. Added: delete the quota row, whose inputs are never set; then 'Manage spend cap' has nothing to repoint.
- C-S6 cleans Settings, onboarding and chat text. Box and hardware names also come from the assistant package (IntoChatClusterDiscovery.cs:169, 210-271; ModelRegistry.cs:527, 555-574), outside its file list.
- C-A1 proves approval with settings_update, but the grain parks agent changes (UserSettings.cs:39-62). 'Allow once saves the setting' fails unless that path goes. Not named in C-A1.
- A12 says the button stays 'Verify Archive' until restore lands. This brief hides Export and Verify at M1 instead: an archive with its key beside it and no restore is not a backup.
- Name: C-S1 says 'Vault', B8 and design/DESIGN.md:55 say 'Secret Vault', the cross-app review says 'Keys'. This brief uses 'Secret Vault'. The owner should pick once.
- B6 makes Appearance real and owns the density decision. F14 owns the cluster card and F7 its words. A6 owns storage status. No re-plan; Settings only places their rows.
- C-D1 chose screen tools as the default way in. This brief adds five typed tools on top, for the core jobs only, as the brief rules allow. They wait for C-A2.
- The cross-app review asked for eight Settings tools, three of them for keys. Cut to five: key actions are person-only (DESIGN.md 6.6) and the vault refuses agent listing.

**Shared work no step covers yet**

- A drawn design frame for the cluster card and for the six-pane Settings. The design file has none, and B9a and B10 only align and export what exists. Needs owner decision 9.
- An owner for the box and hardware names built in the assistant package (see overlaps). Widen C-S6 or F6; today neither file list includes them.
- One store for the assistant's name. Suggested: the agent directory stays the source; the preferences field and the dead memory handler that reads it go (BrainMemory.cs:264-275, in C-A4's list).
- window_open with a pane or item, so the Assistant can open Settings at Secret Vault when asked. The signal has no such field and the pane is picked by a client special case (neuron_window_screen.dart:70-78).
- 'Copy diagnostics' and a documented way to delete local data. No step owns where logs are or how data is removed; A7 gives the folder only.
- A shared helper that makes a screen follow a grain does not exist. Settings does not need one (see layout notes). If another brief gets it added, Settings can use it later.
- A record of who last changed a setting, person or assistant. Not found in the grain. Needed before any 'changed by Assistant' text; not needed for M2.

## Size and risks

Nine screen files and 4,534 lines are touched. M1 is deletion and truth fixes, about M on its own. M2 rebuilds six panes on existing controls, adds one contributor with five tools, and rewrites two feature files and parts of three E2E stage tests (06, 07, 09). No new service and no new kit part. It grows to XL only if the shared steps it names (B6, C-A1, C-A2, C-S3, F14) are counted in.

- Many steps edit the same file. AiProvidersScreen.cs is touched by C-S2, C-S3, C-S5, C-S6, C-A5a, F10, F14 and this brief. One owner per file and a fixed order, or the work collides.
- Stored screen state loses fields. Serializer ids must stay reserved and never be reused (C-S1 item 7), or saved state will not load after an update.
- Two approvals for one change. If the grain's parked-change path stays, the person presses Allow and nothing is saved, with no error.
- Hiding Connections for M1 leaves no place to see connector status until C-S4. The loss is small: the connector packages are off by default after D2.
- E2E stage tests 06, 07 and 09 pin fake behaviour (latency text, pgAdmin buttons, the Voice pane). Rewriting them carelessly drops cover for the real parts they also check.
- No design reference for the cluster card, and the design shows a PIN step that does not exist. Builders will work from this sketch and the goldens become the baseline.
- If F14 or F7 is late, the M2 card can only say Connected or Not reachable. That is true but thin for a shared cluster.
- Shortcut labels are chosen by the server's operating system until B7. With the kernel on another machine a Mac shows Ctrl keys.
- Five more tools compete for the twelve tool slots. C-A3d measures the belt on the cluster's default model; Settings tools should ship after that result.
- The name of the vault pane is undecided between three documents. A late rename touches 32 lines and the goldens.
- Another session is working in this tree. Nothing here was built or run; every claim is from reading code at commit c12f420992.

## What the check changed

- Dropped 'cut to four panes and one screen grain'. The existing plan keeps panes as child screens that A, B, E, F and H add rows to (C-S1, DESIGN.md 6.9). Now: 7 panes at M1, 6 at M2.
- Removed every invented kit part: Page, Sidebar, Toolbar, Section, Form, FieldRow, InlineStatus, VirtualList, ContentState, Follow. None exists in sdk or ui. The layout now uses existing controls only.
- Tools cut from 8 (12 across two briefs) to 5. Cluster connect and all key actions are person-only. Mode and model tools merged into settings_ai_update. No key list: the vault refuses agents.
- settings_update now asks first. The first brief said it should not, citing a shared rule that was not found. C-A1 uses this tool as its approval proof.
- Appearance is no longer called real end to end: the client never applies it (checker right). It depends on B6. The 'Test' button is not a test (checker right); it depends on C-S3.
- Checker wrong on one point: memory does not learn renames today. The handler exists but nothing calls it (BrainMemory.cs:264; no caller found). The first brief's EpisodeCaptured idea is dropped too.
- Billing, invites and connections are not handed to Usage, Mesh and Marketplace. Usage is deleted by C-S5, billing stays here, Connections returns with C-S4, People waits for E7.
- Unsafe deletions withdrawn: the section enum, the contributor interface and its 38 classes stay; BackupExportWorker stays for A12; voice model selects and the Downloads switch are real and stay.
- The three-mode mapping is dropped. The code has four routing modes (ModelTaxonomy.cs:20-26) and nothing said where two of them would go. Four stay, with plainer names.
- The five-word cluster state is dropped. The desktop knows only reachable or not. State words belong to F7 and F14; Settings defines none. The card may show the address, as F14 says.
- Storage wording: no engine is assumed. 'Saved through grain state (A6)'. Backup comes back through A12, which does build restore; the first brief said no one did.
- Done-when lines rewritten so a test can see each one. Removed: line-count target, 'no handler exists', 'never in logs', the multi-window one-second claim, the unstable banned-word scan.
- Name: 'Secret Vault', not 'Keys'. design/DESIGN.md:55 and B8 use it. The cross-app ruling for 'Keys' is recorded as an open owner choice, not applied.
- New facts added: the design file has no cluster frame; Files links to a pane that does not exist; the 'Cloud Realtime' voice id is not found; the key sheet sends the key on every keystroke.
- 'Changed by Assistant' text removed from M2: the grain does not record who changed a value. 'Save on blur' replaced by C-S2's Save control, which the text box can support.
- Size stays L for the package itself. The checker's XL counted shared work that now belongs to named steps of the existing plan.
