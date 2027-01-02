# Shared work: what to fold into the existing plan

> Part of the [app product briefs](00-index.md). For each area a second plan was written independently, then compared with the existing workstream in [production-readiness-and-sharing](../production-readiness-and-sharing/DESIGN.md). The existing plan stays the base. This file lists only what to add, what was in dispute and which side the code supports, and what to drop.
> Read from code on 2027-01-02. Nothing was built or run.

## How agents use apps (against workstreams C and D)

The existing workstream is enough for the chat, approval and honesty half of GoLive, but not for "an agent can use each app" on the cluster model. It gives the Assistant three screen tools and sets no rules for the typed tools the app briefs will add, while the selector breaks ties by alphabet, never drops discovered tools, and nothing trims history to 12,288 tokens. The most important change is one new shared step beside C-A2 and C-A3a: a typed-tool contract (names, examples, at most 6 per app, capped results, approval rule) plus a hardened selector, proven on Tasks in D6 with word matching only. Keep the belt at 12 with the three fixed tools, keep the chat-card approval of C-A1, and leave the /mcp/{app} bridge for outside agents until after E4b and GoLive.

### Add to the existing plan

- New step beside C-A2, 'typed tool contract': names <app>_<verb>, a schema with a description per field, 2-4 example phrases, at most 6 tools per app. No existing step sets these rules.
- Why 6 and not 8: the belt is 12 and the existing plan fixes 3 (search, read screen, act on screen). 9 slots remain, so one app's whole set fits with 3 to spare.
- Beside C-A3a: give app tools example phrases. Built-in tools have them; app tools get an empty list and match on name and one line (CapabilityRoutingContextProvider.cs:304-310; CapabilityIndex.cs:28-43).
- Beside C-A3a: fix ties. One shared word in four passes the 0.25 bar, by substring, and ties sort A to Z by tool name (CapabilityIndex.cs:217-220, 302-317). With ~90 tools, notes_ and tasks_ lose ties.
- Beside C-A3a: drop old discovered tools. They go first and are never removed (CapabilityRoutingContextProvider.cs:166-177, 321-333). Once C-A0 keeps sessions, two searches can fill the belt for the whole chat.
- Beside C-A3a: a routing test. For every example phrase its tool must be on the belt, run with no embedding model, because word matching is the default until C-A5a (CapabilityIndex.cs:188-189).
- Beside C-A2: result rules for typed tools. Short JSON, lists capped, no bodies in lists. Today tasks_list returns every task as text with no cap (TasksToolContributor.cs:56-59). C-A3b caps screen reads only.
- Beside C-A2: fix its proof. It tests gmail_send_draft, the only tool with the flag set (GmailContributors.cs:40), but D3b deletes that file one milestone earlier. Use the first real delete tool.
- Beside C-A2: a test that any tool that deletes, overwrites, sends data out, spends, installs code or records audio sets the approval flag. This is the owner's rule; no step checks it.
- New step in C wave 2: trim chat history to the model's context. F asks C for it and C has no step (F-spark.md:934). The answer gets what is left of 12,288 (NvidiaSparkEndpoints.cs:310-313).
- Widen C-A3d: it measures only the three fixed tools. Also measure a full belt of typed tools and a catalog of about 90, and record selection time before and after.
- Beside C-A3b: a test that every control on a listed screen has a key and a real label. Without a key the screen tools cannot see it; without a label they show the key (ScreenApprovalExtractor.cs:53-54, 97).
- Beside C-A3c: state that an app joins the screen-tool list when it turns Ready. Only Tasks, Files and Memory are named. Chat and Marketplace are on the never list, so their briefs cannot rely on screen tools.
- Beside D6, then D9 and D13: let the open screen follow its grain the way Chat does, with a grain observer (ChatScreen.cs:195-206, 747-793; Screen.cs:211-233). D6 offers a Refresh button only.
- Needs new shared work: no shared 'follow' helper exists. Build the observer by hand in Tasks first. Make it shared only if three apps repeat it.
- Beside D6, as the proof: store who made each change, person or agent. It needs a new field per record. First record in C-A0a's test host which caller the grain sees for a tool call and for a click.
- After C-A2 and E4b, not before: serve the same app tools to outside agents at /mcp/{app} with one adapter. The route and catalog exist (McpHosting.cs:87-90; SoftwareMcpCatalog.cs:23-43). State: Later.
- Add to C-A3a's deletions: two index methods with no caller (CapabilityIndex.cs:45-166) and three copies of the same arguments-to-JSON code (CapabilityRoutingContextProvider.cs:480-517, 545-582; TurnPipeline.cs:774).
- Send to A15: AGENTS.md names an Entity<TState> base class and no such class was found in the repository. Add one page on how an app exposes tools.

