# Set up IntoChat (first run) and its Add a key sheet

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Not ready. Setup has five steps and two do nothing: one whose only button sets a flag nobody reads, and one with six app cards that cannot be clicked. The step that matters says 'Private local AI ready' as soon as a download is queued and 'Spark connected' without looking at the answer, and either path marks setup complete before the names are saved. The key sheet is a window drawn inside a window, sends the key to the server on every keystroke, never closes itself, says 'Saved' even when no vault is present, and is named after a PIN that does not exist in code. The parts underneath are real (settings, companion, file scope, encrypted vault, model registry), so the work is deletion plus a rewrite of two screens on controls that already exist.

## What it is for

Takes a new person from first launch to a working chat in three short steps (names, where answers come from, file access), and is the one sheet where a person, never the assistant, types a secret key.

**Closest known product:** macOS Setup Assistant for the first run; the 1Password 'new item' sheet for keys. The difference here: the assistant may learn that a key exists, never what it is.

**The jobs it must do for real:**

1. First run: name yourself and the assistant, pick where answers come from (private cluster, this computer, or a key) with its true state, then start chatting.
2. Choose file access: all files, or only allowed folders. Read from and saved to the host access grain.
3. Add or replace a key in one sheet that only the person can submit. The list of keys itself belongs to Settings, Keys.

**Why these states:** Both screens are sheets of Settings, not apps. Step D2 makes them unlisted but still openable (headless, not Hidden), so the declared stage stays Ready. Setup cannot be Hidden: on a fresh install it is the only way to chat. Preview has nowhere to show, because an unlisted screen has no tile. Ready at M1 is honest only if the M1 work below lands: it removes every false line and leaves the old layout. M2 is the redesign.

## What is real and what is fake today

**Real**

- Path key is in size_note. Bare file names are in software/intochat/settings. Code was read, nothing was run.
- First-run gate: the projection sets onboardingRequired from user settings (software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:63); the client shows setup (ui/lib/shell/intochat_app.dart:117-118).
- Names are saved on Finish through IUserSettings.Patch (OnboardingScreen.cs:634-640).
- Mascot and orb go through ICompanion.Configure (OnboardingScreen.cs:616-626; Internal/Preferences/Companion.cs:45-61). Ten mascot folders exist in ui/assets/lottie/mascots.
- The file access choice reaches the host access grain (OnboardingScreen.cs:251-259; os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs:321-327).
- 'Use a model already on this computer' binds it and selects it for chat (OnboardingScreen.cs:385-387).
- Hardware probe and detected local runtimes come from real contracts (OnboardingScreen.cs:695-696, 720-727).
- A typed cluster address does force a probe (software/intochat/assistant/Internal/ModelRegistry.cs:302). Onboarding then discards the result (OnboardingScreen.cs:455).
- Key save writes the encrypted vault through ISecretVaultPort.Set (SecureVaultWindowScreen.cs:174; os/IntoChat.OS/Custody/Identity/Vault/LocalVaultPort.cs:30-45).
- The vault refuses agents: store, remove and list pass only for kernel, person or owning module (os/IntoChat.OS/Custody/Identity/Vault/VaultPolicy.cs:33-67).
- Key text never enters saved state or the view: it sits in a private field and the box value is always empty (SecureVaultWindowScreen.cs:56-57, 98).
- Screen-capture block is real on macOS and Windows (ui/macos/Runner/AppDelegate.swift:490-492; ui/windows/runner/flutter_window.cpp:402-406).
- Saving a provider key marks that provider as configured in the model registry (SecureVaultWindowScreen.cs:186-195, 250-262).
- A vault change signal exists and is sent on set and remove (sdk/IntoChat.Sdk.Secrets/IVault.cs:21-22; os/IntoChat.OS/Custody/Identity/Vault/VaultNeuron.cs:64, 77).
- Tests exist: eight onboarding facts (OnboardingScreenFacts.cs:23-345) and one vault scenario (settings.feature:25-32). Several pass by finding the fake strings.

**Fake or untrue**

