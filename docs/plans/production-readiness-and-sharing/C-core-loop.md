# Workstream C: Daily loop. Chat, Settings and the Assistant made true

- **Status:** Draft, part of [DESIGN.md](DESIGN.md). Nothing in this file is built.
- **Master design:** [DESIGN.md](DESIGN.md). Its section 6 overrides this file wherever they differ.
- **Milestones (DESIGN.md section 8):** wave 1 is in **M1 Honest preview**. Wave 2 is in **M2 Daily loop and LAN cluster**. Wave 3 and C-V1 are in **M4 Sharing and release**. Wave 3 is item 6 in the cut order of section 9. C-V1 is complete in M4 and also runs a pass at the acceptance of M1 and of M2.

How this file was produced: the workstream design and a reviewer's attack on it were merged, then checked against DESIGN.md section 6. The seams named in the "Reuse" lines below were re-opened in the code at commit `c12f420992`. DESIGN.md was first written at `05e5e1ffa6`, one commit earlier; the later commit changes Data Studio and two database packages only. Some line ranges in the "Files" lines are carried from the workstream design and its review, which read them one commit earlier; every file named there was checked to exist. Facts about the agent framework's approval types and about vendor command-line tools were **looked up in public documentation** by the designer and the reviewer; each such fact is marked. A reconciliation pass then brought this file in line with the rewritten DESIGN.md (sections 6, 8 and 10). A second pass applied the second set of rulings, R17 to R48, which settled the mismatches between files that a recheck had found. The changes of both passes are listed in the last section. **Nothing was built or run.** Where this file says what happens, it means what the code shows.

---

## Goal

Make the daily loop true from end to end.

A person opens Chat, picks a model, attaches a file, dictates, and gets an answer. The answer can use tools, and the approve or deny step does something. The next conversation finds what was said. Settings shows only controls that do something. The Assistant's four agreed abilities (vendor subscriptions, background tasks, memory, skills) either do what they show or are clearly absent.

This workstream builds no new product. It wires what exists, removes what is fake, and fixes each shared cause once.

## What is true today

Each line was read from code. Lines marked *(docs)* come from public documentation.

| # | Fact | Evidence |
| :-- | :--- | :--- |
| 1 | A tool approval request is sent to the chat as a stream event. No code sends an answer back to the agent. The chat card's answer only saves the card state and publishes a signal. | `software/intochat/assistant/Internal/TurnPipeline.cs:295-312`; `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs:9-66` |
| 2 | Four built-in tools are wrapped to need approval, so from chat they cannot finish: steer a background task, request folder access, control a model transfer, update a setting. | `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs:132`, `:178`, `:213`, `:422` |
| 3 | The saved agent session is thrown away on every turn after the first. The history fingerprint is computed before the current prompt and stored before the run, never after. Turn 1 stores "empty"; turn 2 computes a hash of turn 1, so they never match. Pending approvals, standing approvals and discovered tools all live in that session. | `software/intochat/assistant/Internal/TurnPipeline.cs:220-229`, `:514-519`, `:534-570`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:317-333` |
| 4 | The card answer has no caller check in a private thread. The check returns at once unless the thread is shared across brains. | `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs:16`; `software/intochat/chat/Internal/Conversation.cs:870-878` |
| 5 | Acting on a screen refuses three things only: a stale view, a disabled control, and a node that belongs to the confirmation inbox. An approval card in chat is none of these. | `software/intochat/ui/Internal/Shell/Screens/ScreenDirectory.cs:120-160`; `software/intochat/chat/Internal/ChatScreen.cs:1422-1436` |
| 6 | The chat screen is not marked as an owner surface. Settings, Files, Memory, Calculator and the screen directory are. A call that passes through the chat screen is therefore marked as delegated when it reaches the next neuron. | `software/intochat/chat/Internal/ChatScreen.cs:121-123`; `software/intochat/settings/Internal/SettingsScreen.cs:164`; `sdk/IntoChat.Sdk.Identity/Access/Agency.cs:36-41`; `sdk/IntoChat.Sdk.Identity/Access/Caller.cs:73` |
| 7 | Chat, calls and notes build an "episode" signal. The memory handler for it has no subscription, no contract method and no caller. Nothing is stored. | `software/intochat/chat/Internal/Conversation.cs:563-587`; `software/intochat/calls/Internal/CallsScreen.cs:797`; `software/intochat/notes/Internal/NotesRecorder.cs:123`; `software/intochat/memory/Internal/BrainMemory.cs:290-301` |
| 8 | Recall without vectors matches only when the whole question is a substring of a record's title or summary. | `software/intochat/memory/Internal/BrainMemory.cs:109-125` |
| 9 | The fallback vector uses a string hash that .NET changes on every process start. The vector index is one object for the whole process, and every brain's private scope uses the same key, `owner`. | `software/intochat/memory/Internal/PgVectorHybridStore.cs:150`; `software/intochat/memory/MemorySoftware.cs:53-57`; `software/intochat/memory/Internal/BrainMemory.cs:349-350` |
| 10 | A default embedding model is declared: a model card, and a manifest with two files of about 311 MB and 17 MB. The in-process provider returns a zero vector when the file is missing. It looks in `<home>/models/perception`. The downloader writes to `<home>/models/cache/<model id>`. No code was found that joins the two. The provider opens the file only in its constructor. | `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs:28`; `sdk/IntoChat.Sdk.AI/Manifests/OfficialModelCatalog.cs:102-123`; `software/intochat/perception/Internal/ArcticEmbedOnnxProvider.cs:28-47`, `:114-118`; `software/intochat/perception/Internal/OnnxCpuSessionFactory.cs:28-46`; `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs:70-80` |
| 11 | When the perception package is loaded, memory gets a non-null embedder and uses it. With the model file missing that gives a zero vector for every record, not the hash fallback. | `software/intochat/memory/Internal/BrainMemory.cs:352-361`; `software/intochat/perception/PerceptionSoftware.cs:60-61` |
| 12 | The tool search tool is attached only after another tool already matched. A prompt that matches nothing gets no tools and no way to find one. The limit is 12. | `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:42`, `:192-196` |
| 13 | The approval flag on contributed tools is named on 27 lines in 11 contributor files, is true on one (`gmail_send_draft`), and no code reads it. | `sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8`; `software/google/gmail/Internal/GmailContributors.cs:40`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:249-255` |
| 14 | The generic contract dispatcher calls the unrestricted surface. It blocks authority contracts only. The per-caller restriction exists and is not used on this path. | `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurfaceContractDispatcher.cs:9-38`; `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurface.cs:74-89` |
| 15 | Settings names ten sections. The pane switch still has branches for four more that can never be reached, because the normaliser folds them into others. About 19 toggles only change screen state. Two toggles reach a backend: the Downloads folder lease and the voice model switch. | `software/intochat/settings/Internal/SettingsScreen.cs:177-189`, `:243-261`, `:423-480`, `:1090-1102` |
| 16 | The Connections pane resolves its contract by the neuron type `connections.requests`. The contract's type is `integrations.accounts`. The error is swallowed. Connect, Probe, Sync and Disconnect only write a status line. | `software/intochat/settings/Internal/Panes/ConnectionsScreen.cs:196-197`, `:221-227`; `sdk/IntoChat.Sdk.Connectors/Connections/IConnectionRequests.cs:6-9` |
| 17 | The Usage app repeats the billing panel from Settings. Its local meter reads a contract that nothing implements. It is reached from two buttons only. | `software/intochat/ui/Runtime/Shell/Usage/UsageApp.cs:143`; `software/intochat/ui/Contracts/ICompute.cs:8`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:1630`; `software/intochat/chat/Internal/ChatScreen.cs:1553-1558` |
| 18 | The model picker's "Manage AI Providers" action is a command aimed at `app.settings`. The quota buttons in the same file use the open-settings intent. | `software/intochat/chat/Internal/ChatScreen.cs:1491`, `:1544` |
| 19 | The composer's attach button dispatches its command with no value. The handler then shows "Ready to attach files". | `ui/lib/runtime/host/control_view_host.dart:336-338`; `software/intochat/chat/Internal/ChatScreen.cs:1637-1647` |
| 20 | The pipeline reads attachment paths straight from disk, in a static method with no custody check. The default access scope lets every path through in any case. | `software/intochat/assistant/Internal/TurnPipeline.cs:654-715`; `os/IntoChat.OS/Provisioning/Execution/HostAccessNeuron.cs:28`, `:152-155` |
| 21 | Dictation sends the transcript straight to the send signal. | `ui/lib/runtime/media/call_media_controller.dart:475-480` |
| 22 | Steering a background task changes only the index. The worker reads the run, checks only for finished phases, and writes its own copy back. The request that started the run exists only in the in-memory queue item. | `software/intochat/assistant/Internal/Work/Orchestrator.cs:89-118`; `software/intochat/assistant/Internal/Work/OrchestrationExecutionWorker.cs:13`, `:39-90`; `sdk/IntoChat.Sdk.Tools/Work/IOrchestrator.cs:78-89` |
| 23 | Only one subscription bridge has a client (Antigravity). It starts the vendor tool in the kernel's working folder with no restriction on the tool's own abilities, and it drops everything except text. A `codex-cli/...` id falls into the generic slash rule and goes to OpenRouter. Ids starting with `claude` go to the Anthropic key client. Every command-line model card declares the Tools ability. | `software/intochat/assistant/Internal/Providers/AntigravityCliChatClient.cs:37-52`, `:99-119`; `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:419-439`; `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs:72-77`, `:197-202` |
| 24 | No product code calls the function that imports a `SKILL.md`. A tool that creates a specialist with instructions already exists. | `software/intochat/marketplace/Runtime/Workspace/Agents/AppAuthoringService.cs:46`; `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs:464` |
| 25 | A second approval mechanism is registered and has no caller outside a spec. A third, the confirmation inbox, is in use. | `software/intochat/assistant/AssistantSoftware.cs:216-219`; `software/intochat/assistant/Specs/AssistantWorld.cs:115-116`; `software/intochat/assistant/Internal/Approvals/ToolApprovals.cs:12-21` |
| 26 | A package's own spec host loads that one package with fakes. Packages may not reference each other's implementations. | `software/intochat/chat/Specs/ChatWorld.cs:62-69`; `tests/IntoChat.Architecture.Tests.Unit/ContractBoundaryFacts.cs:42-59` |
| 27 | *(docs)* The agent framework keeps pending approval requests and standing approvals only in the session. An answer with no matching request is dropped. A request left unanswered at the next run is rejected automatically. After the automatic-approval cap, more than one request may be shown, including for tools that need none. | Package documentation of the agent framework, version 1.29.0, as read by the designer and the reviewer. Not run. |
| 28 | When loopback agents are trusted and the posture is Open, any process that connects on the loopback address is given a person's caller. The MCP endpoint accepts that proof as a presence session. A separate proof checks the kernel's presence token. | `os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:35-48`, `:51-73`; `os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs:40-49` |

## Approach

Three shared causes explain most of the defects. Each is fixed once.

1. **A signal does not reach another neuron.** A neuron's emit goes to its own link table, which is empty everywhere, and to a stream nobody reads (`framework/src/DigitalBrain.Runtime.Orleans/Neuron.cs:111-153`). That is why episodes never reach memory. The fix does not touch the frozen framework: the sender makes a direct typed contract call, which is how the app-to-app paths in the code are already written.
2. **The approval loop is open, and the session that should hold it does not survive a turn.** The session is fixed first (C-A0). The loop is closed next (C-A1). Tools that act come after.
3. **Settings renders controls that only change screen state.** They are deleted. The few whose handlers reach a backend in code are bound.

How the Assistant reaches apps. The recommendation is three fixed tools inside the existing limit of twelve: search, read a screen, act on a screen. The Assistant can then do what a person can see and press, with an approval card for every action. Tool contributors stay for typed, high-value actions. A free-form "call any neuron" tool is not given to the Assistant. This matches DESIGN.md section 11. The read and act tools are gated on decision C-D1, which is part of decision 7 in DESIGN.md section 10.

What only a person may do (DESIGN.md 6.6). "The owner in person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's operating-system user. A process that only connects on the loopback address is an agent. That includes an agent on the MCP endpoint and the built-in Assistant. Workstream E builds the one check for this (step E4b). This workstream calls that check and builds none of its own. An approval answer is refused unless the owner is present in person, and so is an answer to the secret prompt (C-S1a). The screen tool never acts on an approval card, a secret field or the secret prompt, or a control that opens a pairing window or confirms a pairing, changes or revokes a peer's scopes, consents to a bundle import, exports an archive that includes vault secrets, chooses where backups go, deletes a backup held on another machine, or publishes to a shelf. With starting a restore, that is the whole list of DESIGN.md 6.6. Starting a restore has no control in the app: it is an offline command run with the kernel stopped (workstream A, step A12). "Back up now", listing and checking backups and the daily backup switch are ordinary actions.

Three mechanisms are in play, and only the first is the check. (1) The presence check of step E4b, called in the handler that does the thing, is the person-only check. (2) The existing person-only attribute on contract methods admits a process on the loopback address today; E4b changes it so that it requires the presence token. (3) The person-only mark of C-S1 and the never list of C-A3c keep the Assistant's screen tool away from a control. They are put on the same controls and are never the check.

Where proofs live. A scenario inside one package stays in that package's `Specs/` folder. A scenario that crosses packages goes to the integration host (C-A0a), which loads chat, assistant, memory, ui and settings together with the real access filter.

Every step starts with a failing scenario that shows the defect, because nothing here was run.

**Waves**

| Wave | Milestone | Steps |
| :--- | :--- | :--- |
| 1 | M1 | C-C1, C-C3, C-C5, C-S1, C-S2, C-S5, C-S6, C-A7a, then the first pass of C-V1 |
| 2 | M2 | C-A0, C-A0a, C-A1, C-A2, C-A3a, C-A3b, C-A3c, C-A3d, C-A4, C-A5, C-A5a, C-A9, C-S3, C-S4, C-S1a, C-C2, C-C4, then the second pass of C-V1 |
| 3 | M4; cut item 6 in section 9 | C-A6, C-A7b, C-A7c, C-A8, C-A1a, then the last pass of C-V1 |

Three lanes can run side by side: chat with its Flutter changes, settings, assistant with memory. Inside wave 2 the memory steps (C-A4, C-A5, C-A5a) do not wait for the approval steps, and they should start first, because D9, A8 and G2a edit the same memory file after them, in that order (DESIGN.md 6.9). C-A1 and C-S1a need workstream E's step E4b, which is in the same milestone; C-A0 and C-A0a are built while E4b is.

No step changes `framework/src`, adds a legacy configuration key, adds a Flutter feature screen, or changes a wire type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors`.

What this gives the knowledge workstream: episodes that are really stored, each with a content-addressed reference to the transcript. The approve or deny outcome of a tool call is kept in the chat transcript only; this workstream does not store it anywhere else.

## In scope / Not in scope

**In scope**

- Chat screen defects: Manage AI Providers, attach, dictation review, following new messages, confirming a thread delete.
- Model picker honesty: no entry without a client; text-only models labelled.
- Settings: every pane reachable, state-only toggles deleted, a visible Save on text fields, a real key test, Connections bound or hidden, billing in one place, Engine Backing removed, a neutral address placeholder, onboarding text that fits the operating system.
- The pane structure through which workstreams A, B, D, E, F and H add rows to Settings, and the Storage pane, where A and H make their own row edits and this lane reviews them.
- Tool approval: session reuse, the approve and deny loop, the owner-present rule, the approval flag honoured.
- The secret prompt: its handlers make the person-only check (C-S1a).
- A chat longer than the model's context size: trimmed, or the person is told (C-A9).
- The tool belt: search always available, then screen read and screen act inside the limit of twelve.
- Memory: episodes stored by a direct call, a "remember that" tool, a cap, forgetting a thread, recall that survives a restart, the index keyed by brain.
- The default embedding model and a stable fallback when it is absent (DESIGN.md 6.9).
- Background tasks: pause, cancel and resume that stop and restart the worker.
- Vendor subscriptions: routing fix and honest picker now; one bridge per vendor later.
- Deleting superseded code in the same change: the raw neuron tool functions, the unused approval gate, the dead memory handlers, the Usage app and its meter, the fake settings panes.