### Disputed points and what the code supports

- Approval path. Existing: a chat card, 'Allow once', then a continuation turn; delete the unused gate (C-A1). Second: make that gate the one path, with 'for session' and 'always'. Code supports the existing plan.
- Evidence for the line above: the gate has no caller, and its 'Allow for session' trusts every tool for 30 minutes, not the one approved (ToolExecutionGate.cs:48-52, 82-85; ToolApprovalPolicy.cs:21-34).
- How the Assistant reaches apps. Existing: screen tools plus a few typed tools. Second: typed tools for every app, screen tools never for built-in apps. Neither alone; the decided mix (screen tools + up to 6 typed) fits.
- Evidence: 90 tools at 165 tokens is about 14,850 tokens, more than the 12,288 context, so only a belt can be sent (CapabilityRoutingContextProvider.cs:42-44; NvidiaSparkOptions.cs:32).
- Evidence: a screen press needs a screen read and an approval card each time (C-A3c). A typed create is one call with no card. So core jobs need typed tools; the rest can use the screen.
- Typed tools for Notes, Memory, Calculator. Existing D file: 'not in scope'. Second: every app with a screen must have them. Decision 2 settles it: only core jobs. D's line must be relaxed for Ready apps.
- Live update. Existing: 'no proven path' to an open screen, so a Refresh button (D6). Second: a Follow helper. Code: Chat already follows its grain (ChatScreen.cs:747-793); the helper does not exist. Use Chat's way.
- Who acted. Second: the ledger already records person or agent (TaskLedger.cs:142). Code: it stores the account the caller acts for, which is the same for a person and their agent. Not recorded today.
- Notes backend. Existing D file: the recorder has no note body to bind to. Second: it saves and lists, but cannot read, search or delete. Code supports the second (NotesRecorder.cs:136-150; INotesRecorder.cs:59-63).
- One approval path for inside and outside agents (second) against 'two mechanisms remain' (existing). Code supports the existing plan: the raw contract call at /mcp runs with no approval (NeuronTools.cs:47-59).
- Is an MCP caller a person or an agent? Both plans are right. MCP tool calls are stamped as an agent (McpCaller.cs:56-62). A local process on the plain HTTP routes still counts as a person until E4b.
- Tools per app: second plan says 8, the decision says 6. The belt supports 6: 12 slots minus 3 fixed leaves 9 (CapabilityRoutingContextProvider.cs:42).
- When to ask. Second: create and update never ask. Existing: every screen press asks (C-D2). Decided rule: ask before delete and overwrite, not before create. The decided rule stands for typed tools.
- Canned connector tools: existing deletes them (D3b), second unregisters them. The repository's 'new in, old out' rule (AGENTS.md section 2, item 7) supports deleting.

### Dropped from the second plan

- Reviving the unused approval gate with 'Allow for session' and 'Always allow'. It would trust every tool for 30 minutes (ToolApprovalPolicy.cs:21-34). The owner's rule is to ask each time (C-D2).
- Deleting the agent framework's approval wrappers (TurnPipeline.cs:210-214; DigitalBrainToolFunctions.cs:132, 178, 213, 422). C-A1 builds the chat card on exactly these.
- Holding a tool call open for up to 5 minutes while waiting for an answer (Confirmation.cs:16). Background turns have nobody to answer; C-A2 keeps such tools off those belts instead.
- The Follow<TSignal> helper on the screen base class. It does not exist and the decisions forbid assuming it. Copy Chat's observer in each app that needs it.
- The rule 'every app with a screen must register tools'. It forces tools onto Preview and Hidden apps and grows the catalog the small belt must choose from.
- The rule 'built-in apps are never driven through screen tools'. It contradicts the approved decision that every app is usable through the screen tools.
- Eight tools per app. Six is decided, and six fits the nine free slots.
- /mcp/{app} inside M1 or M2. Outside agents already reach every app through generic tools, and Jeff's Memory (2026-12-20) says work outside GoLive moves after it. Keep it as Later.
- Calling the bridge 'one approval path'. Outside agents keep the ungated raw call and screen press (NeuronTools.cs:47-59; ScreenDirectory.cs:120-160). Closing those is E's work, not this bridge's.
- Open-at-item: an item id on the window-open signal, a Flutter wire change and a generic 'Open in app' card. It touches every app and the wire. Not needed for GoLive. State: Later.
- Emitting a memory episode on every app write. A signal does not reach memory today; C-A4 uses a direct call and covers chat, calls and notes only. More capture needs the owner's say (C-D3).
- A separate 'port Tasks as the template' step. D6 already binds Tasks. Add the tool rules and the observer to D6 and let D6 be the template.
- Making the schema a required constructor field and adding required members to the SDK interface. Add optional members and let the conformance test enforce them, so outside packages still compile.
- Updating all 11 contributors for the new fields. Six of them are the canned connectors D3b deletes first. Order the new step after D3b and touch only the five that remain.