- 'Private local AI ready' shows as soon as the download is queued (OnboardingScreen.cs:316-347; software/intochat/assistant/Internal/Provisioning/ModelTransfer.cs:73-93, 331-339).
- 'IntoChat Spark connected' shows without reading the probe result (OnboardingScreen.cs:455, 478-485).
- Orbital ring: four of five nodes and every label are fixed text, such as 'PRIMARY LLM · READY' and 'Kokoro 82M' (OnboardingViewBuilder.cs:262-266). Only node 1's model name reads state.
- Step 4's only button sets AgreementsRejected, which nothing reads (OnboardingScreen.cs:38, 247).
- Step 5 shows six app cards with no action (OnboardingViewBuilder.cs:406-414, 454-465).
- Setup is marked complete by four handlers on step 2 (OnboardingScreen.cs:320, 390, 458, 515). 'Continue to Chat' then leaves setup without saving the names (OnboardingViewBuilder.cs:281-289).
- SelectedFolders is never filled, so the folders row always says 'Downloads' (OnboardingViewBuilder.cs:298-300; OnboardingScreen.cs:40).
- File access shows 'Full' as selected without reading the real scope. Onboarding never calls GetScopeAsync (OnboardingScreen.cs:39; sdk/IntoChat.Sdk.Storage/Confinement/ILocalFolderLeaseBroker.cs:11).
- With no vault port the sheet still says 'Saved ... to PIN-Vault' (SecureVaultWindowScreen.cs:172, 212-221).
- 'PIN-Vault': no PIN set, check or unlock found in code. A PinInput control is shipped (sdk/IntoChat.Sdk.UI/Controls/Inputs.cs:334) but no screen uses it.
- The 'Capture Guard' badge draws on every OS (ui/lib/controls/overlays/ic_modal_overlay.dart:67-72). Web returns false (ui/lib/runtime/window/desktop_window_service.dart:237-238). Linux handler: not found.
- Settings keeps its own copy of the key list with a Revision number it counts itself (SettingsScreen.cs:40, 302-318; Contracts/ISettingsScreens.cs:31-36).
- 'Rotate' prepares the sheet and prints 'Ready to rotate' but never opens it (Internal/Panes/SettingsVaultAndAccessPanes.cs:27-32; SettingsScreen.cs:339-355).
- 'Zero telemetry' (OnboardingViewBuilder.cs:395, 427) sits beside counters that are exported when an OTLP endpoint is set (OnboardingScreen.cs:337-338; os/IntoChat.OS/Boot/RuntimeHostDefaults.cs:37-40).
- Step 5 says 'Local SQLite' (OnboardingViewBuilder.cs:427); Settings says 'Postgres-wire persistence' (Internal/Panes/SettingsVaultAndAccessPanes.cs:152). Storage is decided by A6; neither line should name an engine.

## Design frame against the real screen

- How read. Design: the committed file design/IntoChat.figcraft, document.json read in memory (pages 33614, 27506, 4110). It may be older than the live file. Real: from code only; the live tools answered 401.
- Steps: the frame has four ('Step 1 of 4') and no file-access frame. Code has five and sends 'Step n of 5' (OnboardingViewBuilder.cs:56, 59).
- Step 2: the frame is titled "Ino's intelligence" with a three-way segment (Local Ready, BYO CLI / Cloud, Download SOTA) and no address box. Code has a dropdown, two buttons and an address box (:145-170, :233).
- Custody step: the frame is one card with four check lines. Code is three rows with three badges (OnboardingViewBuilder.cs:378-398).
- App step: the frame shows six cards, each tagged 'Pre-installed' (for example 'GridCraft & Office'). Code shows other names and no tags (OnboardingViewBuilder.cs:409-414).
- Sizes: frame 1060 x 680, top bar 56, footer 64. Code asks for a 1040 x 720 window (OnboardingScreen.cs:114); the client draws bars of 60 and 68 (ui/lib/controls/layout/ic_step_flow.dart:51, 126).
- Key window: both frames show PIN boxes with 'Unlock Vault' or 'Unlock & Seal Key' (frames 27711, 28976). Code is a name and value form with 'Save to Vault' (SecureVaultWindowScreen.cs:87-105). No frame has it.
- Key list: the frame says 'Vault & Secrets' with 'Sealed', 'Rotate', '+ Seal Key'. Code says 'API Keys & Vault' with 'Rotate', 'Remove', '+ Add Secret' (Internal/Panes/SettingsVaultAndAccessPanes.cs:26-58).
- Frame and code make the same false claims (zero telemetry, pre-installed, PIN). The frame is not a target to match; the M2 target below follows the truth rules.

## Target screen at M2

```text
SETUP, step 2 of 3. StepFlow frame; content column capped (MaxWidth)
+------------------------------------------------------------------------+
| IntoChat                   Step 2 of 3                          [Skip] |
+------------------------------------------------------------------------+
|  Choose where answers come from                                        |
|  You can change this later in Settings.                                |
|  ------------------------------------------------------------------    |
|  Private cluster   "<name>" found at <address>            [Use it]     |
|  This computer     <model>, <size> to download            [Download]   |
|  Cloud key         No key saved                           [Add a key]  |
|  (!) The cluster did not answer. Nothing was changed.     [Try again]  |
|  Cluster address   [ http://                          ]   [Save]       |
+------------------------------------------------------------------------+
| [Back]                                                      [Continue] |
+------------------------------------------------------------------------+
ADD A KEY. Host sheet frame (B8), 480 x 440: one title, one close button
+------------------------------------------------+
| Add a key                                  [x] |
+------------------------------------------------+
| Used for   [ OpenRouter                   v ]  |
| Key        [ ********************  ]  [Save]   |
| Only you can type here. The assistant never    |
| sees the key.                       [Cancel]   |
+------------------------------------------------+
```