**Not in scope**

- Any change to `framework/src`.
- Routing by synapses, plasticity, the decision gate, knowledge packs (workstream G).
- Skill import. Workstream G owns the one import pipeline (DESIGN.md 6.9). C does not build a second one.
- C# script skills. No class implements the skill interface and the shipped scripts name types that do not exist. That is a rebuild, and DESIGN.md 6.7 keeps bundles to text in this iteration.
- The Memory screen. Workstream D binds it (step D9). G adds the draft action afterwards.
- The native "pick file" control and the upload of the chosen file to the kernel. Workstream B builds both (step B13). C stores the content and hands it to the turn.
- Attaching from a desktop app whose kernel runs on another machine. DESIGN.md section 3 lists that arrangement as a non-goal, and no step here proves it.
- Shared rooms and messages between people (DESIGN.md section 3). The shared-thread branch of the card answer (fact 4) is left as it is.
- Tools for subscription models, and a Gemini bridge.
- Applying Appearance settings in Flutter (workstream B).
- Calls: video tiles, Record, Copy Link, the voice tool executor.
- Screen fixes for Tasks, Notes, Calculator and Files (workstream D).
- Real fact extraction for memory, team memory, sync of memory between devices.
- New billing work, cloud subscription flows, a local spend meter. Use of the cluster, counted per device, belongs to workstream F (steps F13 and F14, DESIGN.md 6.10).
- A vault PIN or encryption at rest. The label is corrected (C-S1) and the secret prompt's handlers make the person-only check (C-S1a). Nothing else about the vault changes here.
- A restore screen, or any control in Settings that starts a restore. Restore is an offline command run with the kernel stopped (workstream A, step A12; DESIGN.md 6.12).
- Capping what a tool returns so that it fits a model's context. That is planned with the app product briefs (DESIGN.md section 15). C-A9 trims the chat only.
- Saved data on packaged desktops (workstream A, step A6).
- Cluster discovery and routing of compute. The site addresses in `software/nvidia/spark/NvidiaSparkOptions.cs` belong to workstream F (step F16).
- Kernel HTTP security, the MCP endpoint and the person-only check itself (workstream E, steps E4a and E4b). This workstream calls the check.

## Steps

Count: 31 steps, of which 14 are small, 16 medium and 1 large. Wave 1 holds 8 (7 S, 1 M). Wave 2 holds 17 (5 S, 11 M, 1 L). Wave 3 holds 5 (1 S, 4 M). C-V1 is 1 S. The first reconciliation pass added no step, dropped none and changed no size. The second pass added two steps in wave 2, C-S1a (S) and C-A9 (M), dropped none and changed no other size. Run one after another, the 29 steps that existed before the second pass are about 7 to 9 agent-weeks, which is the reviewer's figure; the two new steps are not in it. That figure is a size for planning, not a promise.

Steps are in build order, wave by wave. "C-A3" in other files means C-A3a to C-A3d. "C-A5" in DESIGN.md 6.9 means C-A5 and C-A5a. "C-A7" means C-A7a to C-A7c.

### Wave 1 (M1)

#### C-C1 Manage AI Providers opens Settings on the AI pane

- **What:** The picker's manage action is a command aimed at `app.settings`. The chat screen treats that as an unknown child. Replace it with a chat signal handled in the chat screen: the handler closes the popover and asks for the Settings window on the `ai` pane. No wire change. The option that added an intent to the picker control is cut.
- **Reuse:** the open-settings intent used by the quota buttons, `software/intochat/chat/Internal/ChatScreen.cs:1544`; the window-open signal as the Files screen emits it, `software/intochat/files/Internal/FilesScreen.cs:629`; the Flutter opener for `settings/<pane>`, `ui/lib/shell/intochat_app.dart:238`.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs:1491` and one new handler beside `:639`.
- **Done when:** a chat spec dispatches the picker's manage action, gets success and not a conflict answer, and observes a settings-open for pane `ai`. By hand: pressing Manage AI Providers opens Settings on AI & Providers.
- **Size:** S
- **Depends on:** none

#### C-C3 Dictation lands in the composer for review

- **What:** Flutter sends the transcript straight to the send signal. Add a chat signal that appends text to the composer draft and raises the draft revision. Make the dictation code dispatch that signal.
- **Reuse:** the composer draft fields already used when a failed message is edited, in `software/intochat/chat/Internal/ChatScreen.cs`; the transcription endpoint stays as it is.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs` (new signal beside `:97`, handler beside `:1650`); `ui/lib/runtime/media/call_media_controller.dart:475-480`.
- **Done when:** a chat spec shows the dictated signal changes the composer value and posts no message. By hand: speak, stop, the text is in the box, nothing is sent until Enter.
- **Size:** S
- **Depends on:** none. The Dart file is in workstream B's folder; tell B.

#### C-C5 Thread delete asks first

- **What:** The trailing delete action deletes at once. Make the first press set a pending-delete id and show the SDK's dialog with Delete and Cancel. Only Delete calls the history contract.
- **Reuse:** `ContentDialog`, `sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30`; the existing handler, `software/intochat/chat/Internal/ChatScreen.cs:558-575`.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs:558-575` and `:1123`.
- **Done when:** a chat spec shows that the delete signal alone leaves the thread in history and shows the dialog; Delete removes it; Cancel keeps it.
- **Size:** S
- **Depends on:** none. C-A4 later makes Delete also forget the thread's episodes.

#### C-S1 Settings: every pane reachable, every toggle real, one pane structure

- **What:**
  1. The sidebar names merged panes, but the normaliser drops the second half of each. Show the companion screen under Appearance. Its mascot and orb controls write the companion contract, and Flutter already reads it. Its "Minimize to Tray" toggle only changes screen state and is deleted with the others.
  2. Show the rows that packages contribute for the Apps and ArtCraft sections inside the Vault and Files panes. Such a row is a label with a badge, not a control.
  3. Delete the three render functions for panes that cannot be reached (apps, ArtCraft, notifications) and every toggle whose handler only changes screen state, about 19. Keep the Downloads folder lease and the voice model switch, whose handlers reach a backend. The rows of the Appearance pane write preferences and are not part of this deletion; which of them stay visible is workstream B's step B6.
  4. Remove Reset Cache and Delete Account, which only print a message.
  5. Rename sidebar labels to what remains. "Shortcuts & Alerts" loses "Alerts" when the notification toggles go.
  6. Correct the package description that says 14 sections. Label the vault "Vault" everywhere in the package: there is no PIN field. The word "PIN-Vault" is on 32 lines today. This step decides the label, and workstream B's step B8 uses the same word in its pull request 2.
  7. Keep the serializer ids of removed state fields reserved and never reuse them.
  8. Write down the pane structure that other workstreams use. A pane holds built-in content, rows contributed for its section, or a child screen. Workstreams A, B, D, E, F and H add rows through it (DESIGN.md 6.9). The small edits workstream B needs in this package are made by B and reviewed by this lane: the Appearance rows in B6, the keyboard pane strings in B7, the vault screen in B8. C has no step for them. A row whose action is person-only under DESIGN.md 6.6 carries a person-only mark. The list is final: a row that opens a pairing window or confirms a pairing, changes or revokes a peer's scopes, consents to a bundle import, answers the secret prompt, exports an archive that includes vault secrets, chooses where backups go, deletes a backup held on another machine, or publishes to a shelf. No other row carries the mark: "Back up now", listing and checking backups and the daily backup switch are ordinary actions. Starting a restore is person-only too, but no row starts one. Restore is an offline command run with the kernel stopped (step A12), and the backup row only shows the sentence that a restore is a move and not a copy, and the command to run. The mark is a reserved key prefix, so there is no wire change. Step C-A3c reads it. The mark only keeps the screen tool away and is never the check. The handler behind such a row makes the person-only check itself, with the check of step E4b. A secret typed into a row travels in the action's value only and is never kept in screen state; workstreams A and H rely on that for the backup passphrase. The pull request lists every settings key this step deletes. Workstream D's step D14, in M2, compares its own list with that one, so no key is handled twice or missed.
  9. The Storage pane is this workstream's. It is the `files` section, which the sidebar calls "Storage & Studios". This step applies items 3 to 5 there: the pgAdmin row and the SQLite import row go, because their handlers only print a message, and the heading and panel titles are renamed to what remains. A statement in that pane that is on workstream D's list of untrue claims is handled in C-S6. The storage status is not worded here. The pane shows an engine label today that it builds from configuration, with "Local SQLite" as its default. Workstream A supplies the true storage status text through a contract (step A6a) and makes its own row edits: the status, and the backup row of A12. Workstream H adds its backup row (H3). This lane reviews both.
- **Reuse:** the child screen for the companion pane, already in the unreachable branch at `software/intochat/settings/Internal/SettingsScreen.cs:248`, and its handlers, which write the companion contract, at `software/intochat/settings/Internal/Panes/CompanionSettingsScreen.cs:91-115`; `AppendContributors`, `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:214-262`; the contributor contract and section ids, `sdk/IntoChat.Sdk.Settings/ISettingsContributor.cs:7-50`.
- **Files:** `software/intochat/settings/Internal/SettingsScreen.cs:177-198`, `:243-261`, `:423-491`, `:1090-1102`; `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:80-141`, `:196-205`; `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:263-285`, `:342-350`; `software/intochat/settings/Internal/Panes/CompanionSettingsScreen.cs:59-62`, `:106-108`; `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` (labels); for the Storage pane, `software/intochat/settings/Internal/Panes/SettingsVaultAndAccessPanes.cs:145-195`, and the two signals and handlers that only print a message, `software/intochat/settings/Internal/SettingsScreen.cs:133-137`, `:590-613`.
- **Done when:** a settings spec shows that every id the normaliser can return renders a distinct pane. Selecting Appearance shows the mascot control, and changing it changes the companion contract. A test over the rendered tree finds no toggle whose handler only changes screen state; deleting the generic flag cases enforces it. No sidebar label names content that was removed. In the Storage pane no row is left whose handler only prints a message. A short note in the package states the pane structure, the person-only mark and the final list of rows that carry it. The pull request lists every settings key the step deletes.
- **Size:** M
- **Depends on:** decision C-D4 (DESIGN.md section 10, decision 5). Workstream D's step D2, for one file: `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is edited in the order D2, then this step and C-S1a, then B8 pull request 2. The Google Drive flag was checked while writing this file: outside the Settings package the only match for its name is a generated class name at `software/google/drive/Specs/google-drive-storage.feature.cs:20`, not the flag.

#### C-S2 A text field that saves on Enter gets a visible Save

- **What:** The API key, endpoint address, assistant name and MCP address fields save only on Enter. Fix it once in the shared Flutter text box: when a field has a submit command and its text differs from the server value, show a Save control that dispatches the same command. Drop "press Enter" from the placeholders.
- **Reuse:** the dirty-and-save behaviour of the existing inline save control, `ui/lib/controls/inputs/ic_inline_save.dart`, used at `ui/lib/runtime/host/ic_view_host.dart:555`; the submit wiring at `ui/lib/runtime/host/control_view_host.dart:138-149`; design tokens only.
- **Files:** `ui/lib/controls/inputs/ic_text_box.dart`; `ui/lib/runtime/host/control_view_host.dart:120-150`; placeholders at `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:453`, `:618`, `:1046`.
- **Done when:** a Flutter widget test shows that typing into a secret box shows Save, and tapping it dispatches the submit command with the value. By hand: paste a key, press Save, the provider row updates.
- **Size:** S
- **Depends on:** none. The Flutter files are in workstream B's folder; agree the look with B.

#### C-S5 Billing in one place; the Usage app and its meter removed

- **What:** Delete the Usage app, the compute contract, its change signal and the `/compute` route. Point "Manage spend cap" at the billing portal action already in Settings. Remove "Raise cap" from the chat quota banner. Delete or move the tests that name the deleted types, delete the app's spec note, and regenerate the API description in the same change. This is DESIGN.md 6.10. Use of the cluster is counted per device by workstream F (step F13) and shown in F's cluster card (step F14), which arrives through the pane structure of C-S1. The route removed here is the kernel's own `/compute` route. The routes under a `/compute/` prefix that the cloud SDK names (`sdk/IntoChat.Sdk.Cloud/Devices/DeviceWire.cs:43-46`) are other routes and are not touched.
- **Reuse:** the billing panel and billing client already in Settings, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:623-900`; `software/intochat/settings/Software.cs:74`.
- **Files:** delete `software/intochat/ui/Runtime/Shell/Usage/UsageApp.cs` and `software/intochat/ui/Runtime/Shell/Usage/UsageApp.spec.md`, `software/intochat/ui/Contracts/ICompute.cs`, `software/intochat/ui/Specs/UsageCloudBillingFacts.cs`; edit `software/intochat/ui/UiHostPackage.cs:34`, `:69`; `software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:30-44`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:1630`; `software/intochat/chat/Internal/ChatScreen.cs:1553-1558`; `software/intochat/marketplace/Runtime/Workspace/Apps/AppVisibilityPolicy.cs:16`; `tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs:220-234`; `openapi/openapi.json:1973`.
- **Done when:** the Release build and the architecture tests show no reference to the compute contract or the Usage app. No button opens a window called "usage". The API description has no `/compute` path. The plan panel in Settings still renders from the billing client.
- **Size:** S
- **Depends on:** decision C-D4 (DESIGN.md section 10, decision 5)

#### C-S6 AI pane, onboarding and chat text cleanup

- **What:** Remove the Engine Backing control. Its handler only writes the routing profile that Intelligence Mode already sets. Keep its state field's serializer id reserved. Replace the private-range address in the Settings placeholders and error message with a neutral example. Make the onboarding text about local access depend on the operating system and stop naming Windows drive letters. Remove or reword the statements on workstream D's list of untrue claims (step D4) that sit in C's files and cannot be tied to a test: five in the onboarding view builder (for example "100% private"), two in the chat history file, and the "Enable E2EE Rooms" row in chat's settings contributor. The first task records what that option does in code; the row then says only that. The list is D's (D4). The scanner is workstream B's (step B11, in M2; DESIGN.md 6.9), and step D4a runs D's list through it. C builds no scanner and keeps no second list. The edits are C's.
- **Reuse:** the Intelligence Mode control, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:514`; the operating system checks already used by the keyboard pane, `software/intochat/settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:289-291`.
- **Files:** `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:171`, `:192-197`, `:277-313`, `:470-474`, `:503-511`; `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs:60`, `:107`, `:169`, `:266`, `:312`; `software/intochat/settings/Internal/Panes/OnboardingScreen.cs:434`; `software/intochat/chat/Internal/ChatSettingsContributor.cs:19`; `software/intochat/chat/Internal/ChatHistory.cs:109-135`.
- **Done when:** a search for private-range address literals under `software/intochat/settings` returns nothing. No string on D4's list is left in `software/intochat/settings` or `software/intochat/chat`, or each remaining one names the test that proves it. In M1 this is shown by a search for each listed string, with the output of the search in the pull request. The scanner check arrives with step B11 in M2: when step D4a runs D's list through the scanner, its run over the two packages finds no listed string, and the scanner keeps it so. A settings spec shows that on a host that is not Windows the onboarding view contains no drive letters. The AI pane has one routing control.
- **Size:** S
- **Depends on:** none for the first three parts. The copy part follows D4's list, which is in M1. This step does not wait for B11 or D4a, which are in M2: its M1 proof is the search. The address literals in `software/nvidia/spark/NvidiaSparkOptions.cs:16`, `:18` are workstream F's (step F16).

#### C-A7a Subscription models: routing fix and an honest picker

- **What:**
  1. Route command-line model ids by their own prefix, so none falls through to another provider's client.
  2. A model card with no client is not shown in the picker. That is the Claude Code and Codex cards until C-A7b and C-A7c land, and the Gemini cards and provider row, which are removed.
  3. Remove the Tools ability from every command-line model card, and skip tool selection for a model without that ability.
  4. Label the one bridge that has a client "Text only, no attachments" in the picker, because it drops everything except text.
  5. Run the existing bridge in an empty working folder.
  6. Add one switch in the assistant's configuration that turns command-line providers off. The install of the cluster's kernel sets it (step F18), because a vendor tool started by a kernel on a shared box runs there, under the service account, and not as the signed-in person. This is the "own machine only" part of decision 12 in DESIGN.md section 10.
- **Reuse:** the client factory branch, `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:419-439`; the model cards and aliases, `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs:72-77`, `:197-202`; the provider table, `sdk/IntoChat.Sdk.AI/Models/ProviderTable.cs:26-29`; the owner-trust check at the head of tool selection, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:65-73`.
- **Files:** the four files above; `software/intochat/assistant/Internal/Providers/AntigravityCliChatClient.cs:37-52`; `software/intochat/assistant/Contracts/AssistantOptions.cs`.
- **Done when:** an assistant spec shows that no picker entry resolves to a client of a different provider. A model without the Tools ability gets no tools. With the switch off, no command-line provider is listed. The existing bridge starts its process in an empty folder. The picker subtitle of the bridge that has a client reads "Text only, no attachments".
- **Size:** S
- **Depends on:** decision C-D6 (DESIGN.md section 10, decision 12) for removing the Gemini cards; it goes ahead as recommended unless the owner objects. Workstream F sets the switch in the cluster's site configuration (step F18, M2); this step does not wait for that.