### Where the two plans already agree

- No code reads a tool's approval flag today; both plans enforce it in one shared place (ISoftwareToolContributor.cs:8; CapabilityRoutingContextProvider.cs:478-521). Existing step: C-A2.
- The search tool is attached only after another tool matched, so some requests get no tools at all (CapabilityRoutingContextProvider.cs:192-196). Both plans always attach it. Existing step: C-A3a.
- Both keep the belt small and never send every tool. The limit is 12 and the code counts about 165 tokens per tool (CapabilityRoutingContextProvider.cs:42-44).
- Both delete the two raw 'call any neuron' functions that only a test builds (DigitalBrainToolFunctions.cs:49-96). Existing step: C-A3a.
- Both remove connector tools that answer with canned text (Gmail, Calendar, Drive, Linear, GitHub). Existing step D3b deletes them.
- Both say one grain owns an app's data and the screen stops keeping its own copy or inventing ids. Existing steps D6, D9 and D13 do this for Tasks, Memory and Markdraw.
- Both say the tool and the person's click must call the same contract verbs on the same grain. D6's proof already checks this for Tasks in both directions.
- Both keep steps only a person may take away from every agent: approval answers, pairing, secrets, imports. Existing: DESIGN.md 6.6, steps E4b and C-A3c.
- Both leave outside agents the generic tools they have at /mcp today: read a screen, act on a screen, call a contract (McpHosting.cs:125-130).
- Both found the approval request reaches chat but no answer goes back to the turn (TurnPipeline.cs:295-312). Existing steps C-A0 and C-A1 close it.

## The UI kit (against workstream B)

No, not on its own. Workstream B is the right base and should stay: it fixes the shared causes and adds the picture loop, but by its own words it redesigns no screen, so the "every app polished" part of GoLive rests on the app briefs. Those briefs can build every layout from parts that exist today, so the second plan's ten layout nodes, scale cuts and transparent title bar are not needed. The one most important change is in B4: keep a full-window root full-window when a dialog or drawer opens, so every app can use the frame Chat, Files and Settings already use; next is a typing step, because the owner asked for performance and the plan has none. (Paths are relative to /Users/jefftilley/Downloads/intocaht-vlad/intochat; nothing was built, run or edited.)

### Add to the existing plan