- Frame: the existing StepFlow node (sdk/IntoChat.Sdk.UI/Controls/Layout.cs:213) with three steps, no monogram, no footer slogan. It is a full-window root, so the B4 page cap does not apply to it.
- Step content: a Column with MaxWidth, a Heading, then SettingSection, SettingRow and Button. Step 3 already uses this pattern (OnboardingViewBuilder.cs:304-332).
- Step 1, You: two text boxes (assistant name, your name) and the existing mascot carousel. The caption is the mascot's name only; the per-mascot taglines go (Internal/Panes/MascotCatalog.cs:12-21).
- Step 2, AI: one row per source the router snapshot reports (sdk/IntoChat.Sdk.AI/Registry/IModelRegistry.cs:59-72). State text uses the words of F7 and F14. The chosen row's button reads 'Selected'.
- Found cluster: the F10 line with name and address and one 'Use it' button. The typed address stays below as the fallback, with the visible Save from C-S2.
- This computer: after Download the row becomes a DownloadProgressRow (used at AiProvidersScreen.cs:935). It says ready only when the transfer phase is Ready.
- Errors: one Banner (used at OnboardingViewBuilder.cs:240-249), shown only when something is wrong. Three parts: what happened, what did not change, one action (design/DESIGN.md:56-59).
- Step 3, Files: two rows, 'All my files' and 'Only folders I allow', selected from the real scope. Under the second, the real folder list. No folder picker in setup.
- One primary button per step: Continue. Back and Skip are plain buttons. Skip is in the tab order.
- Key sheet: plain content inside the host sheet frame that B8 (pull request 2) provides. A Select for 'Used for', a secret TextBox for 'Key' with its Save (C-S2), and one Cancel button.
- Replace mode: the same sheet, titled 'Replace {label} key', with 'Used for' locked. Settings prepares and opens it in one command.
- The sheet's help line says only what is true on every OS. Capture protection is shown by the host frame (B8), not by sheet text.
- Sizes and type come from tokens only. No pixel numbers are fixed by this brief.
- Screen state holds view state only: step, draft names, open error. Everything else is read from its grain when the step opens.

## Changes a person will notice

- Cut five steps to three. Finish and Skip are the only ways to complete.
- Step 2 has four competing actions at once: a primary, a secondary, a soft button and an address box (OnboardingViewBuilder.cs:145-170, 193-197). Keep one primary per step.
- The key sheet is a modal inside a sheet: two scrims, two titles, two close buttons (ui/lib/shell/surface_host.dart:231-299; ui/lib/controls/overlays/ic_modal_overlay.dart:37-81). B8 removes the inner one.
- The inner content asks for 520 wide inside a 480 sheet (SecureVaultWindowScreen.cs:77; ui/lib/runtime/window/window_spec.dart:26-33).
- Save and Cancel must close the sheet. Neither does today (SecureVaultWindowScreen.cs:104-105, 212-235).
- The sheet reopens with the last name and status, because its state is saved (SecureVaultWindowScreen.cs:52) and drawn again on activation (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:280-285). Clear it on open.
- 'Configure' on a key slot opens the sheet without choosing that slot (Internal/Panes/SettingsVaultAndAccessPanes.cs:235-241).
- Errors paste raw exception text into the banner (OnboardingScreen.cs:741-747). Use the three-part rule.
- 'Your name' is prefilled 'Owner' and saved as the display name if untouched (OnboardingScreen.cs:34, 563). Offer the computer's name, as E2 does, or leave it empty.
- Skip is removed from the tab order today (OnboardingViewBuilder.cs:62). Put it back. Enter continues; Escape cancels the sheet (B8).
- A failed file-scope save is only logged and the screen shows the new choice as selected (OnboardingScreen.cs:259-263). Show the failure.
- The client builds the window title 'IntoChat PIN-Vault' (ui/lib/shell/intochat_app.dart:331-333). B8 renames it.
- After Skip with no source, chat must say plainly that no AI is set up and offer one action. That sentence belongs to Chat (C-A7a), not to this brief.

**Wording**

- 'Choose your living companion and give them a name.' -> 'Name your assistant'
- 'Companion Name' / 'Your Name' -> 'Assistant name' / 'Your name'
- "{name}'s capabilities" + 'Choose your primary brain below.' -> 'Choose where answers come from'
- 'Start Private Local AI' -> 'Download', on the 'This computer' row
- 'Connect Cloud / BYOK' -> 'Add a key'
- 'Connect IntoChat Spark / Private Server (Optional)' with hint 'http://192.168.50.38:8000/v1' -> 'Cluster address' with a neutral example (C-S6)
- 'Private local AI ready (id).' right after queueing -> 'Download started', then real progress; 'Ready' only when it is
- 'IntoChat Spark connected (host:port).' -> 'Connected to {cluster name}' after an answer; otherwise 'The cluster did not answer. The address was saved. Try again.'
- 'Use Existing Local Models (0 MB · Instant)' -> 'Use {model}, already on this computer'
- 'Setup Needed' / 'Setup Failed' / 'Ready' pills -> nothing when normal; one error sentence when it fails
- 'Full Local PC Access (All Drives · Recommended)' -> 'All my files', with a help line that names only what the deny list really blocks (sdk/IntoChat.Sdk.Storage/Confinement/PathConfinement.cs:199-210)
- 'Selected Folders Only' -> 'Only folders I allow'
- 'Cloud Model Privacy Notice: ... 100% on your PC ... IntoChat will notify you' -> 'With a cloud source, what you send in chat leaves this computer.'
- 'Continue →' / '← Back' / 'Start Chatting with {name} →' -> 'Continue' / 'Back' / 'Start chatting'
- 'Could not install local model (id). {exception} Your setup is not complete yet.' -> 'The download did not start. Nothing was changed. Try again.'
- 'Add Secret to PIN-Vault' / 'Rotate Secret · NAME' -> 'Add a key' / 'Replace {label} key'
- 'Secret Name' (hint OPENROUTER_API_KEY) -> 'Used for' picker
- 'Secret Value' / 'Paste API key or token...' -> 'Key' / 'Paste the key'
- 'Save to Vault' -> 'Save'
- 'PIN-Vault requires direct owner presence. Assistant cannot write secrets.' -> 'Only you can save a key. Nothing was saved.'
- 'Saved NAME (••••9c4e) to PIN-Vault.' -> the sheet closes; the Settings row reads '{label} key ending 9c4e'
- 'Cancelled.' (green pill) -> no message; the sheet closes
- Every 'PIN-Vault' -> the one word the owner picks. This brief uses 'Keys' (cross-app ruling); B8 says 'Secret Vault', C-S1 says 'Vault'.