### Wave 2 (M2)

#### C-A0 Prove and fix agent session reuse across turns

- **What:** Today the saved session is discarded on every turn after the first (fact 3). Pending approvals, standing approvals and discovered tools are lost with it. The first task is a failing spec that shows a session surviving two turns. Then make the stored fingerprint describe the history as it stands after the turn, so the next turn's incoming fingerprint matches it. An edit or a regenerate of an earlier message must still discard the session; that is what the fingerprint is for. The reply text that chat stores can differ from the text the pipeline saw, so the fingerprint should be built from something both sides hold identically. The builder chooses what.
- **Reuse:** `LoadOrCreateSessionAsync` and `ComputeHistoryFingerprint`, `software/intochat/assistant/Internal/TurnPipeline.cs:477-531`, `:534-570`; `BindSessionTarget`, `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs:34-47`; the discovered-tools entry in the session, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:317-333`; the scripted chat client, `tests/IntoChat.Tests.Support/Fakes/AI/ScriptedChatClient.cs`.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs:220-229`, `:477-570`; `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs`.
- **Done when:** an assistant spec with a scripted model shows: after two turns on one conversation the second turn restores the session saved by the first; a tool found by the search tool in turn 1 is on the belt in turn 2 without a new search; after an earlier message is edited the session is not restored.
- **Size:** M. The fix may be a few lines. The size allows for the fingerprint needing a value that chat and the pipeline both hold.
- **Depends on:** none

#### C-A0a An integration test host for the daily loop

- **What:** One test fixture that starts a real kernel with chat, assistant, memory, ui and settings loaded, the real access filter, and a scripted model. It offers four callers: the owner in person, who holds the kernel's presence token; a turn that runs on the owner's behalf; a kernel caller; and a local process on the loopback address without the presence token, which is what an agent on the MCP endpoint is. Until step E4b lands, the code gives that fourth caller a person's caller (fact 28). The host only has to offer it; refusing it is C-A1's line. The cross-package scenarios of C-A1, C-A3b, C-A3c, C-A4, C-C2 and C-S1a live here.
- **Reuse:** the kernel harness with a presence token, `tests/IntoChat.Tests.Integration/Security/EdgeKernelHarness.cs`; the scripted and recording chat clients under `tests/IntoChat.Tests.Support/Fakes/AI/`.
- **Files:** new files under `tests/IntoChat.Tests.Integration/` (the project name already ends as the rules require).
- **Done when:** one scenario in the new host sends a chat message as the owner in person and reads the scripted reply from the conversation, with no fake in place of the access filter. A second scenario issues one request as each of the four callers and records the caller the conversation sees.
- **Size:** M
- **Depends on:** none. It can start beside C-A0.

#### C-A1 Close the tool approval loop, for the owner in person only

- **What:**
  1. **Card.** The approval request becomes an approval card in the conversation. The card control with its two commands exists. The first version offers "Allow once" and "Deny" only.
  2. **Owner in person (DESIGN.md 6.6).** Answering a tool approval is a person-only action. "In person" means the caller holds the kernel's presence token: the desktop shell, or a command run by the kernel's operating-system user. A process that only connects on the loopback address is an agent, and that includes an agent on the MCP endpoint and the built-in Assistant. Workstream E's step E4b builds the one check for this. This step calls that check, adds none of its own, and leaves no caller case open for a later answer. The first task is a scenario in the integration host that records which caller the chat screen and the conversation see in five cases: a press in the app, the screen act tool, a kernel caller, an agent on the MCP endpoint, and a direct contract call made by a turn. Reading the code gives this expectation. The chat screen is not an owner surface (fact 6). A press therefore reaches the conversation marked as delegated, with an origin where the owner was present. A call made by a turn is marked as delegated too, so today the conversation alone cannot tell a press from a turn. A process on the loopback address is given a person's caller today (fact 28); E4b ends that. The check is made in two places. (a) The chat screen's approve and deny handlers call E4b's check. At that first hop a press from the shell holds the presence token; a call from the screen act tool, a kernel caller and an agent on the MCP endpoint do not. (b) The chat screen is marked as an owner surface, as Settings and most other screens already are, so that a press keeps an owner-surface mark on its way to the conversation and a turn's call does not. The conversation's answer method then requires the owner in person as well, and refuses a direct contract call made by a turn or by an agent on the MCP endpoint. (b) is an edit in C's own file. It changes which calls from the chat screen carry the owner-surface mark, so E's lane reviews that pull request together with E4b. That is a review, not an open decision. If the recording shows a caller other than the expected one, the place of the check may move; the done-when lines below do not change. The Assistant has no tool that reaches the conversation directly, because the raw neuron tools are deleted in C-A3a.
  3. **Continuation.** One answered card dispatches one continuation turn on the same session. The pipeline hands the answer to the agent as an approval response, not as a user message. This needs one optional field on the turn request, added with the next free serializer id.
  4. **Lifecycle.** A pending card becomes Expired when the person sends a new message, when the message is edited or regenerated, and when the session no longer holds the request, which includes after a restart. An expired card has no buttons. Several requests in one reply are shown one at a time, as the framework queues them *(docs)*; each answer is one continuation. A request for a tool that needs no approval, which the framework may surface after its automatic-approval cap *(docs)*, is approved inside the pipeline and never shown.
  5. **Deletion.** Delete the unused approval gate, its policy grain, the two SDK interfaces, the registration, the spec helper and the feature file that tests the gate. The gate's three checks (a stop switch, an enterprise command list, patterns for destructive commands) protect nothing today because no product code calls the gate.
  6. **Say it plainly.** Two approval mechanisms remain: tool approvals in chat, answered on the card; and the confirmation inbox of the operating layer, used for installs and other confirmations. This step does not merge them.
- **Reuse:** the approval wrapper and the agent's approval stage already in the pipeline, `software/intochat/assistant/Internal/TurnPipeline.cs:210-218`, `:295-312`; the card and its commands, `software/intochat/chat/Internal/ChatScreen.cs:639-643`, `:1422-1436`; `AnswerCardAsync`, `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs:9-66`; the turn dispatcher in `software/intochat/chat/Internal/Conversation.cs`; session persistence from C-A0; the person-only check of step E4b. The check the confirmation inbox uses today shows the shape E4b starts from: `software/intochat/ui/Internal/Shell/Shared/ShellPresenceGate.cs:10-20`, and `sdk/IntoChat.Sdk.Identity/Access/Caller.cs:69-73`. The owner-surface attribute as Settings carries it, `software/intochat/settings/Internal/SettingsScreen.cs:164`.
- **Files:** `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148` (one optional field); `software/intochat/assistant/Internal/TurnPipeline.cs:236-266`, `:295-312`; `software/intochat/chat/Internal/Conversation.cs`; `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`; `software/intochat/chat/Internal/ChatScreen.cs:121-123`, `:639-643`; delete `software/intochat/assistant/Internal/Tools/ToolExecutionGate.cs`, `software/intochat/assistant/Internal/Tools/ToolApprovalPolicy.cs`, `sdk/IntoChat.Sdk.Tools/IToolExecutionGate.cs`, `sdk/IntoChat.Sdk.Tools/Agents/IToolApprovalPolicy.cs`, the registration at `software/intochat/assistant/AssistantSoftware.cs:57`, `:216-219`, the helper at `software/intochat/assistant/Specs/AssistantWorld.cs:115-116`, and `software/intochat/assistant/Specs/ToolSafetyGate.feature` with its generated file and `software/intochat/assistant/Specs/Steps/ToolSafetySteps.cs`.
- **Done when:** in the integration host, with a scripted model:
  - a turn that calls the setting-update tool stops with an approval request, and the chat shows a card with "Allow once" and "Deny";
  - an approve answer from the owner in person runs the tool and the reply completes;
  - a deny answer yields a reply that says it was declined;
  - an approve answer is refused when it comes from the screen act tool, from a kernel caller, and from a direct contract call made by a turn;
  - an approve answer is refused when it comes from a local process without the presence token, as an agent on the MCP endpoint is, both when that process acts on the chat screen and when it calls the conversation contract;
  - a new user message while a card is pending turns the card to Expired and the tool does not run;
  - the same after the message is edited, and after the kernel host is restarted;
  - a request for a tool that needs no approval is never shown as a card;
  - answering one card twice dispatches one continuation.

  By hand: "switch to dark mode" shows the card, and Allow once saves the setting.