- B4: keep a full-window root full-window when a dialog opens. Files drops into a padded scroll view (software/intochat/files/Internal/FilesViewBuilder.cs:101-112; ui/lib/shell/neuron_window_screen.dart:209-220).
- Why B4 needs it: each list-and-detail redesign will use the DockPanel or SplitPane frame that Chat, Files and Settings use today, plus a dialog or drawer. B4 as written would also cap that case at 1200 px.
- New step in M2, beside B7 (needs A6): typing. Each keystroke sends a command, then re-reads the whole view (ui/lib/runtime/host/ic_view_host.dart:284-288; ui/lib/runtime/host/screen_view_model.dart:201-206).
- Same step: Notes and Tasks also write saved state on each keystroke (software/intochat/notes/Internal/NotesScreen.cs:362-367; software/intochat/tasks/Internal/TasksScreen.cs:339-348). After A6 that is a disk write.
- Same step, the fix: send live text after a short pause, flush on blur, submit and close, skip the re-read when a pushed view arrives, and prove it with a store that counts writes. The plan has no such step.
- B1: every screen declared Ready or Preview has a fixture by the end of M2, in a ready and an empty state. A test compares the listed screens with the fixture folder. B1 and B1a start with nine screens.
- B1: make the empty-state bundle with the existing detached render, Screen.Preview(state) (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:104). No new seam is needed for it.
- B2: pump every bundle at its minimum window size and fail on an overflow error, with no stored picture. B2 stores minimum-size pictures for three screens only, so a redesign can overflow unseen.
- B5(a): count SplitPane shell panes as a border level. They draw their own border outside IcPanel (ui/lib/controls/layout/ic_panel.dart:113-138), at 12 call sites. Notes puts a Panel in one (NotesScreen.cs:273-279).
- B5, new rule: Heading level 3 and panel titles are 14 px, the same as bold body (ui/lib/theme/ic_typography.dart:59; ui/lib/controls/layout/ic_panel.dart:61). Use the existing 16/24 token. Judge it in goldens.
- B5, new ratchet: a count of raw numbers for gap, padding and text size in screen code that may only fall. About 31 hits by search. This gives the second plan's aim without changing the wire.
- B8 pull request 1: the load error shows the raw app id, 'Could not load notes' (ui/lib/shell/neuron_window_screen.dart:173). Use the tile title. Add one golden each for the shared loading and error states.
- B8 pull request 1: delete the inner web header that never runs. showHeader is never set to true anywhere in ui/lib or ui/test (ui/lib/shell/neuron_window_screen.dart:28, :99-127, :139-151).
- B11 fixture scan: also fail when a control that sends a command has no key or no label. The Assistant reads a screen as key, kind, label and value (software/intochat/ui/Contracts/IScreenDirectory.cs:38-42).
- B11 fixture scan: count primary buttons per screen against a baseline that may only fall. Notes shows two at once and a third in its menu (software/intochat/notes/Internal/NotesScreen.cs:188, :229, :249).
- B1: record node count and bytes per bundle with a baseline. Decide on a lazy list only from those numbers. Specs already refuse a view over 512 nodes or 1 MiB (sdk/IntoChat.Sdk.UI/ViewValidation.cs:148, :213).
- B12: turn the second plan's twelve brief rules into the one-page checklist, rewritten for parts that exist (DockPanel, SplitPane, HeaderBar, Drawer, EmptyState, SettingRow). Take B12 off the first-to-cut list.

### Disputed points and what the code supports

- Row. Existing (B3): only rows with a text field change. Second: every row becomes a real row. Supports existing: the second plan expects overflow at about 70 call sites, and Justify and Extents already exist.
- Page. Existing (B4): a host default, no new node. Second: a Page node with slots. Supports existing: DockPanel already has top, left, centre, right and bottom slots (sdk/IntoChat.Sdk.UI/Controls/Layout.cs:188-195).
- Panel. Existing (B5): only a nested panel loses its border. Second: every panel plain unless marked Card. Supports existing: 79 panel calls would change at once; the second plan lists lost grouping as a risk.
- Scales. Existing: keep numbers, ratchet font sizes. Second: named gaps on the wire, no Padding or Text.Size. Code supports existing: screens already pass token constants (sdk/IntoChat.Sdk.UI/Theme/Spacing.cs:5-21).
- Wire. Existing adds fields only. Second removes public SDK fields. Supports existing: apps authored in the product use that SDK (software/intochat/marketplace/Runtime/Workspace/Agents/AppAuthoringService.cs:172-191).
- macOS title bar. Existing: native bar stays. Second: transparent bar with traffic lights in a toolbar row. Supports existing: only Chat has a header bar (software/intochat/chat/Internal/ChatScreen.cs:1066).
- Shortcuts. Existing: a label per platform in a client registry. Second: one chord such as mod+k. Supports existing: Mac uses Option+Space (ui/macos/Runner/MenuBarController.swift:135), Windows Ctrl+/. Different keys.
- Second plan says the Command Center label and key disagree. Not supported: Option+Space is a registered global hotkey (ui/macos/Runner/MenuBarController.swift:132-137). Cmd+K works too (:148). B8's check stands.
- Golden tolerance. Existing: byte-identical. Second: 0.5% of pixels may differ. Arithmetic supports existing: a 1 px border round a 400 by 300 panel is about 0.2% of a 1080 by 720 picture, so B5's change would pass.
- Font config for tests. Existing: only in ui/test/goldens. Second: in ui/test, for all tests. Supports existing: 42 test files run with no font config today, and Flutter applies a config to all tests below it.
- Golden volume. Existing: nine bundles, two themes. Second: 26 screens, four states, three sizes. Code: loading and error are drawn by the shell, the same for all apps (ui/lib/shell/neuron_window_screen.dart:167-186).
- Fixture source. Existing: specs that open the real screen (software/intochat/tasks/Specs/TasksSteps.cs:132-141). Second: Screen.Preview with hand-made states. Both exist. Keep specs; use Preview for empty states.
- Density. Existing: retire it (owner decision 9). Second: wire it and size bars from it. No code fact settles it; the owner decides. The row exists (software/intochat/settings/Internal/Panes/AppearanceScreen.cs:77-80).
- Agent view. Second: agents get no page title. Code: the screen snapshot already carries a Title (software/intochat/ui/Contracts/IScreenDirectory.cs:56). Step C-A3b stands as written.
- Agent view. Second: interactive controls are a hand-kept list. Half true: command fields are checked as well (software/intochat/ui/Internal/Shell/Screens/ScreenApprovalExtractor.cs:86-94).
- View limit. Second: the only limit is 2 MB. Code: specs also refuse a view over 512 nodes or 1 MiB (sdk/IntoChat.Sdk.UI/ViewValidation.cs:148, :213). A long list already fails a fixture, so screens must cap rows.