## How an agent uses it

**Today**

- No tool contributor in the settings package: not found. The Assistant has no typed tool for setup or keys.
- The built-in Assistant cannot read or act on app screens today (DESIGN.md section 2). Outside agents on the MCP endpoint can (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:55-77).
- An E2E test reads onboarding through screen_read (tests/IntoChat.Tests.E2E/CleanMachineDay0LifecycleFacts.cs:109-114).
- Outside agents can also call contract methods by name (os/IntoChat.Kernel/Mcp/Tools/NeuronTools.cs:47-59). SetOnboardingCompleted has no person-only mark (sdk/IntoChat.Sdk.Settings/IUserSettings.cs:168).
- The vault refuses agents for store, remove and list (VaultPolicy.cs:33-67). A refused list returns empty, not an error (os/IntoChat.OS/Custody/Identity/Vault/LocalVaultPort.cs:115).
- The save signal accepts the key as an argument (SecureVaultWindowScreen.cs:43, 155). A refused agent call would still leave the key in the tool call.
- File access scope has no person check: the broker re-stamps every caller as a module (os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs:321-326).
- Both bundles list 'operations' (OnboardingScreen.cs:129-135; SecureVaultWindowScreen.cs:63-68). Marketplace uses them to decide what an app accepts (software/intochat/marketplace/Runtime/Workspace/Apps/App.cs:89-121).

**Target tools**

- M2: no typed tool. screen_act never acts on onboarding or the key sheet (never list in C-A3c). For these two screens that rule wins over 'every app through screen tools'.
- M2, generic: screen_read(app:'settings') -> Keys rows with label and last 4 characters, never a value (C-A3b). Works only while Settings is open.
- Later, Settings package: settings_key_list() -> {kind:'settings.key_list', items:[{id,label,tail,updatedAt}]}. Names only. No approval.
- Later: settings_key_request({usedFor, reason}) -> {status:'saved'|'cancelled', tail}. The person types in the sheet. The tool has no value argument.
- Later: settings_key_delete({id}) -> {kind:'settings.deleted', id}. Asks first.
- Person only, never a tool: save or replace a key, finish or skip setup, change file access, set the cluster address.

**Example**

At M2, with no typed tool:
Person: "Use my OpenRouter key for chat."
Assistant\: "I cannot see or type keys. Open Settings, Keys, press Add a key, choose OpenRouter and paste it. Tell me when it is saved."
The person saves the key in the sheet. The sheet closes. Settings tests the key (C-S3).
Assistant calls screen_read(app:'settings') and gets the row "OpenRouter key ending 9c4e", marked connected. No key text is returned.
Assistant\: "Your OpenRouter key is saved and working. Pick an OpenRouter model in the model picker to use it."

## Speed and load

- The key is sent to the server on every keystroke, and each one writes state (SecureVaultWindowScreen.cs:94-101, 141-148). Send it once, on Save.
- The key name also writes state on every keystroke (SecureVaultWindowScreen.cs:87-93, 137-138). A picker removes it.
- Hardware probe and router read run on every activation, and the probe saves state each time (OnboardingScreen.cs:137-141, 685-739; assistant/Internal/Provisioning/ModelTransfer.cs:323-328). Run them when step 2 opens.
- The router read can wait 650 ms for LAN discovery and 3 s for a probe (sdk/IntoChat.Sdk.AI/Registry/SparkClusterStore.cs:176; assistant/Internal/Providers/IntoChatClusterDiscovery.cs:105). Step 1 must not wait on it.
- Each mascot arrow click writes state through Show (OnboardingScreen.cs:175-191). Use ShowEphemeral and save the mascot once, on Finish.
- The client waits a fixed 250 ms after Finish or Skip, then refetches the whole projection (ui/lib/shell/intochat_app.dart:510-521). Use the server event alone.
- No per-screen view-size budget exists in code; the only cap is 2 MiB (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16). Both views are small. No work needed.

## Work

**For M1**