- **Size:** L (the reviewer's correction)
- **Depends on:** C-A0, C-A0a, E4b (the person-only check, in M2 with this step). The restart line needs saved data (A6).

#### C-A2 The approval flag is honoured; no approval-needing tool where nobody can approve

- **What:** Wrap a contributed tool in the approval wrapper when its descriptor's flag is true. When a turn has no reply sink (a background task step, an agent ask), leave every approval-needing tool off the belt, so it cannot stop and wait for nobody. Those turns run under a kernel caller, which is one more reason they get no such tool.
- **Reuse:** the contributed tool function and the catalog loop, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:249-255`, `:466`; the flag, `sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8`; the kernel caller of background steps, `software/intochat/assistant/Internal/Work/OrchestrationExecutionWorker.cs:41`.
- **Files:** `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:207-285`; `software/intochat/assistant/Internal/TurnPipeline.cs:153-172`.
- **Done when:** an assistant spec shows that `gmail_send_draft`, the one contributed tool with the flag set, surfaces an approval request; and a turn with no sink never receives an approval-wrapped tool.
- **Size:** S
- **Depends on:** C-A1

#### C-A3a Tool belt rules: search is always there

- **What:** Attach the search tool on every owner-trusted turn that has at least one meaningful word, for a model with the Tools ability. Remove the rule that attaches it only after another match. The limit stays at twelve. A greeting still gets no tools, because the existing word filter drops it. Delete the two raw neuron tool functions, which only a spec builds, and the spec lines that build them.
- **Reuse:** the selection method, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:141-205`; the stop words, `software/intochat/assistant/Internal/Capabilities/CapabilityIndex.cs:21-26`; the Tools ability check added in C-A7a.
- **Files:** `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:141-205`; `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs:49-96`; `software/intochat/assistant/Specs/V110ToolSchemaAndRoutingFacts.cs:31-32`.
- **Done when:** an assistant spec shows: "hello" gets no tools; a prompt that matches nothing gets the search tool; no turn gets more than twelve; a turn that is not owner-trusted gets none; a model without the Tools ability gets none.
- **Size:** S
- **Depends on:** C-A0 (discovery is kept in the session), C-A7a. Not gated on an owner decision.

#### C-A3b Screen read

- **What:** One tool, `screen_read`. With no app it lists the screens that are open. With an app it returns the title, the view generation and a capped list of controls, never the whole view and never the value of a secret field. Shortcut and device names come back as words, through workstream B's function for neutral tokens (step B7), not as tokens. It reads only apps on the screen tool list, and only screens that are already open, so reading does not open an app or move what the person is looking at. A screen whose declared stage is Hidden resolves as not loaded (workstream D, step D1a, DESIGN.md 6.8), so the tool cannot read it even when an option lists it. The list is an option of the assistant package, default `settings` and `calculator`. Pass the registered contract dispatcher into the pipeline and make the dispatcher restrict the surface to the ambient caller before it calls. The tool takes one of the twelve slots on the same turns as the search tool.
- **Reuse:** the dispatcher and its registration, `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurfaceContractDispatcher.cs:9-38`, `os/IntoChat.Kernel/Hosting/RuntimeHostExtensions.cs:268`; the per-caller restriction, `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurface.cs:74-89`; `List` and `Read`, `software/intochat/ui/Contracts/IScreenDirectory.cs:18-22`; the control list with key, kind, label and value, `software/intochat/ui/Contracts/IScreenDirectory.cs:38-42`; the unused seam for extra tools, `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs:275-281`.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs:31-49`, `:153-172`; `software/intochat/assistant/Internal/Context/CapabilityRoutingContextProvider.cs`; a new tool file under `software/intochat/assistant/Internal/Tools/`; `software/intochat/assistant/Contracts/AssistantOptions.cs`; `os/IntoChat.OS/Custody/Host/Http/Surface/NeuronSurfaceContractDispatcher.cs`.
- **Done when:** in the integration host, with the real call filter: reading Settings returns its controls with keys and labels; the value of a key field is absent; reading an app that is not on the list is refused; reading an app that is not open says so and the app stays closed; the output stays under the cap for the largest screen on the list; a caller who may not call the screen directory gets a refusal from the dispatcher.
- **Size:** M
- **Depends on:** C-A3a, C-A0a, B7 (the function that turns tokens into words), decision C-D1 (DESIGN.md section 10, decision 7). The change under `os/` needs a review from workstream A's lane.

#### C-A3c Screen act, with approval and the person-only rule

- **What:** One tool, `screen_act`: app, control key, optional value, view generation. Every call needs approval, and the card names the app, the control's label and the value. The tool refuses, before it dispatches anything:
  1. an app that is not on the screen tool list;
  2. an app on a fixed never list that no option can widen: chat, the confirmation inbox, the secret prompt, Mesh Devices, the marketplace and its import screens, onboarding;
  3. on any screen, an approval card, a secret field, a control that carries workstream B's file dialog record (B13), and a control that carries the person-only mark from C-S1.

  This is the tool's half of DESIGN.md 6.6, and it is never the check itself. The check is the one of step E4b, called in each handler: approval answers (C-A1); opening a pairing window and confirming a pairing (E7); changing or revoking a peer's scopes (E8); consent to a bundle import (G7); answering the secret prompt (C-S1a); exporting an archive that includes vault secrets (A12); choosing where backups go and deleting a backup held on another machine (workstream H); and publishing to a shelf (G11). Starting a restore is person-only too, but it has no control for the tool to refuse: it is an offline command run with the kernel stopped, by the kernel's operating-system user (A12, with E4b's check as a library call). "Back up now", listing and checking backups and the daily backup switch are ordinary actions. Their rows carry no mark, and the tool treats them as it treats any other control on a listed screen. Tasks, Files and Memory join the list only after workstream D has bound their screens (D6, D7 and D9), so the Assistant never acts on a private copy of the data.
- **Reuse:** `Act` and its existing refusals, `software/intochat/ui/Contracts/IScreenDirectory.cs:24`, `software/intochat/ui/Internal/Shell/Screens/ScreenDirectory.cs:120-160`; the approval wrapper from C-A1; the control kind in the read result, `software/intochat/ui/Contracts/IScreenDirectory.cs:38-42`; the refusal message of the secret prompt for a caller who is not the owner in person, `software/intochat/settings/Internal/SettingsScreen.cs:361-372`.
- **Files:** the tool file from C-A3b; `software/intochat/assistant/Contracts/AssistantOptions.cs`.
- **Done when:** in the integration host:
  - acting on a control in Settings shows an approval card, and after Allow once the control's value has changed;
  - acting on an app outside the list is refused;
  - acting on the chat screen is refused even when an option adds `chat` to the list;
  - acting on an approval card is refused;
  - acting on a secret field is refused, and a direct attempt to write a secret as a turn is refused by the vault;
  - acting on a control with the person-only mark is refused, and so is acting on a control that carries a file dialog;
  - acting on a disabled control returns the refusal text;
  - acting with a stale generation is refused.

  By hand: "open settings and set intelligence mode to local only" reads the screen, shows an approval card, and the control changes.
- **Size:** M
- **Depends on:** C-A1, C-A2, C-A3b, C-S1; B13 for the file dialog line only; decisions C-D1 and C-D2 (DESIGN.md section 10, decision 7)

#### C-A3d Measure the always-attached belt on the cluster's default model

- **What:** Before the three fixed tools are on by default, measure on the cluster's default model whether attaching them changes plain chat: time to the first token, and a small set of plain questions compared with and without the belt. Keep the raw results with the figures. If plain chat gets worse beyond a margin agreed with the owner, the read and act tools ship off by default and are switched on in Settings.
- **Reuse:** workstream F's bench tool and result format (steps F1, F2).
- **Files:** a result file beside workstream F's results; one default in `software/intochat/assistant/Contracts/AssistantOptions.cs`.
- **Done when:** a result file with the raw numbers exists in the repository and the default follows it. This needs a person with shell access to the cluster.
- **Size:** S
- **Depends on:** C-A3a, C-A3b, F1, F2

#### C-A4 Chat is remembered, within limits

- **What:**
  1. After a reply settles in an owner-trusted thread, the conversation calls the memory contract directly, with a draft built by one factory in the memory SDK so the mapping lives in one place. The call is made after the reply is saved and is not awaited inside the turn, because embedding can take seconds. A memory failure is logged and never fails the turn.
  2. The body holds the user's prompt and an excerpt of the reply, so recall by what was asked finds it. The body is capped by the option that exists for this and is not read today. The episode is written under the thread's own memory scope. It is never written under a pack scope. The transcript reference built when the reply settles stays on the episode and stays reachable; workstream G's "Worked" mark reads it.
  3. The draft carries where it came from: the package and the thread. This is an optional field, added with the next free serializer id.
  4. Recall for a turn leaves out episodes from the same thread, so the turn just finished is not recalled into the next one. Recalled episodes need a minimum score, and only a small number go into the prompt.
  5. A cap on stored episodes per brain, as an option, with the oldest pruned first. All records sit in one grain state that is rewritten on every write, so the cap also bounds that cost.
  6. "Forget this thread": deleting a thread (C-C5) forgets its episodes, through one new contract method that forgets by source. It removes the records and their vectors through the same removal that `ForgetAsync` uses, so they are gone from recall. The link graph has no delete when this step lands. Workstream D's step D9 edits the same file after C-A5 and adds a delete to the in-memory graph (DESIGN.md 6.9). Because forget-by-source shares the removal path, D9's delete then covers a forgotten thread with no further edit here. Until D9 lands the wording is "Removed from recall".
  7. Recalled text is given to the model as quoted data from past conversations, with a line that says it is not an instruction. Today it is placed in the instructions.
  8. The same one-line call at the calls and notes emitters. A call writes one episode at its end, and none when other people are on it. Both files are in workstream D's packages. C makes these two edits after D5 and D10 have landed, as a pull request of their own, and D's lane reviews it.
  9. Delete the three dead handlers in the memory grain.
  10. One contributed tool in the memory package, `memory_remember`, for "remember that ...". It stores a preference or a fact with the user's sentence as the verbatim quote.
- **Reuse:** `RememberAsync` and `RememberPreferenceAsync`, `sdk/IntoChat.Sdk.Memory/IMemory.cs:103`, `:98`; `ForgetAsync`, `sdk/IntoChat.Sdk.Memory/IMemory.cs:104`; the episode and its grounding reference as built today, `software/intochat/chat/Internal/Conversation.cs:563-587`; the tool contributor pattern, `software/intochat/tasks/Internal/TasksToolContributor.cs:9-37`; the read path, `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:54-110`; the body cap option, `software/intochat/memory/Contracts/MemoryOptions.cs:12`.
- **Files:** `sdk/IntoChat.Sdk.Memory/IMemory.cs` (draft factory, one optional field on the draft and on the query, one method); `software/intochat/chat/Internal/Conversation.cs:563-590`; `software/intochat/chat/Internal/ChatScreen.cs:558-575`; `software/intochat/calls/Internal/CallsScreen.cs:797`; `software/intochat/notes/Internal/NotesRecorder.cs:123`; `software/intochat/memory/Internal/BrainMemory.cs:23-85`, `:264-321`; `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:98-108`; a new contributor under `software/intochat/memory/Internal/` and its registration in `software/intochat/memory/MemorySoftware.cs:47-62`.
- **Done when:**
  - in the integration host, after one settled reply, a memory search returns an episode for that thread, and a turn in a **different** thread has a memory block that contains it, inside a quoted block;
  - the next turn in the **same** thread does not get that episode back;
  - deleting the thread makes the search return nothing for it;
  - with the cap set to N, storing N+1 episodes leaves N, and the oldest is gone; a body longer than the body cap is stored cut to it;
  - an episode below the minimum score is not put in the prompt; a call with a second person on it stores no episode;
  - a memory contract that throws does not fail the chat turn;
  - a memory spec shows `memory_remember` stores a preference that the context call lists.
- **Size:** M
- **Depends on:** decision C-D3 (DESIGN.md section 10, decision 7), which also tells the owner that every turn in a private thread gets a memory block once this lands; C-A0a; C-C5. DESIGN.md 6.9 fixes the order of edits in `software/intochat/memory/Internal/BrainMemory.cs`: C-A4, C-A5, D9, A8, G2a. D9 (a Forget that is true on the Memory screen) lands in the same milestone. Item 8 alone waits for D5 (M1) and D10 (M2) and is reviewed by D's lane; the other items do not wait for them.

#### C-A5 Recall survives a restart and does not mix brains

- **What:**
  1. Replace the whole-question substring fallback with word overlap over the stored records. This is the stable fallback: it needs no model and gives the same answer after a restart.
  2. Key every index entry by brain. Today one index serves the whole process and every brain's private scope has the same key, the literal `owner` (fact 9). The key becomes the brain id, which step E2 makes unique for each home in M1.
  3. Store, with each vector, the id of what made it. Vectors from different makers are never compared. A zero vector from a provider with no model counts as "no model", and the fallback is used.
  4. After a restart the in-process index is empty. Filling it again from the stored records is workstream A's step A8, which lands after this one and after D9. This step gives A8 what it relies on: a clear "no model" answer from the embedder, recall that needs no vectors, and a way to ask whether a record has a vector from the current maker.
  5. The process-random hash is either replaced with a fixed hash or removed. If word overlap alone satisfies the done-when lines, removing it is less code; the builder chooses.
  6. This step does not rebuild the graph. That is A8's too.
  7. What workstreams A, F and G may rely on: with no model, a question that shares words with a record returns that record, and the result is the same before and after a restart.
- **Reuse:** the memory grain's state and search, `software/intochat/memory/Internal/BrainMemory.cs:15`, `:87-130`, `:349-361`; the in-memory path of the vector store, `software/intochat/memory/Internal/PgVectorHybridStore.cs:95-160`; the registration, `software/intochat/memory/MemorySoftware.cs:53-57`.
- **Files:** `software/intochat/memory/Internal/BrainMemory.cs`; `software/intochat/memory/Internal/PgVectorHybridStore.cs`; `software/intochat/memory/MemorySoftware.cs`.
- **Done when:** a memory spec shows: remember a record, deactivate the grain, recreate the in-memory stores, and a search by one word from the body returns the record; with two brains in one process, a search in one never returns or is crowded out by the other's records; with no model, a normal question that shares words with a record returns it; after the maker changes, old vectors are not compared with new ones and the record is still found.
- **Size:** M
- **Depends on:** C-A4; E2 (M1) for the unique brain id. The two-brain proof uses two test brains in one process. No stored memory rows are moved: E2 lands before the first build that keeps data (DESIGN.md 6.2), and the `owner` key is built in code when the index is addressed (Risks names the one exception, a home that supplies its own Postgres). D9, A8 and G2a edit the same file after this step, in that order; G2a reuses the brain key. Restart on a packaged build needs saved data (A6).

#### C-A5a The default embedding model is found, fetched on first use, and not required

- **What:** DESIGN.md 6.9 gives the default embedding model to C. The default is the model the repository already declares (fact 10). This step makes it reachable and leaves the product usable without it.
  1. First task: a spec that records whether the provider finds a model that the existing transfer downloaded. The code shows two different folders (fact 10).
  2. Make the provider and the downloader agree on one folder, under the home folder that workstream A's step A7 resolves.
  3. Let the provider pick up a model that arrives while the kernel runs. Today it opens the file only in its constructor.
  4. Download the model on first use. The first time memory or tool selection asks for an embedding and the model is absent, the existing model transfer starts, once, and word overlap (C-A5) answers until the model has arrived. Show one row in Settings, AI & Providers, with the model's state: installed, not installed, or downloading. The row keeps one control that starts the transfer again after a failure. This is decision 12 in DESIGN.md section 10 (C-D7 in this file), which goes ahead unless the owner objects.
  5. Expose one readable fact, "semantic recall is on", that tool selection, memory, and workstreams F and G read. Without the model, tool selection and recall use word overlap (C-A5) and the row says so.
- **Reuse:** the model card and manifest, `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs:28`, `sdk/IntoChat.Sdk.AI/Manifests/OfficialModelCatalog.cs:102-123`; the provider and its "real model loaded" property, `software/intochat/perception/Internal/ArcticEmbedOnnxProvider.cs:28-47`; its folder rule, `software/intochat/perception/Internal/OnnxCpuSessionFactory.cs:28-46`; the downloader's folder rule, `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs:70-80`; the model transfer, `software/intochat/assistant/Internal/Provisioning/ModelTransfer.cs`; the assistant's embedding chain, which already falls back to word scoring on a zero vector, `software/intochat/assistant/Internal/Capabilities/CompositeEmbeddingGenerator.cs:12-28`; the embed role field already in the AI pane's state, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:61`.
- **Files:** `software/intochat/perception/Internal/ArcticEmbedOnnxProvider.cs`; `software/intochat/perception/Internal/OnnxCpuSessionFactory.cs`; `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`.
- **Done when:** a spec with a test encoder shows that after a transfer completes the provider reports a real model without a restart. With no model file, memory search and tool scoring use word overlap, and the Settings row reads "not installed" or "downloading". The first request for an embedding starts one transfer, and a second request while it runs starts no other. With the model, a question that shares meaning but no words with a record returns it. By hand on a packaged Mac build with no model: send a first message, then see the row read "downloading" and later "installed".
- **Size:** M
- **Depends on:** C-A5, A7, decision C-D7 (DESIGN.md section 10, decision 12)

#### C-A9 A chat longer than the model can read is trimmed, or the person is told

- **What:** Today a turn is handed every message of the thread that is not deleted. The only bound is a count: the session's history is reduced to 40 messages. No line in the pipeline compares what it sends with the context size of the model that answers. What a provider does with a request that is too long is outside this code. This step came from the app product briefs and is adopted here (DESIGN.md section 15).
  1. **First task.** A failing spec: a scripted model with a small context size, a thread longer than that size, and a record of what the pipeline sends.
  2. **Context size.** The pipeline asks for the context size of the model that the client factory returned. Workstream F's step F6 supplies that value for each model in its one model table, so that a cluster model reports the size its server was started with. For a model with no value the turn is treated as the registry's fallback size, which is 32,768 in code today.
  3. **Estimate.** Before the run, estimate the size of the instructions, the tool descriptions, the memory block, the history and the current prompt with its attachments, and keep a reserve for the reply. The estimate is a count from characters. No tokenizer is added. The reserve and the ratio are options of the assistant package.
  4. **Trim.** When the estimate is over the size, the oldest exchanges are left out first, each one whole: a user message is not parted from its reply, and a tool call is not parted from its result. Two things are never left out: the current prompt, and a pending approval request with the call it belongs to (C-A1). Trimming changes only what is sent. The thread in chat keeps every message. The reply carries one visible note that earlier messages were left out for this model. Both ways of building the messages are covered: the replay of the whole thread on a first turn, and the restored session on a later one.
  5. **Too long.** When the current prompt with its attachments does not fit on its own, no request is sent to a provider. The person gets a reply that says the message is too long for this model and names the model.
  6. **The session.** The fingerprint of C-A0 is built from the thread, not from what was sent after trimming, so a trimmed turn does not discard the session. The message count in the session's reducer stays as a second bound.
- **Reuse:** the place where the messages are built, `software/intochat/assistant/Internal/TurnPipeline.cs:234-265`; the history the conversation hands over, `software/intochat/chat/Internal/Conversation.cs:328-331`; the session's reducer seam and its count, `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs:25-28`, `software/intochat/assistant/Internal/TurnPipeline.cs:51`; the context value on a model card, `sdk/IntoChat.Sdk.AI/ModelCard.cs:42`, and the registry's fallback for a card without one, `software/intochat/assistant/Internal/ModelRegistry.cs:157`; the client factory's answer, which names the model, `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:67-74`; the scripted chat client, `tests/IntoChat.Tests.Support/Fakes/AI/ScriptedChatClient.cs`; the visible note in a turn that C-C2 item 4 adds, in the same form.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs:51`, `:149`, `:234-265`; `software/intochat/assistant/Internal/Sessions/OrleansChatHistoryProvider.cs`; `software/intochat/assistant/Contracts/AssistantOptions.cs`; a spec in `software/intochat/assistant/Specs/`.
- **Done when:** an assistant spec with a scripted model shows:
  - with a small context size and a thread longer than it, the request the model receives fits the size, holds the current prompt and the newest exchanges, and parts no exchange;
  - the reply to that turn carries the note, and the stored thread is unchanged;
  - the next turn in the same thread restores the session saved by the trimmed turn;
  - a single prompt larger than the size reaches no provider, and the reply says it is too long and names the model;
  - with an approval pending, the request and its call are in what is sent;
  - a thread that fits is sent whole, with no note.
- **Size:** M
- **Depends on:** C-A0; F6 (M1) for the context size of each model; C-A1 for the approval line only. C-A0, C-A1, C-C2 and this step edit the same lines of the pipeline file; the later change is rebased on the earlier ones. No owner decision is open.

#### C-S3 A saved key is tested before it says Connected

- **What:** Saving a key sets Connected with no call. The Test button is not a key test either: the probe ignores the provider for cloud providers and reports whether any engine is ready. Build a small table: provider, one cheap request that fails on a bad key, a short timeout. "List models" is not such a request everywhere; one provider's model list is public *(docs)*. The first task fills the table and lists every provider that has a key slot but no registered client; such a provider is not shown as connectable. Call the probe after save. Show Connected only on success. Otherwise show "Saved, not verified" with the provider's error, also when offline. The Save handler waits for the probe, so the screen shows "Testing" for at most the timeout. Show Test for every provider.
- **Reuse:** `ProbeAsync`, `software/intochat/assistant/Internal/ModelRegistry.cs:326-360`; the per-provider clients with their vault-bound headers, `software/intochat/assistant/AssistantSoftware.cs:117-171`; the verify handler and its signal, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:129`, `:1435`.
- **Files:** `software/intochat/assistant/Internal/ModelRegistry.cs:326-360`; `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:430-454`, `:1027-1047`, `:1368-1440`.
- **Done when:** an assistant spec with a stub HTTP handler shows, for each provider in the table: a refusal from the provider yields a probe result of "failed" that names the provider; a success answer yields "ok"; no answer within the timeout yields "not verified". A settings spec shows that saving a key that fails the probe does not render the Connected badge.
- **Size:** M
- **Depends on:** C-S2

#### C-S4 Connections: real status, Probe and Disconnect bound, Connect hidden

- **What:** First task: a spec that the offers list returns rows. The code shows the pane resolves the contract by the wrong neuron type and swallows the error (fact 16). Resolve by the contract's default type and key. List from the connections and offers calls: real status, account, last probe. Probe and Disconnect call the connection contract on the listed neuron. Connect is hidden in this iteration. Remove the toggles that only change screen state and the "Add Remote MCP Server" panel unless it is bound.
- **Reuse:** `ListConnections` and `ListOffers`, `sdk/IntoChat.Sdk.Connectors/Connections/IConnectionRequests.cs:6-21` (read-only use, no wire change); Probe and Disconnect on `sdk/IntoChat.Sdk.Connectors/Connections/IConnection.cs`; the refresh handler, `software/intochat/settings/Internal/Panes/ConnectionsScreen.cs:199-232`.
- **Files:** `software/intochat/settings/Internal/Panes/ConnectionsScreen.cs:85-241`.
- **Done when:** a settings spec with a fake connection shows that Probe and Disconnect reach the contract and the row shows the returned status. No handler in the file only sets a status line. No Connect button is rendered. The offers list in the spec is not empty.
- **Size:** M
- **Depends on:** none

#### C-S1a The secret prompt answers only to the person

- **What:** Answering the secret prompt is a person-only action (DESIGN.md 6.6), and this workstream owns the check in the prompt's handlers. The code shows the prompt makes no caller check of its own. The handler that takes the typed value and the handler that saves it run for any caller that reaches the screen. The one refusal is the result of the vault write. That result is decided by the vault's own rule, which uses the caller test behind the existing person-only attribute. The test admits a process on the loopback address today (fact 28), and it answers yes for a kernel caller.
  1. The two handlers that take and save a value call the check of step E4b before they read the value. A caller that fails the check gets a refusal, any staged value is cleared, and no vault call is made.
  2. The refusal says that only the person at this machine can save a secret. The text there today names a PIN vault and the Assistant.
  3. In the save handler, when the vault port is absent or the screen is not attached, the write is skipped and the prompt still reads "Saved". It reads as a failure instead.
  4. The handlers that open and prepare the prompt and set the secret's name are not changed. The Settings screen calls the prepare handler to open the prompt for a rotation, and none of the three carries a secret.

  This step is the check. Keeping the screen tool away from the prompt is the never list of C-A3c, which is not a check. The prompt's frame and its Cancel are workstream B's (B8 pull request 2), which lands after this step and adds no check.
- **Reuse:** the person-only check of step E4b; the refusal branch that is there today, `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:172-184`; the vault's rule, `os/IntoChat.OS/Custody/Identity/Vault/VaultPolicy.cs:72-73`, and the caller test it uses, `sdk/IntoChat.Sdk.Identity/Access/Caller.cs:75-100`; the four callers of the integration host (C-A0a).
- **Files:** `software/intochat/settings/Internal/SecureVaultWindowScreen.cs:140-222`; the specs that dispatch the two signals today, `software/intochat/settings/Specs/SettingsSteps.cs:199-204` and `software/intochat/settings/Specs/OnboardingScreenFacts.cs:331`, which must then act as the person; one scenario in the integration host.
- **Done when:** in the integration host: a save by the owner in person stores the secret, and the prompt shows its masked tail; a stage or a save is refused when it comes from a turn that runs on the owner's behalf, from a kernel caller, and from a local process without the presence token; after each refusal the vault holds no new value and the screen holds no staged value. A settings spec shows that with no vault port the prompt does not read "Saved".
- **Size:** S
- **Depends on:** E4b (the person-only check, in M2 with this step); C-A0a; C-S1, which edits the labels in the same file. Order of edits in that file: D2, then C-S1 and this step, then B8 pull request 2.

#### C-C2 Attach: the composer uses the pick-file control and chat keeps the content

- **What:** DESIGN.md 6.9 gives the native "pick file" control to workstream B (step B13). C builds no picker and adds no Flutter plugin. In this iteration the app and its kernel run on one machine (DESIGN.md section 3); no line of this step proves another arrangement. B13 moves content, not paths: the app uploads the chosen file to the kernel, and the control's command arrives with a result. The result is one of picked (file name, size, and a content reference that can be opened once by the session that pressed), cancelled, unavailable, or failed with a reason.
  1. **Composer.** Put B13's file dialog record on the chat composer's attach action: open, several files, and a size limit that matches what the pipeline can pass to a model today (8 MB for images and PDF files, 32 KB for text placed inline).
  2. **Chat handler.** For a picked result, open each reference once and put the bytes in the content store the conversation already uses for transcripts. Keep a chip with the name, the size and the stored reference. For cancelled, nothing changes. For unavailable or failed, show a note with the reason. An attach signal with no value is refused and no longer reports "Ready to attach files". An attach signal that carries a bare disk path is refused too: that form is removed from the chat screen.
  3. **Message and turn.** The message and the turn request carry stored references. That is one optional field on each, added with the next free serializer id. The path fields stay, so saved messages still load. The pipeline reads attachment content from the store, so a retry or a later turn reads the same bytes.
  4. **Paths that still arrive.** A turn request can still carry disk paths, from an old message or from another caller of the conversation contract. The method that reads them stops being static and asks the lease broker about every path before it reads. A refused path becomes a visible note in the turn, not a silent read and not a silent skip. Specs for this set the access scope to selected folders, because under the default scope every path is allowed.
  5. **Who can attach.** B13 accepts a result only with a reference the kernel issued to the session that pressed. The screen act tool cannot attach: chat is on its never list and it refuses controls that carry a file dialog (C-A3c). No folder lease is granted for an attachment, so the lease code is not changed.
- **Reuse:** B13's record on `ChatComposer` and its SDK call that opens a reference; the content store call the conversation already makes for transcripts, `software/intochat/chat/Internal/Conversation.cs:566-578`; `AuthorizePathAsync`, `sdk/IntoChat.Sdk.Storage/Confinement/ILocalFolderLeaseBroker.cs:25`; the attach signal and handler, `software/intochat/chat/Internal/ChatScreen.cs:97-98`, `:1637-1647`; the attachment fields, `software/intochat/chat/Contracts/ChatTypes.cs:69`, `:127` and `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:146`; the size constants, `software/intochat/assistant/Internal/TurnPipeline.cs:664-665`.
- **Files:** `software/intochat/chat/Internal/ChatScreen.cs:97-98`, `:130`, `:341-346`, `:1503`, `:1637-1647`; `software/intochat/chat/Contracts/ChatTypes.cs:69`, `:127`; `software/intochat/chat/Internal/Conversation.cs:267`, `:309`; `sdk/IntoChat.Sdk.AI/Agents/AiAgentContracts.cs:137-148`; `software/intochat/assistant/Internal/TurnPipeline.cs:237`, `:257-262`, `:654-715`.
- **Done when:**
  - a chat spec shows: an attach command with a picked result stores the content and shows a chip with the name and size; with cancelled nothing changes; with unavailable or failed a note shows the reason; with no value, or with a bare path, the attach is refused and the text "Ready to attach files" does not appear;
  - in the integration host, a turn sent with an attached text file carries the file's content to the scripted model, and a retry of that turn carries it again;
  - in the integration host, with the scope set to selected folders, a turn request that carries a disk path outside the allowed roots does not read the file, and the reply carries a note that says so;
  - the screen act tool cannot attach a file.

  By hand on macOS: the plus button opens the file dialog, the chip appears, and the model answers about the file's content.
- **Size:** M (there is no picker branch and no lease change in this step)
- **Depends on:** B13; C-A0a

#### C-C4 The timeline follows new messages

- **What:** Add a "stick to the end" flag to the scroll control and set it on the chat timeline. Flutter keeps the view at the end while content grows, unless the person has scrolled up. The Flutter control is stateless today with no scroll controller; it becomes stateful. The timeline's key is constant across threads; include the thread id, so switching threads resets the pin. One shared control change; other screens can opt in.
- **Reuse:** the scroll record, `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:197-201`; the Flutter control, `ui/lib/controls/layout/ic_scroll_viewer.dart` (29 lines); its host line, `ui/lib/runtime/host/layout_view_host.dart:78`; the timeline, `software/intochat/chat/Internal/ChatScreen.cs:1041`.
- **Files:** `sdk/IntoChat.Sdk.UI/Controls/Layout.cs:197`; `ui/lib/wire/nodes/layout_nodes.dart`; `ui/lib/wire/parsers/layout_node_parser.dart`; `ui/lib/controls/layout/ic_scroll_viewer.dart`; `software/intochat/chat/Internal/ChatScreen.cs:1041`.
- **Done when:** the wire generator's verify command reports no drift. A Flutter widget test shows the view at the end after content is appended, not moved when the person has scrolled up, and reset after the key changes. By hand: a streaming reply stays in view. A client that receives the old shape, with no flag, behaves as today.
- **Size:** S
- **Depends on:** none. The SDK and Flutter files are in workstream B's lane; agree the change with B.

### Wave 3 (M4)

These five steps are item 6 in the cut order of DESIGN.md section 9.

#### C-A6 Background tasks: pause, cancel and resume are real

- **What:** Make the run grain the single source. Steer calls the run grain and mirrors the result to the index. The worker reads the run grain before each step and stops on Paused or Cancelled. Its checkpoint never overwrites a steering phase. Cancel also cancels the step in flight, through a cancellation source per run held by the queue. Resume puts the run back on the queue from the first step that is not completed; finished steps return their stored answers. Store the request that started the run (model, tool sources, specialist) in the run grain's state as added fields, because today it exists only in the queue item and a resume has nothing to run with. The queue tracks live run ids, so a run is put on it once even when the index is read many times. After a restart, a run still marked Running with no live worker is put back the first time the index is read. The watchdog reminder from the first design is cut.
- **Reuse:** `SteerAsync` and `CheckpointAsync` on the run grain, `software/intochat/assistant/Internal/Work/OrchestrationRun.cs:55-104`; the per-step ask keys and the result cache of the ask grain, `software/intochat/assistant/Internal/Agents/AgentAsk.cs:36-46`; the in-process queue, `software/intochat/assistant/Internal/Work/OrchestrationExecutionWorker.cs:15-22`.
- **Files:** `software/intochat/assistant/Internal/Work/Orchestrator.cs:86-124`; `software/intochat/assistant/Internal/Work/OrchestrationExecutionWorker.cs:13-95`; `software/intochat/assistant/Internal/Work/OrchestrationRun.cs:52-105`.
- **Done when:** an assistant spec with a slow scripted model shows: pause after step 1 of 3 leaves step 2 not started and the phase Paused; resume finishes steps 2 and 3 without running step 1 again; cancel ends with Cancelled, stops the step in flight, and sends no Completed notice; a new worker instance with a Running run in state picks it up when the index is read, with the stored model and tool sources; reading the index twice puts the run on the queue once.
- **Size:** M
- **Depends on:** C-A1 for pause and cancel from chat, because the steer tool needs approval. Resume after a real restart needs saved data (A6).

#### C-A7b A bridge for Claude Code

- **What:** Turn the existing client into one bridge class driven by a small profile per vendor: the program's name, its arguments, a parser for its output lines, and a sign-in probe. Add the profile for Claude Code. The profile must switch off the tool's own file and shell tools, its user settings and its MCP servers, and start it in an empty folder; otherwise "text only" is not true. The existing parser reads top-level keys only and will not read this tool's typed messages. The flags for this were looked up in the vendor's public reference by the reviewer *(docs)*; the first task checks them against the installed version. A packaged Mac app started from the Finder does not inherit the shell's search path, so discovery also looks in the usual install folders.
- **Reuse:** the client and its discovery, `software/intochat/assistant/Internal/Providers/AntigravityCliChatClient.cs:9-160`, `software/intochat/assistant/Internal/Providers/AntigravityCliDiscovery.cs`; the routing from C-A7a.
- **Files:** the two files above; `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`; `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs`.
- **Done when:** an assistant spec with a fake program on the search path shows: the profile streams text and reasoning from a recorded output file; the arguments passed include the ones that disable the tool's own tools, settings and MCP servers; the working folder is empty; with the program missing the provider reads "not installed" and its models cannot be picked. By hand on a Mac where the tool is signed in: a chat turn answers through the subscription. This line needs a person.
- **Size:** M
- **Depends on:** C-A7a; decision C-D6 (DESIGN.md section 10, decision 12), including the check of the vendor's terms

#### C-A7c A bridge for Codex

- **What:** The same as C-A7b, with a profile for Codex. Its arguments and output format were not checked by anyone; the first task is to read them from the installed tool and record an output file for the spec.
- **Reuse:** the bridge class from C-A7b.
- **Files:** a profile beside the one from C-A7b; `sdk/IntoChat.Sdk.AI/Models/KnownModels.cs`.
- **Done when:** the same lines as C-A7b, for this profile.
- **Size:** M
- **Depends on:** C-A7b; decision C-D6 (DESIGN.md section 10, decision 12)

#### C-A8 Skills as specialists: the Assistant's side only

- **What:** Workstream G owns the one import pipeline (DESIGN.md 6.9). C builds no import and no tool that reads a `SKILL.md`. C's part is the place where an imported instruction skill becomes visible to the Assistant: G's import upserts a specialist in the agent directory and deletes it when the skill is removed. C proves that a specialist stored with instructions is listed by the list tool, found by the search tool, and that delegating to it runs a turn whose system directive contains those instructions; and fixes what that proof shows broken.
- **Reuse:** `UpsertAsync` and `DeleteAsync`, `sdk/IntoChat.Sdk.AI/Agents/IAgentDirectory.cs:32`, `:40`; the list, create and delegate tools, `software/intochat/assistant/Internal/Tools/DigitalBrainToolFunctions.cs:447`, `:464`, `:488`.
- **Files:** `software/intochat/assistant/Internal/Agents/AgentDirectory.cs`; a spec in `software/intochat/assistant/Specs/`.
- **Done when:** an assistant spec shows: after an upsert of a definition with instructions, the list tool returns its handle and description; a delegated turn to that handle carries the instructions in its system directive; after a delete the handle is gone from the list. The visible path, from a file to a specialist, is proven in workstream G's import step (G7).
- **Size:** S
- **Depends on:** nothing in this workstream. Useful to a person only once workstream G's import step (G7) calls it. No owner decision is open: DESIGN.md 6.7 and 6.9 settle that a skill is instruction text imported by workstream G.

#### C-A1a "Allow for this chat" (only if the owner chooses it)

- **What:** A third button on the approval card for the screen act tool: allow this app for the rest of this chat. The framework's standing rules match a whole tool or exact arguments only *(docs)*, so this needs a rule of our own keyed on the tool and the app argument, stored in the session. It is never offered for Settings, and never applies to a control under the person-only rule. Granting it is itself an approval answer, so it passes the same check as C-A1, the one from step E4b.
- **Reuse:** the session from C-A0; the card and gate from C-A1; the tool from C-A3c.
- **Files:** `software/intochat/assistant/Internal/TurnPipeline.cs`; `software/intochat/chat/Internal/ChatScreen.cs:1422-1436`; `software/intochat/chat/Internal/Conversation.CardsAndEdits.cs`.
- **Done when:** in the integration host: after "Allow for this chat" on the calculator, a second act on the calculator in the same chat runs with no card; an act on Settings still shows a card; a new chat shows a card again; the grant is gone after the session is discarded by an edit.
- **Size:** M
- **Depends on:** C-A3c; decision C-D2, option (b) (DESIGN.md section 10, decision 7)

### Acceptance

#### C-V1 Daily-loop acceptance pass

- **What:** One written checklist, run by a person on a packaged macOS build. Windows and Linux passes are cut from this step. The lines: first launch and onboarding; add a key and see it tested; pick a model; send; attach; dictate; approve a tool; deny a tool; delete a thread; restart the app; confirm history and memory are still there; start and pause a background task. Each line names the spec that covers it and the wave it belongs to. A line that depends on saved data reads "blocked by storage (A6)" until that step has landed; it is not marked failed. Anything that fails becomes an issue, not a quiet fix. There are three passes:
  1. At the acceptance of M1, on the first pre-release (step A16a): the wave 1 lines, which are first launch and onboarding, pick a model, send, dictate and delete a thread, and history after a restart once A6 has landed.
  2. At the acceptance of M2: the wave 2 lines, which are the key test, attach, approve a tool, deny a tool, and memory after a restart.
  3. In M4: the wave 3 line, start and pause a background task (C-A6), and the whole list once more. If wave 3 is cut, that line is struck and the third pass repeats the rest.

  The step is complete with the third pass. That is why DESIGN.md section 8 places it in M4.
- **Reuse:** the specs added in the steps above; the gates in `AGENTS.md` section 4.
- **Files:** one checklist file under `docs/guides/`; no code.
- **Done when:** at each of the three passes the checklist is filled in for macOS, with a pass, an issue link, or "blocked by storage" on every line that belongs to that pass. This needs a person.
- **Size:** S
- **Depends on:** the steps of the wave being accepted; A6 for the restart lines; A16a for the build of the first pass

## Review findings and how each was resolved

The review's verdict was "sound with fixes". It held 2 blockers, 8 majors, 10 minors, 11 missing steps, 10 items marked oversized or unneeded, and 9 size corrections. All are listed. Nothing was dropped.

**Blockers and majors**

| # | Severity | Finding | What the design now does |
| :-- | :--- | :--- | :--- |
| P1 | blocker | The continuation turn will not find the pending approval: the saved session is discarded on every turn after the first. | Added step **C-A0** before C-A1. Its first task is the failing two-turn spec. C-A1 depends on it. |
| P2 | blocker | The Assistant can approve its own tool calls: the card answer has no caller check, and the screen act tool was allowed on chat. | Changed **C-A1**: an answer is refused unless the owner is present in person, proven for five kinds of caller with the person-only check that step E4b builds (DESIGN.md 6.6). C-A1 depends on E4b, so no caller case is left open inside the step. Changed **C-A3c**: chat is on a never list that options cannot widen, and approval cards are refused on any screen. The review placed the check in the conversation and in the chat handlers; the code shows the chat screen is not an owner surface, so the step makes the check at the chat handlers, where the owner's press can be told from a turn's, and marks the chat screen as an owner surface so that the conversation makes the check too. |
| P3 | major | The approval lifecycle was not designed: typing instead of answering, several requests in one reply, the automatic-approval cap, "once per chat per app". | Changed **C-A1** (lifecycle item and done-when lines). "Allow for this chat" moved to the new step **C-A1a**, wave 3, built only if the owner chooses it. |
| P5 | major | The tool belt step was not medium; it changes the operating layer, acts on the one view a person is looking at, and puts an approval tool on nearly every turn. | Split into **C-A3a** (S), **C-A3b** (M), **C-A3c** (M). The list starts at Settings and Calculator. The belt is attached only for models with the Tools ability. Added **C-A3d**, the measurement. Proofs run in the integration host with the real call filter. Reading does not open an app. |
| P7 | major | The lease broker does not do what the attach step assumed, and there is no seam to choose a native or an in-app picker. | **Replaced for DESIGN.md 6.9.** The pick-file control is workstream B's step B13, and B13 moves content, not paths. **C-C2** was rewritten: chat stores the picked content and the turn reads it from the store; no lease is granted, so the lease's shape no longer matters. The review's point that the pipeline must check custody is kept for disk paths that still arrive, with the access scope set in the spec. The review's fix "use the in-app picker everywhere" is not applied: C builds no picker. |
| P8 | major | Wave order contradicted the design's own risk ("Forget must work before this ships"), and automatic capture had four unplanned effects. | **C-A4 moved to wave 2**, with C-A5. Changed C-A4: a cap, leaving out the current thread, forgetting a thread on delete, the call made after the reply is saved and not awaited, recalled text as quoted data. The Memory screen's own Forget is workstream D's step D9, in the same milestone; D9 also adds the delete to the in-memory graph (DESIGN.md 6.9). |
| P9 | major | Several done-when lines could not be proven in a single package's specs. | Added step **C-A0a**, the integration host. The done-when lines of C-A1, C-A3b, C-A3c, C-A4 and C-C2 name it. |
| P10 | major | "Chat only" is untrue unless enforced; the parser will not read the other tools; the bridge only makes sense where the person is signed in. | Split into **C-A7a** (S, wave 1), **C-A7b** and **C-A7c** (M each, wave 3). Each profile disables the tool's own tools, settings and MCP servers and runs in an empty folder. A configuration switch turns command-line providers off on a shared box. The label is "Text only, no attachments". |
| P11 | major | There is no import path in the product to hook, and a tool that creates a specialist already exists. | Changed **C-A8** for DESIGN.md 6.9: workstream G owns the one import. C-A8 is now the Assistant's side only, size S. The review's alternative, one tool that reads a `SKILL.md`, is **not accepted**: it would be a second import. |
| P12 | major | The vector index is one object for every brain with one scope key, and stored vectors do not say what made them. | Changed **C-A5**: entries keyed by brain, maker id stored with each vector, no graph rebuild. Filling the index again after a restart, in the background and not in activation, is workstream A's step A8, which lands after C-A5 and D9. The Memory screen part of the old step is removed **for DESIGN.md 6.9** (workstream D binds that screen). |

**Minors**

| # | Finding | What the design now does |
| :-- | :--- | :--- |
| P4 | "One approval mechanism" is not what the repository will have; deleting the gate removes its three checks; a spec helper uses the policy grain. | C-A1 says plainly that two mechanisms remain and which is used when. Designer's call: the gate's checks protect nothing today and go with it; the helper and the feature file are deleted in the same change. |
| P6 | The belt step depended only on two steps, but it is the owner's decision in code. | C-A3b and C-A3c are gated on owner decisions C-D1 and C-D2. C-A3a is not gated. |
| P13 | Resume after restart lacks the request; the watchdog reminder adds nothing. | Changed C-A6: the request is stored in run state, live run ids are tracked, the reminder is cut. |
| P14 | The Connections handler most likely never reached the contract. | Changed C-S4: first task is a spec that offers are listed; resolve by the contract's default type; Connect hidden. |
| P15 | "List models" does not test a key on every provider. | Changed C-S3: a per-provider probe table with a request that fails on a bad key, a timeout, and "Saved, not verified" when offline. |
| P16 | The Usage deletion missed tests and the API description. | Changed C-S5: both are in the files list and the done-when. |
| P17 | Sidebar labels will promise deleted content; one flag is named in another package's spec. | Changed C-S1: labels renamed to what remains. The spec at `software/google/drive/Specs/google-drive-storage.feature.cs` was checked while writing: the match is a generated class name, not the flag. |
| P18 | The Flutter scroll control is stateless and the timeline key is constant. | Changed C-C4: stateful control, thread id in the key. Still S. |
| P19 | Two claims were wider than the steps: the address search, and "a recorded approve or deny outcome". | C-S6's search is scoped to the Settings package and the literals in the cluster options are handed to workstream F (step F16). The Approach now says the outcome is kept in the transcript only. |
| P20 | Windows and Linux passes are not small; restart lines depend on storage owned elsewhere. | Changed C-V1: macOS only; restart lines read "blocked by storage". |

**Missing steps**

| # | Missing step | Where it is now |
| :-- | :--- | :--- |
| M1 | Prove and fix session reuse before the approval loop. | New step **C-A0**. |
| M2 | Owner-present gate on approval answers and on the attach lease; the screen act tool never touches approval controls. | **C-A1** item 2 and **C-A3c**. For attach there is no lease any more: **C-C2** item 5 relies on B13, which accepts a file only from the session that pressed. Widened by DESIGN.md 6.6 to the controls on its final list: the pairing window and pairing, scope and revoke, import consent, the secret prompt, an export with vault secrets, the backup target, deleting a backup held on another machine, and a shelf. A restore has no control in the app. |
| M3 | Approval card lifecycle. | **C-A1** item 4 and its done-when lines. |
| M4 | An integration host that loads the five packages with the real access filter. | New step **C-A0a**. |
| M5 | Memory hygiene for automatic capture. | **C-A4** items 4 to 7. |
| M6 | Key the vector index by brain and record the maker of each vector. | **C-A5** items 2 and 3. |
| M7 | Hardening of the command-line bridges. | **C-A7a** items 5 and 6 for the bridge that exists; **C-A7b**, **C-A7c** for the new ones. |
| M8 | A measurement on the cluster's default model; gate the belt on the Tools ability. | New step **C-A3d**; the ability gate is in **C-A7a** and **C-A3a**. |
| M9 | Decide the lease shape with the owner of the lease code. | **No longer needed.** With B13 (DESIGN.md 6.9) an attachment is content the kernel holds, and no lease is granted for it. The lease code is not changed by this workstream. |
| M10 | Store the request that started a background run. | **C-A6**. |
| M11 | Clean up tests and the API description that name the Usage app. | **C-S5**. |

**Oversized or unneeded**

| # | Item | Outcome |
| :-- | :--- | :--- |
| O1 | Skill import in C. | Cut. C-A8 keeps only the Assistant's side (DESIGN.md 6.9). |
| O2 | The watchdog reminder in C-A6. | Cut. |
| O3 | The native file dialog branch in C-C2. | Cut from C. The control, on every platform, is workstream B's step B13 (DESIGN.md 6.9). |
| O4 | "Allow for this chat" inside C-A1. | Cut from C-A1. It is C-A1a, wave 3, owner's choice. |
| O5 | Chat and Memory on the default screen tool list. | Cut. The list starts at Settings and Calculator. |
| O6 | A Codex bridge in the same step as Claude Code. | Split into C-A7b and C-A7c. |
| O7 | Binding Connect in C-S4. | Cut. Connect is hidden. |
| O8 | The graph rebuild in C-A5. | Cut. |
| O9 | Adding an intent to the model picker control in C-C1. | Cut. C-C1 makes no wire change. |
| O10 | Windows and Linux passes in C-V1. | Cut. |

**Size corrections**

| # | Correction | Applied |
| :-- | :--- | :--- |
| Z1 | C-A1 from M to L. | L. The session fix the reviewer counted inside it is now C-A0 (M). |
| Z2 | The belt step from M to L, split in three. | C-A3a S, C-A3b M, C-A3c M, plus C-A3d S. |
| Z3 | C-C2 is M only without the native branch. | M; neither the picker nor a lease change is in C. |
| Z4 | The subscription step split. | C-A7a S, C-A7b M, C-A7c M. |
| Z5 | C-A8 from S to M, or cut. | S, because the import left for workstream G. |
| Z6 | C-A4 stays M but moves to wave 2. | M, wave 2. |
| Z7 | C-A6 stays M with the reminder cut and the request stored. | M. |
| Z8 | C-V1 is S for macOS only. | S, macOS only. |
| Z9 | The total is nearer 7 to 9 agent-weeks than 5 to 7. | Stated at the top of the Steps section. Two steps were added after the review (C-A5a for DESIGN.md 6.9, C-A1a as the owner's option), so the upper figure is the safer one. The second pass added two more (C-S1a and C-A9), which the figure does not include. |

**Changes made only because of DESIGN.md section 6**

| Section | Change |
| :--- | :--- |
| 6.2 | C-A5 keys the memory index by brain and uses the unique brain id of step E2, which is in M1. No memory rows are moved. |
| 6.6 | C-A1's gate is "owner in person", decided by the check of step E4b. C-S1a makes the same check in the secret prompt's handlers. C-A3c refuses approval cards, secret fields, and the controls on the final person-only list, on a never list and by a person-only mark. C-S1 defines the mark for rows added to Settings and names the rows that carry it. The mark and the never list are never the check. |
| 6.8 | A Hidden screen resolves as not loaded (step D1a), so the screen tools cannot reach it. |
| 6.9 | C-C2 uses workstream B's pick-file control and was rewritten around content references. C-A8 builds no import. The Memory screen work left C-A5 for workstream D, and the index rebuild is workstream A's step A8. C-A5a was added, because the default embedding model is C's. C-S1 defines the pane structure that A, B, D, E, F and H use; B makes its own small edits in the package and this lane reviews them. The order in the memory file is C-A4, C-A5, D9, A8, G2a. The copy scanner is B11's and the list of untrue claims is D4's (C-S6). The "Worked" button of workstream G waits for C wave 2. The vault label is decided in C-S1 and used by B8. The Storage pane is C's, and A's and H's row edits there are reviewed by this lane. C-A4's two edits in the calls and notes packages follow D5 and D10. |
| 6.10 | C-S5 deletes the Usage app and its meter. Use of the cluster, counted per device, is workstream F's. |
| 6.12 | No control in Settings starts a restore. Restore is an offline command (step A12), so no row carries the mark for it. |
| Section 3 | A desktop app attached to a kernel on another machine is a non-goal. C-C2 holds no line for it. |
| Section 15 | C-A9 was added: a chat longer than the model's context size is trimmed, or the person is told. |

## Decisions for the owner

Only this workstream's questions. The last column is the matching decision in DESIGN.md section 10, which numbers them 1 to 12. Approving the design accepts the recommendations there. Two questions of the earlier draft, C-D5 and C-D8, are settled and are listed under the table; the other numbers are kept.

| # | Question | Options | Recommendation | Section 10 |
| :-- | :--- | :--- | :--- | :--- |
| C-D1 | How does the Assistant reach apps by default? | (a) Screen tools in process: it reads and presses on listed screens, with approval for every press, under the person-only rule. (b) A hand-written tool contributor per app. (c) Screen tools and a raw "call any neuron" tool. | (a), with contributors kept for typed high-value actions. Not (c). Gates C-A3b and C-A3c. | 7 |
| C-D2 | How often does the Assistant ask before it presses something? | (a) Every press. (b) Once per chat per app, always asking for Settings. (c) Never. | (a) is what wave 2 builds whatever is chosen. (b) is step C-A1a in wave 3. Not (c). | 7 |
| C-D3 | Is every reply in a private thread remembered automatically? | (a) Yes, with a cap, "forget this thread", and a "remember that" tool. (b) Only when the person or the Assistant says so. | (a). It changes what the product keeps about a person, and once it is on, every turn in a private thread gets a memory block in its prompt. So it is the owner's call. | 7 |
| C-D4 | May the dead parts be deleted? | About 19 settings toggles that do nothing, Reset Cache and Delete Account, the Usage app and its meter, the unused approval gate. (a) Delete all. (b) Keep visible but disabled. (c) Pick some to build. | (a). A control comes back when it has a backend. "Ask before destructive tool actions" and "Require 2FA" promise protection that does not exist. | 5 |
| C-D6 | Vendor subscriptions: is text only acceptable, which vendors, and have their terms been checked? | (a) Honest picker now (C-A7a); Claude Code and Codex bridges in wave 3, text only; Gemini entries removed. (b) Honest picker only; no new bridges this iteration. (c) Also give subscription models tools through the MCP endpoint. | (a), text only and offered only on the signed-in person's own machine, with a check of each vendor's terms for using a subscription tool as a backend before the product goes beyond the team. (c) needs an access design for that endpoint first. Goes ahead as recommended unless the owner objects. | 12 |
| C-D7 | How does the default embedding model, about 330 MB, reach a machine? | (a) Downloaded on first use, with word overlap until it arrives. (b) Offered at onboarding and in Settings, fetched only on consent. (c) Packed inside every release. | (a). (c) is a packaging change in workstream A's lane and grows every download. Goes ahead as recommended unless the owner objects. | 12 |

Settled, and no longer questions:

- **C-D5, what of this workstream is in the first preview.** DESIGN.md section 8 places wave 1 in M1, and the pre-release at the end of M1 (step A16a) is the preview. Whether that pre-release is the preview is decision 2, which is not specific to this workstream.
- **C-D8, what "skills" means in this iteration.** DESIGN.md 6.7 and 6.9 settle it: a skill is instruction text, imported by workstream G's one pipeline and shown to the Assistant as a specialist (C-A8). The C# script skill runtime is not rebuilt.

## Calls the designer made

The owner should know these. None needs an answer unless it is wrong. Calls made while merging the review are marked *(merge)*. Calls made in the second reconciliation pass are marked *(second pass)*.

- No framework change anywhere. The shared cause behind the memory failure is avoided with a direct typed contract call.
- Memory is written by a direct call to the memory contract, not through a link between neurons. Routing through the brain graph is left to workstream G.
- Screen tools replace the two raw neuron tool functions, which are deleted. The raw call stays on the MCP endpoint for outside clients; that endpoint's security is workstream E's, and a caller there is an agent, not the person (step E4b).
- Two approval mechanisms remain, not one: chat tool approvals and the confirmation inbox. The unused third is deleted with its three checks, which nothing calls. *(merge)*
- The first version of approval is "Allow once" only. *(merge)*
- The owner-in-person check for an approval answer is the one step E4b builds. It is made at the chat screen's handlers first, because the chat screen is not an owner surface today and a press looks like a turn once it has passed it. The chat screen is then marked as an owner surface, so the conversation can make the check too; E's lane reviews that edit with E4b. *(merge)*
- The tool limit stays at twelve. Up to three slots are fixed. A greeting gets no tools. A model without the Tools ability gets none.
- The screen tool list starts at Settings and Calculator, for reading as well as acting. Reading was unrestricted in the first design; it is limited here so that a pairing code or another app's content is never read by default, and so that reading never opens an app. *(merge)*
- A never list that no option can widen holds chat, the confirmation inbox, the secret prompt, Mesh Devices, the marketplace and onboarding. *(merge)*
- The person-only mark on a Settings row is a reserved key prefix, so no wire type changes. *(merge)*
- The mark and the never list keep the screen tool away and are never the person-only check. The check is the one of step E4b, called in the handler. *(second pass)*
- The secret prompt's check (C-S1a) is made in the two handlers that take and save the value. The handlers that only open, prepare or name the prompt stay as they are: the Settings screen calls one of them for a rotation, and none carries a secret. *(second pass)*
- A long chat is trimmed by whole exchanges, oldest first, from an estimate of size. No tokenizer is added, and the thread the person sees is not changed. *(second pass)*
- In the Storage pane the pgAdmin row and the SQLite import row are removed with the other controls that only print a message. No other workstream file claims them. *(second pass)*
- Background steps get no tool that needs approval, because nobody is there to approve.
- An attachment is kept as content in the store the conversation already uses, and the turn reads it from there. No folder lease is granted for it. *(merge, for DESIGN.md 6.9)*
- C adds no picker and no Flutter plugin. A desktop app attached to a kernel on another machine is not supported in this iteration, and no step here proves attach in that arrangement. *(merge)*
- The stored episode includes the user's prompt, not only the start of the reply.
- Episodes are stored under the thread's own memory scope and never under a pack scope. What leaves a machine is workstream G's export, which the person reviews.
- The stable fallback for recall is word overlap over the stored records. The process-random hash may be fixed or removed; the builder chooses. *(merge)*
- The default embedding model is the one the repository already declares. No new model is chosen. It is downloaded on first use, and word overlap answers until it has arrived. *(merge)*
- Background tasks resume on the first read of the index after a restart. No reminder.
- Command-line providers are offered only where the kernel runs on the signed-in person's own machine, by a configuration switch. *(merge)*
- Vault labels say "Vault". There is no PIN field. C-S1 decides the label and workstream B's step B8 uses it.
- The Save control is added once in the shared Flutter text box.
- Cross-package proofs live in the integration host; single-package proofs stay in `Specs/`. *(merge)*

## Risks

- **Nothing was built or run.** Every defect is derived from code paths, so every step starts by reproducing it. The agent framework's approval behaviour was read from its documentation, not executed. C-A1 may grow if an approval response needs more state than the stream event carries.
- **The session fix is delicate.** If the fingerprint is built from text that chat and the pipeline hold differently, the session is dropped silently again and approvals fail with no error. C-A0's spec must fail loudly on a dropped session.
- **The owner-in-person check sits on a subtle seam.** A press by the owner and a call by a turn look alike once they have passed the chat screen. If the check is put in the wrong place, either the owner cannot approve or the Assistant can. C-A1's five-caller proof exists for this.
- **The ruling on presence is ahead of the code.** DESIGN.md 6.6 says a process on the loopback address is an agent. The code today gives such a process a person's caller when loopback agents are trusted and the posture is Open (`os/IntoChat.OS/Custody/Identity/Edge/EdgeProofs.cs:51-73`), and the MCP endpoint accepts that proof as a presence session (`os/IntoChat.Kernel/Mcp/Tools/LocalBrainToolAuth.cs:40-49`). Until step E4b lands, no check this workstream can call tells that agent from the person. C-A1 therefore depends on E4b. If E4b slips, C-A1 and C-S1a slip with it; neither is merged with that line left out. The caller test behind the existing person-only attribute also answers yes for a kernel caller (`sdk/IntoChat.Sdk.Identity/Access/Caller.cs:75-80`). A handler that relies on the attribute alone therefore does not refuse a background step, which is one reason C-A1 and C-S1a call E4b's check in the handler.
- **One view per brain.** Screens are keyed `main` per brain. A press by the Assistant moves the person's own window on every attached device. The approval card is the only guard.
- **An approval tool on nearly every turn.** After the framework's automatic-approval cap, requests can surface for tools that need none. C-A1 hides those; if that is wrong, people see cards for harmless calls.
- **Small local models may use the screen tools clumsily.** The card, the list and the existing refusals are the net. The read output must stay capped or it eats a small model's context. C-A3d measures it.
- **Screens that are still fake mislead once the Assistant can act on them.** The list has to follow workstream D, and the app product briefs once the owner approves them (DESIGN.md section 15): where the briefs hide a screen that D's table shows, the screen tool list follows the briefs.
- **Command-line bridges.** Argument names were not checked against current versions. A packaged app does not inherit the shell's search path. Vendor terms may forbid this use.
- **Automatic capture stores an excerpt of every private exchange.** It adds noise to recall without an embedding model. The cap and "forget this thread" ship with it; the Memory screen's Forget is another workstream's step.
- **Recalled text can carry instructions.** Quoting it lowers the risk and does not remove it.
- **The embedding model.** About 330 MB. The provider and the downloader use different folders today. Until C-A5a lands, "semantic" recall is word overlap, and the product must say so. After it lands the download starts on first use with no press, which matters on a metered link; the Settings row shows it, and the owner can object under decision 12.
- **Orleans-serialized types change**: removed settings fields, one field on the turn request, fields on the memory draft and query, fields in run state. Ids must be reserved and never reused, or saved state will not load.
- **Wire changes** (the scroll flag) need the generator check and a client that tolerates the old shape.
- **If grain state is not saved on packaged desktops** (step A6), history, memory, pending approvals and task checkpoints all vanish on restart, and several done-when lines cannot be shown on a real build.
- **C-S4 may find that most connectors have nothing to list.** The honest result is then a nearly empty pane.
- **Files in other lanes.** C-C3, C-C4 and C-S2 touch `ui/` and `sdk/IntoChat.Sdk.UI`, which are workstream B's. C-A3b touches `os/`, which is workstream A's. C-A4 item 8 touches `software/intochat/calls/Internal/CallsScreen.cs` and `software/intochat/notes/Internal/NotesRecorder.cs`, which are workstream D's; C makes those two edits after D5 and D10, and D's lane reviews them. Each needs that lane's review.
- **Other lanes edit C's files.** Each such change is made by its own workstream on top of C's latest wave and reviewed by this lane: B in B1a, B6, B7 and B8; A in A6a, A12 and A13; D in D2 and D2a; E in E2, E3, E7, E9 and E12; F in F6, F8, F10, F11a, F12a, F14 and F15; G in G1, G3 and G8, and in G9 if it is built; H in H3. The files of the assistant and settings packages that F's steps and E9 edit are `software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs`, `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs`, `software/intochat/assistant/Internal/ModelRegistry.cs`, `software/intochat/assistant/Internal/ModelFabric.cs`, `software/intochat/assistant/Internal/TurnPipeline.cs`, `software/intochat/assistant/AssistantSoftware.cs`, `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs`, `software/intochat/settings/Internal/Panes/OnboardingScreen.cs` and `software/intochat/settings/Internal/Panes/OnboardingViewBuilder.cs`. C-S3, C-S6, C-A1, C-A5a, C-A7a and C-A9 edit some of the same files. A change that comes later is rebased on the earlier one; it is not merged around it.
- **One file, four editors.** `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` is edited in this order: D2 (M1), C-S1 (M1), C-S1a (M2), B8 pull request 2 (M2). C-S1 decides the label "Vault"; B8 uses it.
- **The secret prompt is not the only place a secret is written.** The ruling puts the handler check in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`, and C-S1a applies it there. The code shows two more handlers in the Settings package that write a secret from a typed value: the rotate handler at `software/intochat/settings/Internal/SettingsScreen.cs:358-372` and the provider key save at `software/intochat/settings/Internal/Panes/AiProvidersScreen.cs:1376`. Both fields are secret fields, which the screen tool refuses (C-A3c). Both writes go through the vault's own rule (`os/IntoChat.OS/Custody/Identity/Vault/VaultPolicy.cs:72-73`), which uses the caller test behind the person-only attribute. Whether E4b's change to that test also closes these two paths is a question for E4b's audit of the attribute's uses. It is raised there; no step in this file answers it.
- **The context size is read per model, not per route.** The ruling speaks of the route's context size. The code shows the turn path never resolves a route: it asks the client factory for a client and gets back a model id (`software/intochat/assistant/Internal/TurnPipeline.cs:149`; `software/intochat/assistant/Internal/Providers/ProviderHttpClients.cs:67-74`). The route record that carries a context value (`sdk/IntoChat.Sdk.AI/Registry/IModelRegistry.cs:74-82`) is filled by a registry method the turn path does not call, and that method uses 32,768 when a model card has no value (`software/intochat/assistant/Internal/ModelRegistry.cs:157`, `:180`, `:225`). C-A9 therefore reads the value by model id from the table of step F6. If that table gives a cluster model a size other than the one its server was started with, C-A9 trims to the wrong size. The estimate is a count from characters, so the reserve has to be generous.
- **Attach waits for B13.** If B13 slips, attach slips with it. Workstream B's file says B13 can be built early if C asks.
- **The memory file has many editors.** Five steps from four workstreams edit `software/intochat/memory/Internal/BrainMemory.cs`. DESIGN.md 6.9 fixes the order: C-A4, C-A5, D9, A8, G2a. A step that is ready out of turn waits or rebases on the ones before it.
- **Scope.** The steps fit only if the wave split is kept. Wave 3 is the part to cut (DESIGN.md section 9, item 6).
- **C-S6 is in M1 and the scanner is in M2.** C-S6 does not depend on step B11. Its M1 proof is a search for the strings on D4's list, with the output in the pull request. The scanner check arrives in M2, when step D4a runs D's list through B11's scanner. Nobody writes a second scanner, and the step is not moved.
- **C-V1 is placed in M4.** DESIGN.md section 8 lists it there because its last pass is there. Its first two passes still run at the acceptance of M1 and of M2.
- **Identity before saved data.** C-A5 relies on step E2 landing in M1, before the first build that keeps data. If E2 slips behind A6, preview data may be reset (DESIGN.md 6.2), and that includes memory a preview build kept under the shared brain id.
- **Vector rows in a supplied Postgres.** Where a home supplies its own Postgres connection, the vector store writes the scope key into its rows (`software/intochat/memory/Internal/PgVectorHybridStore.cs:52-75`). After C-A5 changes the key, rows written under `owner` are not matched until step A8 fills the index again.
- **What a backup carries.** Attached files sit in the content store and episodes in grain state, and both are in a backup archive (DESIGN.md 6.12). Nothing in this workstream changes that; the owner should know it before automatic capture (decision C-D3) is switched on.
- **The private cloud repository.** No step here waits for it (DESIGN.md 6.13). No type in `sdk/IntoChat.Sdk.Cloud` or `sdk/IntoChat.Sdk.Connectors` is deleted or changed. C-S5 removes the kernel's own `/compute` route (`software/intochat/ui/Internal/Shell/Shared/WorkspaceProjectionEndpoints.cs:30-31`). Whether anything in the cloud repository calls that route waits for the cloud owner and does not block the step.

## Needs from other workstreams

Each row names the step on the other side. Milestones are those of DESIGN.md section 8.

| From | What C needs | For |
| :--- | :--- | :--- |
| A | Saved grain state on every launch path (A6, M1). | The restart lines of C-A1, C-A5, C-A6 and C-V1. |
| A | The one home folder (A7, M1). | C-A5a's model folder. |
| A | The true storage status text through a contract (A6a, M1), and A's own row edits in the Storage pane: the status, and the backup row of A12 with the sentence that a restore is a move and not a copy, and the command to run. | C-S1 item 9. This lane reviews the edits. |
| A | The first pre-release (A16a, end of M1). | The build for C-V1's first pass. |
| A | A review of the dispatcher change under `os/` by A's lane. There is no step on A's side. | C-A3b. |
| A | Step A8 lands after C-A4, C-A5 and D9, in the same memory file, and fills the index again after a restart. | Order (DESIGN.md 6.9); vector hits after a restart. |
| A | Step A15 takes this workstream's document corrections: one app calls another through a typed contract and not through an emitted signal; the Assistant reaches apps through three fixed tools and an allowed list of screens; two approval mechanisms remain. | DESIGN.md 6.9, documents. |
| B | The pick-file control (B13, M2): its record on the chat composer, the result with name, size and a content reference, and the SDK call that opens a reference. Its size limit must be settable by the screen. | C-C2; the file dialog line of C-A3c. |
| B | Appearance settings that reach Flutter (B6, M1), so the setting-update tool has a visible effect. The function that turns neutral tokens into words (B7, M2), for the screen read tool. Token-correct styling for the Save control and the approval card. Review of the Flutter and SDK files C touches. | C-A1's hand check, C-A3b, C-S2, C-C3, C-C4. |
| B | The copy scanner (B11, M2), through which step D4a runs D's list. | The check of C-S6 after M1. C-S6 does not wait for it. |
| B | B8 pull request 2 edits the vault screen after C-S1 and C-S1a, changes only the frame and Cancel, and uses the label "Vault". | The order of edits in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs`. |
| D | The readiness property (D1) and the refusal of a Hidden screen by every opener (D1a). The list of untrue claims (D4, M1). The Memory screen bound, with a delete added to the in-memory graph and a Refresh command (D9), after C-A5 in the memory file. Tasks (D6), Files (D7) and Memory (D9) bound before they join the screen tool list. Step D14 compares its list of dead settings keys with the list in C-S1's pull request. Rows added to Settings go through the pane structure of C-S1. Step D2 makes its edit in `software/intochat/settings/Internal/SecureVaultWindowScreen.cs` before C-S1. Steps D5 and D10 land before C-A4's two edits in the calls and notes packages, and D's lane reviews those edits. | C-S6, C-A3b, C-A3c, C-A4, C-S1, C-S1a. |
| E | The unique brain id (E2, M1). No migration of memory rows is asked for, because E2 lands before the first build that keeps data. | C-A5. |
| E | The person-only check (E4b, M2): one check that tells a caller who holds the presence token from a process on the loopback address. E4b also makes the existing person-only attribute require the presence token. | C-A1, C-A1a, C-S1a; DESIGN.md 6.6. |
| E | The same check inside the handlers that open a pairing window and confirm a pairing (E7) and change or revoke a peer's scopes (E8), and the person-only mark of C-S1 on any such row added to Settings. Review, together with E4b, of the edit that marks the chat screen as an owner surface. | C-A3c, C-A1. |
| E | Security of the MCP endpoint (E4a, E4b), before any vendor tool is connected to it. | Decision C-D6, option (c), which is not the recommended one. |
| F | The bench tool and result format (F1, F2, M1), and a person with shell access to the cluster for one measurement. | C-A3d. |
| F | The switch that turns command-line providers off, set in the cluster's site configuration (F18). Neutral defaults in the cluster options (F16). The cluster card (F14) with use per device (F13), added through C-S1's pane structure. One model table, so that the picker lists what the cluster serves, with the context size of each model (F6, M1). | C-A7a, C-S6, C-S5, C-A9. |
| G | The one import pipeline (G7) calls the agent directory to upsert and delete a specialist. Its consent handler calls the check of step E4b. | C-A8, DESIGN.md 6.6. |
| G | Step G1 owns two edits in C's folder. The first takes prompt text out of the Knowledge layer, at `software/intochat/assistant/Internal/Context/MemoryContextProvider.cs:128-143`; C-A4 edits lines 98 to 108 of that file and leaves G's block alone. The second removes the per-turn decision-gate call at `software/intochat/assistant/Internal/TurnPipeline.cs:93-126`; it is made after C wave 2 and reviewed by this lane (DESIGN.md section 10, decision 7). G's later edits to those two files and to `software/intochat/chat/Internal/ChatScreen.cs`, including the "Worked" button (G3), also come after C wave 2. G2a edits the memory file last. | Order only. |
| H | H's backup row in the Storage pane (H3), added by H through the pane structure. | C-S1 item 9. This lane reviews it. |

**What the other workstream files ask of C**

These were read from the sibling files in this folder. Each is met by a step above, or is an edit that another lane makes in C's files and this lane reviews. Rows changed in the second pass follow the rulings R17 to R48 and not the sibling's text at that moment, because the sibling files were being edited under the same rulings.

| From | What is asked | Where it is met |
| :--- | :--- | :--- |
| A | Land C-A4 before A8. Own the default embedding model and a stable fallback. | C-A4, C-A5, C-A5a. |
| A | Three string edits in `software/intochat/settings/Internal/Panes/GeneralSettingsScreen.cs` (A13) and the backup passphrase row (A12), made through the pane structure. The Storage pane, once the true storage status exists. A decision on two open pull requests that touch memory, with step A5. | C-S1's pane structure. C owns the Storage pane (C-S1 item 9). A supplies the storage status text through a contract (A6a) and makes its own row edits, and this lane reviews them. C has no step that words the storage status. |
| B | One line in `software/intochat/chat/Internal/ChatScreen.cs` for a shortcut token (B1a) and the chat header text (B8). The Appearance pane rows (B6). The keyboard pane strings and the companion pane strings (B7). The vault screen changes (B8). Removal of the state-only "Minimize to Tray" toggle. | B makes these edits in B1a, B6, B7 and B8 and this lane reviews them (DESIGN.md 6.9). C has no step for them. C-S1 keeps the companion pane and deletes that toggle. In the vault screen, B8 pull request 2 changes the frame and Cancel only, after C-S1 and C-S1a, and uses the label "Vault". The handler check there is C-S1a. |
| B | The screen read tool returns words, not tokens. The screen tools do not act on a control that carries a file dialog, or on the vault prompt. | C-A3b, C-A3c. |
| D | Delete the Usage app and repoint its two buttons. | C-S5. |
| D | Agreement on the Settings row that opened Mesh Devices (D2a). Onboarding and the vault sheet stay unlisted by the existing `Headless` flag without being Hidden, so they still open (DESIGN.md 6.8). | This lane reviews D2a. There is no C step. |
| D | The untrue statements in C's files that are on D4's list. | C-S6. |
| D | The approval loop before any connector write tool is made real. The person-only rule for the screen tool, which D6a relies on. The order on the memory file. How contributed settings rows are shown, and one list of dead settings keys. | C-A1, C-A3c, DESIGN.md 6.9 for the order, C-S1. |
| E | The pane structure for three rows: the display-name ask in onboarding (E2, M1), the invite row (E7), hiding Allow-LAN (E12). The person-only mark, so that the screen tool is refused on pairing, scope and revoke controls. Agreement to delete the optional blob-source parameter in `software/intochat/assistant/Internal/Provisioning/ResumableCasDownloader.cs` (E3). The approval loop as the guard for a tool that runs shell commands. The handler check of the secret prompt, which E4b leaves to this package. Review of E9's edits in the assistant package. | C-S1 and C-A3c. C-S1a makes the secret prompt's check. E9 makes its own edits on top of C's latest wave and this lane reviews them. E makes the downloader edit after C-A5a, which edits the same file, and this lane reviews it. C-A1 and C-A2 guard a tool only when its descriptor sets the approval flag; a search of `software/intochat/assistant/Internal/Tools/` found no tool that runs shell commands, and one added later must set the flag. |
| F | Review of F's edits in the assistant and settings packages, in steps F6, F8, F10, F11a, F12a, F14 and F15. Agreement on the busy sentence of F12a as chat shows it. The Usage app deleted (C-S5), the neutral example address (C-S6), the pane structure for the cluster card (C-S1). A long chat trimmed to the context size of the model that answers. | F makes each of those edits on top of C's latest wave and this lane reviews it; Risks lists the files. C-S5, C-S6, C-S1. C-A9, with the context size of each model from F6. |
| G | The episode path with: a write that cannot fail or delay a reply, a capped body, a minimum score and a small limit in the prompt, one episode per call and none when other people are on it, a retention cap, the transcript reference kept reachable, and the owner told that prompts change. | C-A4 and decision C-D3. |
| G | The stable fallback for recall. The brain key in the index. | C-A5. |
| G | Confirmation that the Flutter message bubble draws the actions slot on assistant replies, for the "Worked" button. | Not C's to answer, and C has no step for it. The Chat fixture of workstream B's step B1 shows whether the bubble draws the slot. If it does not, B adds it in B7, and G3 depends on that. |
| H | The pane structure, and the Storage pane for H's backup row. The person-only mark on the rows that choose where backups go and that delete a backup held on another machine. The rule for an action that carries a secret without storing it. The integration host and the screen tool's refusal, for H's own refusal scenario. | C-S1, C-A0a, C-A3c. H adds its backup row itself (H3) and this lane reviews it. "Back up now", listing, checking and the daily switch carry no mark. There is no restore row: the backup row shows the sentence that a restore is a move and not a copy, and the command to run. C-A0a offers four kinds of caller; H refers to them without a number. |

## Changes in the reconciliation pass

**First pass**

This pass followed the rulings made after the builder check and the consistency check of the first draft. The rulings are numbered R1 to R16 and are written into DESIGN.md sections 6, 8 and 10; the matching section is given where there is one. "Report" means the consistency report and "check" means the builder check.

| Change in this file | Behind it |
| :--- | :--- |
| C-A1 item 2, its done-when lines and its "Depends on": the check is the one from step E4b, C-A1 depends on E4b, the line for an agent on the MCP endpoint is an ordinary line, and marking the chat screen as an owner surface is part of the step and no longer conditional. The P2 row, the matching "Calls" bullet and the Approach paragraph say the same. | R1 (DESIGN.md 6.6); report 1.7, 2.12, 4.4; check 1. |
| C-A0a offers a fourth caller, a local process without the presence token. Fact 28 added. A risk added that states where the code differs from the ruling. | R1; check 1. |
| C-S1 item 8 and C-A3c: the person-only list now also names revoking, starting a restore and publishing to a shelf, and the handlers are named by step (E7, E8, G7, A12 and H, G11). C-A1a uses the same check. | R1 (DESIGN.md 6.6). |
| C-C2: item 6 and the by-hand line for a kernel on another machine are dropped. One "Calls" bullet is reworded and one "Not in scope" line added. | R9 (DESIGN.md section 3); report 2.12, 3.14. |
| "Not in scope" says that shared rooms between people are out and that fact 4's shared-thread branch is left alone. | R2; check 3. |
| Milestones: wave 3 and C-V1 are in M4 in the header, the waves table and the wave 3 heading. C-V1 has three passes, and the background task line moved from the M2 pass to the M4 pass. The first pass names the A16a pre-release. | R16, R7 (DESIGN.md section 8); report 2.5, 2.7, 2.12. |
| C-A5 and the E row of "Needs": E2 is in M1, the brain key is the unique brain id, and the request for a migration note is dropped. A risk says what happens if E2 slips behind A6. | R5 (DESIGN.md 6.2); check 4. |
| Order in the memory file is fixed, not proposed: C-A4 item 6, the "Depends on" lines of C-A4 and C-A5, the P8 and P12 rows and the risk. C-A4's forget-by-source shares the removal path so that D9's graph delete covers it. | R9 (DESIGN.md 6.9); report 3.16. |
| C-S1 item 8 and the B row of "asks of C": B makes its small edits in C's files in B6, B7 and B8 and this lane reviews them. | R9 (DESIGN.md 6.9); report 1.11, 3.17. |
| C-S6: the list is D4's and the scanner is B11's. The M1 proof is a search, the scanner run follows in M2, and a risk says so. | R9, R16 (DESIGN.md 6.9); report 3.2. |
| C-S5, "Not in scope", the F rows and the 6.10 row: use of the cluster is counted per device (F13, F14), not per person. | R10 (DESIGN.md 6.10); report 1.15. |
| "The Sparks" became "the cluster" or "the cluster's kernel": the M2 name, C-A3d's title and its person line, C-A7a item 6, the M8 and P19 rows, the F rows. | R7 (DESIGN.md 6.13); check 5. |
| C-A5a: the model is downloaded on first use; the title, the done-when and the by-hand lines follow. C-D7's options and recommendation changed to match. | R14 (DESIGN.md section 10, decision 12); check 7. |
| C-A7a, C-A7b, C-A7c: the subscription decision is decision 12 and goes ahead as recommended; the switch is named as the "own machine only" part. | R14 (DESIGN.md section 10, decision 12); check 7. |
| "Decisions for the owner": every question maps to a decision from 1 to 12. C-D5 and C-D8 are removed as settled, and C-A8 no longer depends on a decision. | R14, R16 (DESIGN.md sections 6.7, 6.9, 8 and 10); check 7. |
| "Needs from other workstreams" names the step on the other side: A16a, A15, B11, D1a, D6, D7, D14, E4b, E7, E8, F6, F13, F14, F16, F18, G3, G7. The removal of the per-turn decision-gate call by G1 in C's pipeline file, after wave 2, is listed. | R1, R7, R9, R15; report 3.17. |
| "What the other workstream files ask of C" gains rows for E and F and wider rows for D and H. | R8, R9; report 3.17. |
| C-A3b and the 6.8 row: a Hidden screen cannot be read by the screen tools. | R8 (DESIGN.md 6.8). |
| Risks: a line on the cloud repository and the `/compute` route; a line on what a backup carries; a line on vector rows in a supplied Postgres. | R13, R6 (DESIGN.md 6.13, 6.12); check 2, 6. |
| Wording: the two commits are named once near the top; bare file names became repository paths; the bullet that cited decisions the owner had recorded is removed; "do real work" is reworded. | R12; report 5.3, 5.5, 7.15. |
| The step count by size is stated once, at the top of "Steps". It was removed from the Approach and from Risks. The count did not change: 29 steps, 13 S, 15 M, 1 L. | R12; report section 6. |

Rulings that change nothing in this file: R3 (E5), R4 (scopes) and R11 (the gateway's bind). No step here touches those seams.

**Second pass**

A recheck after the first pass found places where two files disagreed, or where each waited for the other. Every one was ruled on. The rulings are numbered R17 to R48, and R16 was amended. "Recheck" means the numbered items of that recheck. A step of a sibling file is named below as the rulings name it, because the sibling files were being edited under the same rulings at the same time.

| Change in this file | Behind it |
| :--- | :--- |
| New step **C-S1a** (S, wave 2, M2, depends on E4b): the secret prompt's two handlers that take and save a value make the person-only check. "In scope", "Not in scope", the waves table, C-A0a's list of scenarios, the D and E rows of "Needs", the B and E rows of "asks of C", one "Calls" bullet and the 6.6 row follow. | R18, R23 (DESIGN.md 6.6); recheck 1.3, 3.9, 7.1. |
| New step **C-A9** (M, wave 2, M2, depends on F6): a chat longer than the model's context size is trimmed, or the person is told. "In scope", the waves table, the F rows of "Needs" and of "asks of C", one "Calls" bullet and the Section 15 row follow. A "Not in scope" line says that capping what a tool returns stays with the briefs. | R35, R48 (DESIGN.md section 15); recheck 3.16. |
| The person-only list is the final one: the Approach, C-S1 item 8, C-A3c, the M2 row and the 6.6 row. Pairing reads "opening a pairing window and confirming a pairing". An export that includes vault secrets, the choice of where backups go and deleting a backup held on another machine are added. "Back up now", listing, checking and the daily switch are named as ordinary actions. | R18 (DESIGN.md 6.6); recheck 1.4. |
| The three mechanisms are told apart: E4b's check in the handler, the existing person-only attribute, and the mark with the never list, which is never the check. The Approach, C-S1 item 8, C-A3c, one "Calls" bullet and the risk on presence say so. | R18; recheck 7.1. |
| Restore: no control in Settings starts one, and no row carries the mark for it. It is an offline command (A12), and the backup row shows the sentence and the command. C-S1 item 8, C-A3c, "Not in scope", the 6.12 row and the H row. | R17 (DESIGN.md 6.12); recheck 1.2, 7.2. |
| The vault label and the order of edits in the vault screen file: C-S1 item 6 and its "Depends on", C-S1a's "Depends on", a new risk, the B rows and the D row. | R23; recheck 3.1. |
| The Storage pane is C's: C-S1 item 9 with its files and done-when line, "In scope", the A and H rows of "Needs" and of "asks of C", and the 6.9 row. A supplies the status text through A6a and makes its own row edits; H adds its row in H3. The pgAdmin row and the SQLite import row are removed under the step's own rule, because no other file claims them. | R31; recheck 3.10. |
| C-S6: step D4a runs D's list through B11's scanner in M2; the M1 proof is a search with its output in the pull request; the step does not depend on B11. The risk and the B row of "Needs" are reworded. | R22; recheck 4.3, 7.4. |
| C-A4 item 8: the two edits in the calls and notes packages are made by C after D5 and D10 and reviewed by D's lane. Its "Depends on", the D row of "Needs" and the risk on files in other lanes say so. | R25; recheck 3.3. |
| Risks: "Files in other lanes" is split in two. The second part lists every step of another workstream that edits C's files, now with F6, F8, F10, F11a, F15, E9, A6a and D2, and names the files. The F and E rows of "asks of C" name the review. | R26, R31, R23; recheck 3.4. |
| The G row on the actions slot: B1's Chat fixture shows it, B adds the slot in B7 if it is missing, and C has no step. | R36; recheck 3.17. |
| The H row: H refers to the kinds of caller without a number. C-A0a is unchanged and still offers four. | R34; recheck 3.15. |
| Risks: three places where the code differs from a ruling, each with its path and line. The secret is written in two more handlers beside the prompt. The turn path reads a context size per model and resolves no route. The caller test behind the person-only attribute answers yes for a kernel caller. | R18, R35. |
| The risk on fake screens says that the screen tool list follows the app product briefs once the owner approves them. | R48 (DESIGN.md section 15). |
| Milestones are unchanged: wave 1 in M1, wave 2 in M2, wave 3 and C-V1 in M4. Both new steps are in wave 2. | R16 as amended. |
| The count is restated at the top of "Steps": 31 steps, 14 S, 16 M, 1 L. The figure in agent-weeks is called a size for planning, once. The Z9 row says the two new steps are not in it. | R12, R46; recheck section 6, 5.7. |
| Wording: the Drive spec is named by its path in C-S1 and in the P17 row. "Real backend" and "real handlers", used as claims about today's code, are reworded. | R46; recheck 5.5. |

Rulings of the second set that change nothing in this file: R19, R20, R21, R24, R27 to R30, R32, R33, R37 to R45 and R47. No step here touches those seams, and this file names no "peer id" for the tunnel seam.