### Dropped from the second plan

- Page, Toolbar, Spacer, Section, Inspector, Form and FieldRow nodes. DockPanel, HeaderBar, Row extents, Heading, Drawer and SettingRow do these jobs today. The kit has 99 kinds and Dart parsers are written by hand.
- Reshaping EmptyState. It already takes a title, body, icon, buttons and an unframed look (sdk/IntoChat.Sdk.UI/Controls/Display.cs:31-37). Screens use it three times; the gap is use, and the briefs fix that.
- InlineStatus and ContentState nodes. StatusPill and Banner exist. 'Show status only when something is not normal' is a rule for the briefs, not a new node.
- VirtualList for GoLive. Nothing is measured, and a view over 512 nodes already fails a spec. Cap rows in the screen with a 'show more' command. Revisit after the size baseline. Later.
- Every row as a real row, plus a Wrap helper. The second plan's own risk is overflow at about 70 call sites. The review chose B3's narrower rule for this reason (B-ui-kit.md, findings P5 and P14).
- Plain panels by default and fewer surface kinds. It changes every screen before it is redesigned. B5 with the shell-pane addition removes the nested boxes without that.
- Gap names on the wire, removal of Padding and Text.Size, five radii, seven spacing steps. It breaks every screen and authored app for little visible gain, and needs the FigCraft file edited and re-exported.
- Transparent macOS title bar. It needs a toolbar row on every screen plus native drag, zoom and secure-window work. B-ui-kit.md lists it as not in scope. Later, after the redesigns.
- Chord shortcuts that the client binds for any button. This is a new feature across several windows and engines. B1a's registry of four shortcuts is enough for GoLive. Later.
- Kit spec parity test and side-by-side sheets against FigCraft. The second plan could not read FigCraft (HTTP 401 three times), and the review already cut the contact sheet (B-ui-kit.md, U1).
- Three sizes and four states per screen, about 234 pictures. Use the coverage rule, the overflow pump at minimum size, and one shared loading and error golden in their place.
- Wiring density and sizing bars from the density token. Owner decision 9 recommends retiring density, and goldens cover one density only.
- Arrow-key helper and scroll controllers for five controls. The gap is real (no key handling found in ui/lib/controls/navigation/ic_tree_view.dart), but it is not a cause of the look. Later, after M2.
- Renames and tidy-ups with no visible effect: obsidianInk, legacy preset names, version-style class names, window sizes by role. They add churn in files that other sessions are editing.
- More fields in the agent's screen snapshot (state, section, primary key). They depend on the dropped nodes, the title is already there, and the read tool belongs to step C-A3b.
- Deleting HeaderBar, CommandBar and MasterDetail 'after migration'. There is no migration now. MasterDetail has no call in app screens by search; pass that one to step D3 as a question.

### Where the two plans already agree