1. Delete step 4 (agreements) and step 5 (app cards): OnboardingViewBuilder.cs:366-465 and the reject signal (OnboardingScreen.cs:86-87, 242-248). Setup becomes three steps; a saved step 4 or 5 loads as 3.
2. Delete the orbital ring (OnboardingViewBuilder.cs:253-267), the three slogan badges (:106-110) and the footer slogan (:60). Fix the spec that asserts the ring labels (OnboardingScreenFacts.cs:71-74).
3. Local model: stop saying 'ready' right after queueing (OnboardingScreen.cs:340-348). Say 'Download started'. Fix the spec that expects 'ready' (OnboardingScreenFacts.cs:176).
4. Cluster address: read the snapshot that is thrown away today (OnboardingScreen.cs:455). Say connected only when it carries a cluster summary, the rule the AI pane already uses (AiProvidersScreen.cs:496-497).
5. Only Finish and Skip complete setup. Remove the calls at OnboardingScreen.cs:320, 390, 458, 515 and the 'Continue to Chat' button (OnboardingViewBuilder.cs:281-289).
6. File step: read the real scope on open (GetScopeAsync), list the real folders (ListRootsAsync), and show an error when saving the scope fails (OnboardingScreen.cs:259-263).
7. Finish shows an error when the names fail to save. Today the failure is caught and only logged (OnboardingScreen.cs:637-645).
8. Key sheet: a missing vault is an error, not 'Saved' (SecureVaultWindowScreen.cs:172, 212-221). 'Cancelled.' is not shown as a green success (:232-233).
9. Key sheet banner: keep only 'The assistant never sees what you type' (SecureVaultWindowScreen.cs:82-86). 'Only you see this window' is not true on Linux or web.
10. Do step C-S6 in the same change: neutral address example, no drive letters, no 'HardDenyList' (OnboardingViewBuilder.cs:169, :312; OnboardingScreen.cs:434).
11. Delete the three signals nobody sends (see delete_now). Keep the serializer ids of removed state fields reserved, as C-S1 item 7 requires.
12. Rewrite both bundle descriptions in plain true words (OnboardingScreen.cs:128; SecureVaultWindowScreen.cs:62). D4 counts them as user-facing. Keep the operations list: Marketplace reads it.
13. Prove with a test that the key value of the save command is absent from the spec host's log output. The key travels in a generic command (SecureVaultWindowScreen.cs:43, 155).
14. Land this before B1 records the onboarding and vault-prompt fixtures, so they are recorded once. D2 sets both bundles headless.

**For M2**

1. Rebuild OnboardingViewBuilder.cs as three steps on existing nodes: StepFlow, Column with MaxWidth, SettingSection and SettingRow, Banner, TextBox, DownloadProgressRow. No new kit node.
2. OnboardingScreen.cs keeps view state only. Read names, mascot, scope, folders and sources from their grains when a step opens. Run the hardware probe when step 2 opens, not on every activation (:137-141).
3. Step 2 rows come from the router snapshot only (ReadRouterAsync). Delete the screen's own model list (OnboardingViewBuilder.cs:11-21). Cluster words come from F7 and F14, the found-cluster line from F10.
4. Local download shows true progress: a grain timer that runs only while the screen has observers reads ListTransfersAsync and calls ShowEphemeral (pattern: ChatScreen.cs:314; Screen.cs:59, :209).
5. After B8 pull request 2: SecureVaultWindowScreen.cs gets a 'Used for' Select with explicit provider ids and a Key box that sends its value once, on Save. Remove LiveChange and the stage and set-name signals.
6. Replace the name-substring provider mapping (SecureVaultWindowScreen.cs:295-304) with the chosen provider id, in one change with its Settings callers (SettingsScreen.cs:359, :399).
7. With the Settings brief: Rotate and Configure prepare the sheet and open it in one command (SettingsVaultAndAccessPanes.cs:27-32, 235-241). Remove the key value from the rotate signal (SettingsScreen.cs:100-101).
8. After a save the sheet asks Settings to re-read the vault list, through the screen-to-screen Dispatch it uses today (SecureVaultWindowScreen.cs:237-248; SettingsScreen.cs:742-755). Drop the Revision counter.
9. A saved key no longer completes setup. The sheet's dispatch to onboarding (SecureVaultWindowScreen.cs:264-276) only refreshes the rows of step 2.
10. Step 1 'Your name' is the display name that E2 asks for once (parts 1 to 3, wanted in M2). Build it once, with E2.
11. One way out of setup: the server's 'onboarding:complete' event (OnboardingScreen.cs:653-669). Delete the Flutter copy that watches signal names and waits 250 ms (ui/lib/shell/intochat_app.dart:510-521).
12. Delete what step 5 and the ring leave unused in sdk and ui: the orbital and docked modes of MascotStage, with their tests (see delete_with). Agree with B.
13. Rewrite the specs: OnboardingScreenFacts.cs and the vault scenario (settings.feature:25-32; SettingsSteps.cs:190-226). Put onboarding scenarios in a feature file whose title matches its content.
14. Update outside tests in the same change: tests/IntoChat.Tests.E2E/CleanMachineDay0LifecycleFacts.cs:113-114, ui/test/surface_host_test.dart:102-124, ui/test/settings_v5_and_vault_prompt_test.dart:70-126.
15. Refresh the onboarding and vault-prompt fixtures (B1) and goldens (B2), one per step, and pass the copy checks (B11, D4).
16. Drop Width 1040 and Height 720 from the onboarding screen attribute (OnboardingScreen.cs:114); the workspace default applies.

**Later**

- Key tools in the Settings package: settings_key_list, settings_key_request, settings_key_delete. They need a vault policy change (VaultPolicy.cs:45-67), steps C-A1 and C-A2, and a wait-for-person card.
- Pair with a code in place of a typed cluster address (F15 and E7, milestone M3).
- PIN unlock, as the design frame shows. No PIN exists in code. The PinInput control is shipped but no screen uses it (sdk/IntoChat.Sdk.UI/Controls/Inputs.cs:334). Build only if the owner asks.
- Screen-capture block on Linux: no handler found under ui/linux.
- Offer the recall model during setup, if the owner picks option (a) of decision C-D7. Step C-A5a adds only the Settings row.
- Add folders inside setup. This needs a folder picker; B13 picks file content, not folders.
- One-time cleanup of provider key slots that the old name matching may have filled on existing installs.
- Restore from a backup (A12) as a first-run choice.

## What gets deleted

**Safe to delete in M1**

- Searched software, sdk, os, tests, ui/lib and ui/test for each name below. Only the declaration, the handler and the serializer entry were found.
- OnboardingSelectMode: signal and handler (OnboardingScreen.cs:77-78, 225-227), serializer entry (Notifications/InfrastructureJsonContext.cs:38), state field IntelligenceMode (OnboardingScreen.cs:35).
- OnboardingToggleCustomizeModels: signal and handler (OnboardingScreen.cs:80-81, 229-231), serializer entry (InfrastructureJsonContext.cs:39), state field CustomizeModelsExpanded (OnboardingScreen.cs:36).
- OnboardingSelectMascot: signal and handler (OnboardingScreen.cs:68-69, 193-209) and serializer entry (InfrastructureJsonContext.cs:35). The arrows send OnboardingStepMascot, which stays.
- The three slogan badges and the footer slogan (OnboardingViewBuilder.cs:60, 106-110). No C# test asserts them; the Dart tests carry their own copy of the footer text as widget test data.

**Delete only together with its replacement**

- Step 4: OnboardingViewBuilder.cs:38, 366-402; OnboardingRejectAgreements (OnboardingScreen.cs:86-87, 242-248); InfrastructureJsonContext.cs:41; AgreementsRejected. With its spec (OnboardingScreenFacts.cs:78-150).
- Step 5: OnboardingViewBuilder.cs:404-465; the orb toggle signal (OnboardingScreen.cs:83-84, 233-240; InfrastructureJsonContext.cs:40); step-5 branches (:162-169, 184-187). With OnboardingScreenFacts.cs:125, 131.
- Orbital ring in C# (OnboardingViewBuilder.cs:253-267). With the spec lines that assert its labels (OnboardingScreenFacts.cs:71-74).
- Orbital mode in sdk and ui (sdk/IntoChat.Sdk.UI/Controls/Display.cs:264; ui/lib/wire/parsers/layout_node_parser.dart:135-136, 391-394). With ui/test/onboarding_stage_render_test.dart:111-142. After the ring goes.
- Docked mode of MascotStage: only step 5 sets it (OnboardingViewBuilder.cs:425). With ui/lib/shell/companion_stage_controller.dart:55-87, intochat_app.dart:147-160 and ui/test/onboarding_stage_render_test.dart:194-234.
- 'Continue to Chat' and the four early completion calls. With the seven spec lines that look for that button (OnboardingScreenFacts.cs:177-344).
- OpenCloudOnboarding (OnboardingScreen.cs:59-60, 489-504) and its 'open-cloud' operation (:133). No button sends it. With the cloud spec (OnboardingScreenFacts.cs:306-345).
- CloudProviderSavedSignal's completion call (OnboardingScreen.cs:506-542). With its sender (SecureVaultWindowScreen.cs:264-276) changed to a refresh, and the same cloud spec.
- SetVaultPromptNameSignal and StageVaultPromptSecretSignal (SecureVaultWindowScreen.cs:36-40, 137-149). With the vault scenario steps that send them (Specs/SettingsSteps.cs:198-199).
- FormatSecretLabel and TryMapProviderId (SecureVaultWindowScreen.cs:286-304). With their Settings callers (SettingsScreen.cs:359, :399), which clear the provider slot on remove.
- The ModalOverlay root and 'Capture Guard' badge of the sheet. With B8 pull request 2 and ui/test/settings_v5_and_vault_prompt_test.dart:126. Data Studio also sets the flag (data-studio/Internal/DataStudioScreen.cs:303).
- Settings' key list copy and Revision (SettingsScreen.cs:40, 302-329; Contracts/ISettingsScreens.cs:31-36). With the Settings brief; the rotate handler calls the sync directly (:377). Reserve state id 2.
- Onboarding's own model list (OnboardingViewBuilder.cs:11-21) and SelectOnboardingModel. With the step 2 rebuild and OnboardingScreenFacts.cs:69, 168.
- Hardware badge text (OnboardingScreen.cs:702; OnboardingViewBuilder.cs:220). With the spec that asserts '16 GB RAM' and the fallback text (OnboardingScreenFacts.cs:292-302).
- Flutter's signal-name check and 250 ms wait (ui/lib/shell/intochat_app.dart:510-521). Only with a Flutter test that the server event alone leaves setup.
- Keep, do not delete: OpenVaultPromptSignal (the host sends 'vault-prompt.open' by name, software/intochat/ui/Internal/Shell/Screens/ScreenViewResolver.cs:87), ActiveSetupPath (Retry reads it), StepFlow.

## Done when