- Both build the picture loop first and change defaults after it: C# fixtures saved as wire JSON, Flutter goldens in WarmPaper and WarmInk, pictures made on Linux CI only (B1, B2).
- Both name the same first cause: a row with no extents and no justify is drawn as a wrap (ui/lib/runtime/host/ic_view_host.dart:258-263). Both count 93 HStack call sites.
- Both add theme mode to the projection, apply appearance in every window at start, and add a live 'appearance-changed' event beside the companion one (B6).
- Both stop the server choosing words by its own operating system, at the same sites: 16 lines in 8 files by search, for example software/intochat/ui/Internal/Shell/CommandCenterScreen.cs:111-113.
- Both name file locations after the machine that holds the files, not 'This Mac' or 'This PC' (B7; software/intochat/files/Internal/FilesCatalogBuilder.cs:414).
- Both flip Pop Out to desktop only (ui/lib/shell/intochat_app.dart:542-544) and remove the 'IntoChat · ' prefix and the 'PIN-Vault' wording from window titles (B8).
- Both say boxes inside boxes are a main cause of the poor look, and both fix nesting on the client with a scope, as ui/lib/controls/layout/ic_setting_row.dart:8-17 already does.
- Both set a 12 px floor for text a person must read, and a test that stops new raw font sizes in ui/lib (B5).
- Both run a banned-word check over every fixture string, covering 'PIN-Vault', neuron, grain, file paths and LAN addresses (B11).
- Both keep the native title bar on Windows and Linux. Neither touches framework/src.
- Both treat FigCraft pictures as a reference for a person's eye, saved to design/exports/previews, not as a pixel test (B10).
- Both say the kit work is not the screen redesigns. The second plan lists this as its own last risk: the redesigns are separate work and are what the owner will see.

## Chat with the cluster (against workstreams F, A and C)

The existing workstream is the right base and is stronger than the second plan on the gateway, measurement, sharing and setup, but it is not enough for 'chat with the cluster from a Mac', because it fixes the cluster side and barely touches the Mac's chat path. Read from code today: the cluster overrides the chosen routing mode, a dead cluster means retries of up to 120 s and raw exception text in the chat, nothing trims a chat to the 12,288-token limit, and the first honest build (M1) would still trust the first UDP reply. The one most important change is to add a small 'Mac chat path' group to workstream C (mode is honoured, fast and plain failure, trim to the real limit, true model label) and to move F10 into M1. Jeff's Memory records GoLive as shortly after 11 January 2027 (card of 2026-12-20), while the design promises no date and puts LAN sharing in M2, so the owner should confirm that M1 plus these additions is the GoLive cut.

### Add to the existing plan

- Move F10 (confirm a found cluster) from M2 to M1. Without it the first 'honest' Mac build still sends chats to whichever host answers the UDP probe first.
- Next to F10: build the voice address from the confirmed address only. Today it is taken from server replies. IntoChatClusterDiscovery.cs:111,135; SparkClusterStore.cs:183-194.
- Next to F10/F7: stop the gateway echoing the caller's Host header into URLs it hands out, and drop the 8.8.8.8 socket trick. NvidiaSparkClusterService.cs:268-300. No step covers it.
- New step in C wave 1, next to C-S6: the cluster is one step in the routing order. Today it wins in every mode, Local Only and Cloud included. ModelRegistry.cs:460,654; ProviderHttpClients.cs:238-250.
- New step next to F12a: when the cluster is unreachable show one plain sentence. Today raw exception text goes into the chat. software/intochat/assistant/Internal/TurnPipeline.cs:390,412.
- Same step: a short connect limit for the cluster. Today it is 2 retries and 120 s each, and no connect timeout was found in code. ProviderHttpClients.cs:124,138.
- Same step: if the link drops mid-answer, keep the partial text, mark it stopped, offer Retry. What happens today in that case: not verified.
- Next to F12a: label a reply with the model that really answered. After a fallback the first candidate's name is kept. ProviderHttpClients.cs:265.
- New step in C wave 2, fed by F6: trim a chat to the real context before sending, or say 'too long'. F asks C for it; C has no step. Only a message-count cut exists: Sessions/OrleansChatHistoryProvider.cs:27.
- Next to F6: report max output tokens too, and make the Mac cap its request. It asks 8,192 of a 12,288 window and the gateway lowers it silently. AssistantOptions.cs:28; NvidiaSparkEndpoints.cs:310-329.
- Next to F6: mark a clamped reply with a response header and count it in metrics, so a silent cut becomes visible. Small.
- Next to F6: remove box names and hardware jargon from model labels ('284B TP=2', 'PGX Spark (pgx-1)', '0 GiB idle'). F6 only removes '1M'. IntoChatClusterDiscovery.cs:218-271.
- Next to C-S6: delete Auto-Route and Live Thinking. They write a variable nothing reads, so C-S1's 'screen state only' test misses them. AiProvidersScreen.cs:1315,1363.
- Next to C-A7a: stop listing two Ollama models when none is found. ModelRegistry.cs:78-82,437-439. Whether the picker shows them today: not verified.
- Next to F1: one extra pass on the head box straight at the engine, same prompts, so the gateway's own cost is visible. The engine listens on loopback only: eng/spark/docker-compose.pgx1.yml:85.
- Next to F17: a drift check in the verify script. Compare installed unit and compose files and running image digests with the repository. Today's check covers model files only.
- Next to F14: one memory line per box and a plain sentence when one is low. F7 already reads it. Memory is the tight resource: the worker had 6.5 GiB free (report:51).
- Change F11: delete the metrics reset route. F11 keeps it for loopback, but nothing in the repository calls it. NvidiaSparkEndpoints.cs:38-43.
- Add to C-V1 at M1: quit and reopen the Mac app; chats, picked model and confirmed cluster are still there and the next turn needs no new confirm.
- Next to A6 item 3 (optional): when the kernel runs in memory on purpose, chat shows one fixed line that nothing will be saved. Today only the Settings pane would say so.

### Disputed points and what the code supports

- Trust before pairing. Existing: LAN rule plus device label (F11), real pairing in M3 (F15). Second: pairing string, HTTPS with pinned certificate, one shared key. Code supports existing; see next item.
- Why: a secret is never attached over plain LAN HTTP (sdk/IntoChat.Sdk.Connectors/Http/SoftwareHttpClientExtensions.cs:101-105), and the cluster's HTTP client has no certificate-pin option. It would be replaced in M3.
- Storage engine. Existing: SQLite inside the kernel (A6). Second: bundle PostgreSQL 18. Already decided by A6. Code fits: the store existed (194 lines at 7351754f71^) and the box runs no supervisor to start a database.
- Head box. Existing: bare kernel from the tarball (F18). Second: AppImage with --headless. Code supports existing: the supervisor's health probe is loopback only (os/IntoChat.OS/Program.cs:338); the unit binds 0.0.0.0.
- Saved cluster record. Existing: keep the file, add fields (F10), put it under the one home (A7). Second: assistant grain only. Code supports existing: Calls and Perception read the file (CallsVoiceAndEndpoints.cs:1077).
- Cloud fallback. Existing: never silent (decision 8). Second: Auto goes cluster, Mac, cloud with a visible line. Code: with the cluster gone, roles rebind to cloud silently (ModelRegistry.cs:675,682). Owner picks.
- Waiting. Existing: fair queue per device, chat waits up to 45 s (F12). Second: hold 4 for 10 s, give up at 20 s to first token. 20 s would drop fairly queued requests. Keep F12; take only the short connect limit.
- Speed pass rule. Existing: re-measure today's flags, adopt at +10% with quality and memory checks. Second: 'not slower than the recorded 27.6'. Existing is right: 27.61 has no script or raw data, and flags changed.
- Memory rule. Existing: a level measured per box (F3). Second: fail under about 6 GiB free. Existing is right: the worker had 6.5 GiB free in the only snapshot (report:51), so a flat line passes or fails by chance.
- Rebuild proof. Existing: runbook by hand, nothing taken down (F17, F19). Second: one provision script proven on a wiped pair of boxes. No code decides this. There is one cluster; keep existing and take the drift check.
- Usage. Existing: daily totals per device kept across restarts (F13, DESIGN 6.10). Second: memory only, shown 'since start'. Already decided; keep existing. Today: a ring of 2,000 rows (NvidiaSparkMetrics.cs:7).
- Routing controls. Existing: keep Intelligence Mode as the one control (C-S6). Second: replace all with 'Auto may use' and regroup the picker. Code: the cluster ignores the mode today. Keep C-S6, make the control real.
- Unknown model id. Existing: routed and flagged for one week, then 404 (F6). Second: 404 at once. Code supports existing: the desktop still sends fallback ids (IntoChatClusterDiscovery.cs:196-200).