1. Spec: a fresh state walks three steps. After Finish, user settings hold both names and the completed flag, the companion holds the mascot, and the host access scope equals the choice. Before Finish the flag is false.
2. Spec with a fake transfer held in Queued: the view never contains 'ready'. When the fake reaches phase Ready, the row says ready.
3. Spec with a fake registry: an address whose snapshot has no cluster summary shows the 'did not answer' error with one action and no 'connected' text. With a summary it shows the cluster name.
4. Key sheet spec: the vault-prompt fixture has no ModalOverlay root; Save stores the key and emits the close request; the next open shows empty fields and no status; with no vault port the view shows an error.
5. Leak test: save a marker key. The marker is absent from the sheet view, the Settings view, both screens' saved state and the spec host's log output. No signal other than save carries a key value.
6. Spec: with Settings open on Keys, a save in the sheet gives the Settings view a higher generation that contains the new row (label and last four characters), without reopening.
7. Copy check over the onboarding and vault-prompt fixtures finds none of: PIN-Vault, BYOK, Ring-0, HardDenyList, '100%', 'telemetry', '~/.intochat', a drive letter, an IPv4 address.
8. Repo search finds none of: OnboardingSelectMode, OnboardingToggleCustomizeModels, OnboardingSelectMascot, OnboardingRejectAgreements, RenderStep5SuiteAndLaunch, StageVaultPromptSecretSignal, TryMapProviderId.

## Depends on

**Steps of the existing plan**

- A6: names, the completed flag and scope are grain state. Without saved data, setup returns on every launch.
- D1, D1a, D2: both screens unlisted but still openable; the refusal of Hidden screens must let them through.
- B1, B2: fixtures and goldens named onboarding and vault-prompt are on B1's first list.
- B8 pull request 2: one frame for the key sheet, Cancel and Escape close it, input cleared on open and after save, window title renamed.
- B11 and D4: the copy checks that keep the removed words out.
- C-S1: the person-only mark for controls, the rule that a typed secret travels only in the action's value, and the vault label.
- C-S2: the visible Save on the key field and on the cluster address field.
- C-S3: a saved key is tested before Settings says connected. The sheet relies on that result.
- C-S6: neutral address example, text that fits the operating system, the five unsupported onboarding claims.
- C-A3b, C-A3c: screen tools never act on onboarding or the key sheet and never return a secret field's value.
- C-A7a: the honest model picker and the 'no AI set up' sentence in chat after Skip.
- F7, F14: the cluster's state words and status in the router snapshot. F10: the found-cluster line shown in onboarding, confirmed before use.
- E2 parts 1 to 3: the display name asked once at first run is step 1's 'Your name'.
- C-V1: its first two lines (first launch and onboarding; add a key and see it tested) are this brief's acceptance pass.

**Where the existing plan already covers this app, and where this brief differs**

- C-S6 already edits five onboarding lines (OnboardingViewBuilder.cs:60, 107, 169, 266, 312). This brief deletes the blocks around :60, :107 and :266 outright. Do both in one change.
- B8 pull request 2 already fixes the sheet's frame, close and clearing. This brief adds the 'Used for' picker, the single send of the key, the missing-vault error and the Replace flow.
- Three names for one thing: C-S1 item 6 says 'Vault', B8 says 'Secret Vault' (as design/DESIGN.md:55), the cross-app ruling says 'Keys'. The owner picks one before C-S1 runs, or it is renamed twice.
- B puts onboarding 'as a flow' out of scope and gives it only a fixture and a golden (B-ui-kit.md:98, :605). The three-step redesign is this brief's own slice, inside C's package.
- F10 shows a found cluster in onboarding with its name and address. The first brief hid the address. This brief follows F10.
- C-A3c bans the Assistant's screen tool from both screens. The brief rule 'every app through screen tools' does not hold here; the existing plan wins.
- D1a keeps 'onboarding:complete' as an id that is not an app. This brief keeps it as the single way out and deletes only the Flutter duplicate.
- Decision C-D7 option (a) offers the recall model at onboarding; C-A5a builds only the Settings row. This brief leaves the offer for later.
- The cross-app ruling gives keys to the Settings package with three tools. The existing plan builds no key tool. This brief agrees with the plan for M2 and lists the tools as later.
- The briefs' cap is 6 typed tools per app; the ruling kept 8 for Settings, 3 of them key tools. The Settings brief must settle the count.

**Shared work no step covers yet**

- File access scope needs a person check. Today the broker re-stamps every caller as a module (os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs:321-326). OS change with E's review. No step covers it.
- SetOnboardingCompleted needs the person-only mark (sdk/IntoChat.Sdk.Settings/IUserSettings.cs:168); the attribute exists (sdk/IntoChat/Contracts/AccessAttributes.cs:17). E reviews how the screen then calls it.
- Outside agents on the kernel MCP endpoint can still type into the key box (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:64-77). C-A3c covers only the Assistant's own tool. Owner: E (DESIGN.md 6.9).
- For the later key tools: let an approved agent list key names and delete (VaultPolicy.cs:45-67), and a card that waits until the person saves or cancels. Neither is in any step.
- StepFlow draws fixed bar heights and padding as literals (ui/lib/controls/layout/ic_step_flow.dart:51-53, 126). B5 covers literal font sizes only. Small, in B's folder.
- What legal text ships once the 'No Terms' step is gone (privacy policy, consent notice). No step owns it.

## Size and risks

L for the app's own slice, assuming the shared steps it names have landed. M1 part is M: deletions and truth fixes in three files plus their specs. M2 part is L: OnboardingViewBuilder.cs (466 lines) rebuilt, OnboardingScreen.cs (761) cut to view state, SecureVaultWindowScreen.cs (305) reshaped, the vault parts of SettingsScreen.cs and SettingsVaultAndAccessPanes.cs, OnboardingScreenFacts.cs (508) and SettingsSteps.cs rewritten, four Flutter tests and one E2E test updated. The checker's XL came from a new UI kit, a new contract and four tools; all three are cut or moved to later. Not counted here: B8, C-S1, C-S2, C-S3, C-S6, F7, F10, F14, E2, and the person-check work in os and sdk. Path key: bare file names are under software/intochat/settings (OnboardingScreen.cs, OnboardingViewBuilder.cs, MascotCatalog.cs, AiProvidersScreen.cs and SettingsVaultAndAccessPanes.cs in Internal/Panes; SecureVaultWindowScreen.cs and SettingsScreen.cs in Internal; OnboardingScreenFacts.cs, SettingsSteps.cs and settings.feature in Specs; InfrastructureJsonContext.cs in Notifications). ChatScreen.cs is software/intochat/chat/Internal/ChatScreen.cs; Screen.cs is sdk/IntoChat.Sdk.UI/Screens/Screen.cs; VaultPolicy.cs is os/IntoChat.OS/Custody/Identity/Vault/VaultPolicy.cs. Paths starting with assistant/, data-studio/ or marketplace/ are under software/intochat. All other paths are relative to /Users/jefftilley/Downloads/intocaht-vlad/intochat. Plan files are in docs/plans/production-readiness-and-sharing.

- Open owner question: are cloud keys on the GoLive path? His words name the local cluster. A memory card of 2026-12-20 says the first release runs on vendor subscriptions, OpenRouter included. Step 2's rows depend on it.
- A memory card of 2026-12-19 says the UI name 'Ino' becomes a plain 'assistant' label. Step 1 still lets a person name a companion and pick one of ten mascots. The owner should confirm step 1 keeps that.
- Nothing was run. Live screens and the live design file could not be read (401). Layout claims come from code and from the committed design file, which may be stale.
- The key travels through the generic command channel. Whether command values reach logs or traces was not verified; the M1 leak test must prove it.
- The name-matching bug may already have copied unrelated secrets into provider key slots on existing installs (SecureVaultWindowScreen.cs:186-192).
- Old saved state: onboarding at step 4 or 5, removed fields, the sheet's saved name and status, and Settings' key copy at state id 2 must all load cleanly. Reserve ids; never reuse them.
- Default file access is 'all files' (OnboardingScreen.cs:39; sdk/IntoChat.Sdk.Storage/Confinement/ILocalFolderLeaseBroker.cs:11-12). This brief keeps it and shows it honestly. The owner may prefer chosen folders.
- The 'reject all agreements' step is a deliberate brand moment in the design. It is cut because it does nothing. The launch checklist may still need real legal text.
- package.manifest.json:9 says isolation 'SandboxScript'; Software.cs:47 says HostTrusted. One is wrong, in the package that handles keys.
- Finding the cluster at step 2 may trigger the macOS Local Network prompt. F7 records whether it does; setup should explain the prompt before it appears.
- Order: if B1 records the two fixtures before the M1 deletions land, every fixture and golden is recorded twice.
- AiProvidersScreen.cs and SettingsScreen.cs are edited by C, F and this brief. One owner per file per change, as C's pane structure requires.

## What the check changed

- Removed invented kit parts. Page, Toolbar, Form, FieldRow, InlineStatus, ContentState and a Follow helper are not in code (sdk/IntoChat.Sdk.UI/Node.cs:60-105). The target now uses only existing nodes.
- Withdrew 'every backend exists, nothing large to build'. The vault denies agents list and delete, the router snapshot has no cluster state field, and file scope has no person check.
- Cut the new ISecrets contract and all four tools from GoLive. Renamed the key tools per the cross-app ruling, moved them to later under Settings, and dropped settings_setup_read.
- Agent path corrected: step C-A3c bans the Assistant's screen tool from both screens. The first brief treated bundle 'operations' as things an agent may pick.
- Kept OpenVaultPromptSignal. The host sends 'vault-prompt.open' by name; without a handler the request throws (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:318-319).
- Deletions split by evidence. Only three dead signals and the slogans are delete_now. ActiveSetupPath, StepFlow, the docked mascot mode and the label helpers have live users or tests.
- Kept a typed cluster address as the fallback and made it honest. Cluster words and the found-cluster line come from F7, F10 and F14, not from this screen.
- Resolved the save contradiction: the key is sent once, as the value of the save command. The per-keystroke stage signal goes.
- Live update named without a new helper: the sheet dispatches to the open Settings screen, as it does today; download progress uses a grain timer with ShowEphemeral.
- done_when rewritten: no wall-clock limits, named leak surfaces, a fixed word list, exact names to search for.
- Small facts fixed: mascot arrows exist only on step 1; orbital node 1 reads state; dead serializer entries are lines 35, 38, 39; no 256 KB budget exists. Every checker claim I opened held in code.
- Size restated as L for the own slice only, with the shared steps listed by id. States given per milestone: Ready and unlisted at M1 after truth fixes, Ready at M2 after the redesign.