### Dropped from the second plan

- Pairing string, HTTPS with pinned certificate and shared cluster key (1a-1h). Workstream E builds real pairing in M3. One shared key means every Mac pairs again to rotate it.
- Bundled PostgreSQL on Mac and box (7a-7c, 7f). Step A6 decides the engine. It also needs signing of nested binaries and a supervisor the box does not run.
- AppImage --headless on the head box (6d). DESIGN 6.13 settles a bare kernel with no self-update. The supervisor's loopback-only health wait does not fit a LAN bind.
- One-command provision.sh and the 'wiped pair of boxes' proof (6b, done-when 13). The review cut both: they risk the only cluster the team uses for a second one nobody has.
- Pass rule tied to the recorded 27.6 tok/s, and the flat 6 GiB memory line (5g, 5h). The old figure cannot be reproduced; F3 and F4 measure their own baseline.
- 20 s first-token limit and the 10 s hold queue (3b, 3h). They fight F12's fair queue. Under Auto they would push queued chats to the cloud.
- Moving the cluster record into the assistant's grain and deleting the file (1f). Voice code in two other packages reads the file and may not reference the assistant.
- 'No broadcast unless paired' (1g). Until M3 a one-click confirm of a found cluster (F10) is the only way to connect without typing an address.
- Removing the alias ids now (2a, trash 6). F6 keeps every id old desktops send, and 'intochat/auto' is also sent to the cloud (ProviderHttpClients.cs:337).
- Picker regrouping and a new 'Auto may use' row (2a, 2d). That is screen design for the Chat and Settings briefs, not shared work. C-S6 already leaves one routing control.
- A solution project tools/IntoChat.SparkBench (5a). F1's single-file tool in eng/spark/bench does the same with less to maintain. One bench tool only.
- Deleting the old report and plan, and deleting losing trial files (trash 16, 17). F5 rebuilds the report from results, A15 owns document fixes, and kept trial files let a result be repeated.
- Metrics in memory only (7g) and one image job per device (9f). F13 keeps daily totals and F12's queue already shares slots fairly.
- 'No badges, no pills' as a rule for the status view (8f). The card is built from the existing controls; how it looks is workstream B's and the brief's call.

### Where the two plans already agree

- Any LAN host can use the gateway; the only check is a private address. Both replace it. software/nvidia/spark/Internal/NvidiaSparkEndpoints.cs:58-74 (existing: F11).
- The Mac saves the first UDP reply as its cluster without asking. Both stop that. software/intochat/assistant/Internal/Providers/IntoChatClusterDiscovery.cs:37-42 (existing: F10).
- The gateway must serve the model it was asked for: unknown name gets 404, image to a text model gets a clear error. NvidiaSparkEndpoints.cs:101-121 (existing: F6).
- The app shows context sizes the cluster does not have (131,072 and 1M against 12,288 and 8,192). Both make the server report the real number (existing: F6).
- Health must say what is loaded. 'Files exist' is not ready, and 'ok' means the chat model answers. NvidiaSparkClusterService.cs:89-90,109 (existing: F7).
- Speed work is a measured trial: a .NET bench tool, fixed prompts, token counts from usage, 1/2/4 streams, one flag changed per trial, raw results kept (existing: F1, F4).
- Speculative decoding may give nothing. Then today's flags ship and the report says so. No speed figure from the internet goes into docs or UI.
- Setup must live in the repository: images pinned by digest, no personal user, paths or addresses, one site settings file, a unit for voice (existing: F2, F16, F17).
- The kernel must never fall back to memory storage without saying so. os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37 (existing: A6).
- Voice is one seat: a second caller gets a busy answer and the running call is never cut. An image job never stops Muse mid-answer (existing: F8, F12).
- Default image size drops to 512x512, the only size ever timed. software/intochat/assistant/Internal/ModelFabric.cs:200 (existing: F8).
- The second chat path on the box and the two settings toggles nothing reads are deleted. NvidiaSparkAccelerator.cs:52-109,124-125 (existing: F9).
- Cluster status is a C# screen in Settings fed by the kernel, refreshed only while someone looks at it. No Flutter-side screen (existing: F14).
- The VPN address range stops being built into the gateway, and ssh from head box to worker box stays for now (existing: F11, designer's call in F).
