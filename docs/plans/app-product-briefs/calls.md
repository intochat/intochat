# Calls

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Hidden |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Not ready. A voice call with the assistant does run, but on the path taken whenever a cluster voice address is known, your own words are never captioned, Interrupt never reaches the model, and a cluster that is down gives only an error. No call is ever saved: the code that writes call history is never registered, so the history and the 'Indexing to Brain Memory' label are both untrue. Around the call sit controls that do nothing (Record, Copy Link, camera, share, the E2EE panel, key rotation, the transport switch), and a group room can show Live with no audio. Mute can show Muted while the microphone is open, and captions from old calls stay in the pane. All of this was read in code; nothing was built or run.

## What it is for

Calls lets a person talk to the assistant by voice and read back later what was said.

**Closest known product:** ChatGPT voice mode plus a phone's Recents list. The difference: the thinking runs on your own cluster, and each call becomes a transcript the assistant can search and read.

**The jobs it must do for real:**

1. Talk to the assistant by voice, hands-free, and interrupt it.
2. Read live captions of both sides during the call.
3. Find, reopen and delete past calls with their transcript.

**Why these states:** M1 Hidden. On 2026-12-20 the owner moved voice-to-voice to after the first release (memory card of that date). The cross-app ruling holds Calls until cluster voice is proven. And today the cluster call path drops the person's captions and the interrupt, and no call is saved. The package stays loaded, because chat dictation (/ai/transcribe) lives in it. M2 Ready only when the three core jobs pass done_when, including one call made by a person on the real setup. Until that passes the screen stays Hidden; it does not ship as Preview with known gaps. This differs from D-honest-apps.md:97, which lists Calls as 'Ready for voice' at M1.

## What is real and what is fake today

**Real**

- Paths: Calls*.cs are in software/intochat/calls/Internal, CallContracts.cs in calls/Contracts, media .dart files in ui/lib/runtime/media, ChatScreen.cs in software/intochat/chat/Internal.
- A voice call with the assistant starts: /ai/calls/start returns a talk address with a one-use ticket (CallsApplication.cs:1133-1150); the client streams the mic and plays the reply (call_media_controller.dart:274-316).
- The server picks one of three paths: the cluster speech model if a voice address is known (CallsVoiceAndEndpoints.cs:952-961), OpenAI realtime (:963-983), else speech-to-text, Assistant chat, text-to-speech (:985-1013).
- On the third path both sides are captioned and interrupt stops the reply (CallsVoiceAndEndpoints.cs:3354,3394-3398). Its chat step is the Assistant's own chat client (:1010).
- Mute works in the client: microphone frames are dropped while muted (call_media_controller.dart:155,306).
- The microphone picker lists real devices and restarts capture on the chosen one (call_media_controller.dart:64-89,138-163).
- Error and quota messages from the voice socket reach the screen (call_media_controller.dart:393-411; CallsScreen.cs:906-947).
- Chat dictation is real and lives here: POST /ai/transcribe (CallsVoiceAndEndpoints.cs:2925,2980-2992; call_media_controller.dart:445-487).
- Three grains with saved state exist: CallArchive, CallRoom, CallTranscript (CallsGrains.cs:24-135,138,587-612). The archive has List and Read verbs (CallContracts.cs:160-161).
- Chat has a 'Call {assistant}' button that opens this window (ChatScreen.cs:1081-1086).

**Fake or untrue**

- Record flips a flag (CallsScreen.cs:719-721). Copy Link shows text in a pill and copies nothing (:723-728). Camera and share flip flags; no widget draws video (livekit_call_bridge.dart:20 has no caller).
- E2EE panel: the epoch is a counter in screen state (CallsScreen.cs:45,868). The transport switch changes a label (:889-904). Neither changes how audio travels.
- Cluster speech path: the person's words are never captioned. That session yields only audio, 'ready', assistant text and errors (CallsVoiceAndEndpoints.cs:712-797).
- Cluster speech path: Interrupt never reaches the model. The session forwards only audio (CallsVoiceAndEndpoints.cs:660-683) and nothing implements the interrupt interface (:1840).
- No fallback: a known cluster voice address is used without a reachability check (CallsVoiceAndEndpoints.cs:952-961); a failed connect only sends an error (:3252-3256).
- No call is ever saved. CallRecordRecorder is never registered (Software.cs:56-92) and PostVoiceSessionSummaryAsync has no caller (CallsGrains.cs:488). The archive stays empty.
- Memory: each caption line emits an episode signal (CallsScreen.cs:797-809) that nothing stores (C-core-loop.md fact 7). The pill says 'Live - Indexing to Brain Memory' (:588).
- The episode points to storage://local/calls/{room}/transcript.md (CallsScreen.cs:796). No code writes that file.
- Mute can lie: start and end do not reset MicMuted (CallsScreen.cs:654-660,746) while the client resets its own flag on each call (call_media_controller.dart:180).
- Old captions never clear: TranscriptLines is saved and not reset when a call starts (CallsScreen.cs:654-660,805,813).
- Speaker picker: it sets the WebRTC output (livekit_call_bridge.dart:114-123), but reply audio plays through a player that is given no device (audio_out.dart:52-98).
- Group join, read not run: the join handler gets the P2P transport (Software.cs:76-80; CallsApplication.cs:620). The client then shows Live with no media (call_media_controller.dart:330-337).
- Join with an empty box joins a room named 'huddle' as 'You' (CallsScreen.cs:400,671,679). 'Active rooms' adds 1 per click and never goes down (:647,675).
- Settings rows 'Live Transcription to Brain Memory' and 'Call Transport' are read by no code (CallsScreen.cs:1003-1004).
- Caption time is UTC printed as if local (CallsScreen.cs:785-789). The assistant is hardcoded 'Ino' (:177), against the owner's 2026-12-18 decision to say 'assistant'.

## Design frame against the real screen

- How read: design from the committed file design/IntoChat.figcraft (document.json, page 4757, frames 12048, 12055, 33797). Code from CallsScreen.cs. The live screen was not read; nothing was run.
- Design frame 12048 is a 1280x760 group call, 'Design Critique Huddle', with four 434x274 participant tiles. Code draws one assistant card, a 'You' tile and text-only peer tiles (CallsScreen.cs:428-512).
- The page title says 'Calls (5 States)'. The file holds one Calls window and one device overlay. Lobby, connecting, error, empty and history frames: not found.
- Design dock has six items: mic, video, share, record, Copy Link, End Call (nodes 12079-12092). Code has seven, adding Devices (CallsScreen.cs:533-543). Four of them do nothing.
- Design transcript is a 344 wide column of plain lines, '00:14 Vlad: ...' at 13. Code draws every line as a bordered panel with a speaker badge in a 30% pane (CallsScreen.cs:605-620,633).
- Design header pill says 'Default ON - Recording' (node 12096). Code shows a toggle 'Index to Brain Memory' and a pill 'Live - Indexing to Brain Memory' (CallsScreen.cs:572-589). Nothing records.
- Design device picker is a list of three rows (node 12055, 340x250). Code uses three dropdowns and a mute button inside a popover (CallsScreen.cs:309-319).
- Design frame 33797 is a text card claiming 'E2EE - SFrame Verified', '1080p60' and 'P2P Direct (Iroh QUIC)'. Code shows the same claims as a button and panel (CallsScreen.cs:247-269). Neither is true.
- Design draws a Windows title bar (node 12049). On macOS the native title bar is the only one (DESIGN.md section 11).
- No design frame exists for the target screen (one call with history). See needs_new_shared_work.

## Target screen at M2

```text
Calls window, 1080x720, Workspace role. A live call is shown.
+------------------------------------------------------------------------+
| [Search calls       ]        [Mute] [Microphone v] [Interrupt] [End]   |
+------------------------+-----------------------------------------------+
| Now                    | Assistant             Speaking        04:12   |
| > Assistant     04:12  |-----------------------------------------------|
|                        | You  14:02                                    |
| Earlier                | What is on my list for today?                 |
|   Today 09:14     6 m  |                                               |
|   Mon 16:40      12 m  | Assistant  14:02                              |
|   Fri 11:05       3 m  | Three things. The budget review is first.     |
|   [Show older]         |                                               |
|                        | You  14:03                                    |
|                        | Move the review to tomorrow.                  |
|                        |                                               |
+------------------------+-----------------------------------------------+
Idle:  toolbar = [Search calls] ........ [Microphone v] [Call Assistant]
Past:  detail header = 'Mon 16:40 - 12 min' + [Delete call]; same rows.
Empty: 'No calls yet' / 'Talk to your assistant by voice.' / Call Assistant
Error: one banner above the rows: one sentence and one button.
```

- Root: DockPanel (Controls/Layout.cs:188). Top is one toolbar Row. Center is MasterDetail (Layout.cs:140) with its built-in search, or SplitPane with a 280 wide list.
- Sidebar: ScrollViewer of ListItem rows (Controls/Display.cs:60), 50 at a time, then a 'Show older' Button. Title is date and time; trailing text is the length. No virtual list exists today.
- Detail: ScrollViewer with C-C4's stick-to-end flag. Each turn is two Text nodes: speaker with time, then the words. No Panel per line and no Badge.
- Toolbar uses Button and Select only. Idle: Microphone, Call Assistant (primary). Live: Mute, Microphone, Interrupt (only while the assistant speaks), End call. B3 keeps it on one line.
- Call state is one StatusPill in the detail header: Connecting, Listening, Thinking, Speaking. Elapsed time sits beside it in tabular figures (Text.Tabular, Display.cs:12).
- States: EmptyState (Display.cs:31) when there are no calls; one Banner (Display.cs:152) for an error with one action; a plain 'Loading' Text while the list is read.
- The person's own Delete opens a ContentDialog (Controls/Overlays.cs:30) with Delete and Cancel, the same way C-C5 does for chat threads.
- Window role Workspace (1080x720, minimum 680x500) in place of Studio 1240x780 (CallsScreen.cs:160; ui/lib/runtime/window/window_spec.dart:50-65).
- The root fills the window (ui/lib/shell/neuron_window_screen.dart:227-234), so B4's page padding and width cap do not apply. Panes take padding from the Space tokens.
- Gone from the screen: the dock, mascot card, 'You' tile, participant tiles, device summary card, transport badge, memory toggle and pill, 'Configure AI & Voice' pill, room join box.
- Control keys for screen_read: btn:call-start, btn:call-end, btn:mute, select:microphone, btn:interrupt, search:calls, item:call:<id>, btn:call-delete.
- When a call ends it stays selected as a past call. The screen does not jump back to a lobby.

## Changes a person will notice

- One owner for mute: reset the screen's flag when a call starts and ends (CallsScreen.cs:654-660,746), to match the client (call_media_controller.dart:180).
- Clear live captions when a new call starts. Today old lines stay in saved screen state (CallsScreen.cs:41,654-660,805).
- Keep the view at the newest caption unless the person scrolled up (C-C4's flag).
- Show Interrupt only on a path where it stops the reply (CallsVoiceAndEndpoints.cs:3394-3398). Never show it where the model ignores it.
- One error, one action. Replace the four-button quota row (CallsScreen.cs:969-974) with one sentence and 'Open Settings'. Rewrite ComputeQuotaPropagationFacts.cs:191-216 with it.
- Voice not set up: one sentence and 'Open voice settings' (the intent exists, CallsScreen.cs:989). No raw engine reason on screen.
- Microphone refused by the system: say so in one sentence and say where to allow it. Today it falls into the generic start error (call_media_controller.dart:215-223).
- Stop hiding failures. Empty catch blocks swallow device, caption and leave errors (call_media_controller.dart:88,159,440,497,530). Show one sentence.
- Show caption times in local time. Today they are UTC (CallsScreen.cs:785-789).
- No speaker picker until playback honours the choice (audio_out.dart:52-98).
- First run: the empty state says calls are saved to memory and names the Settings row that turns it off.

**Wording**

- 'Voice Call with Ino' -> 'Call {assistant name}' (CallsScreen.cs:357)
- 'Full-duplex PersonaPlex voice conversation or end-to-end encrypted group audio and video room.' -> 'Talk to your assistant by voice.' (CallsScreen.cs:358)
- 'ACTIVE AUDIO HARDWARE' and 'Audio & Camera Devices' -> 'Microphone' (CallsScreen.cs:332,336,376)
- 'LIVE TRANSCRIPTION -> MEMORY' and 'Index to Brain Memory' -> removed; one Settings row 'Save calls to memory' (CallsScreen.cs:572-573)
- 'Live - Indexing to Brain Memory' and 'Ready - Auto-indexes on call' -> removed (CallsScreen.cs:588-589)
- 'Direct Voice', 'P2P Direct', 'SFU Zero-Knowledge' -> removed (CallsScreen.cs:215-218)
- 'Voice Call - Ino' and 'Room - {id}' -> '{assistant name}' (CallsScreen.cs:223-224)
- 'Ino Thinking' / 'Ino Speaking' -> 'Thinking' / 'Speaking' (CallsScreen.cs:242-243)
- 'Attention' -> the problem in one sentence (CallsScreen.cs:235)
- 'Full-Duplex Voice', 'LiveKit E2EE', 'P2P Signaling Ready' -> removed; no engine label on screen (call_media_controller.dart:200,334,346,359)
- 'Voice call could not start' + raw reason -> 'Could not start the call.' + one plain sentence why (CallsScreen.cs:983-985)
- 'No voice provider is configured. Add an OpenAI API key in Settings > AI Providers or download local Voice Models...' -> 'Voice is not set up yet.' (call_media_controller.dart:212)
- 'No LiveKit media room or voice model is ready.' -> 'Voice is not set up yet.' (CallsApplication.cs:976)
- 'Local Only mode is active - download local Voice Models in Settings -> Voice & Calls or switch Intelligence Mode.' -> 'Voice needs a voice model on this computer.' (CallsVoiceAndEndpoints.cs:887)
- 'Listening for speech... Captions from you and Ino will appear here.' -> 'Listening. Captions appear here.' (CallsScreen.cs:600)
- 'Open Calls Studio.' -> 'Open Calls' (CallsScreen.cs:190). Package title 'IntoChat Calls' -> 'Calls' (software/intochat/calls/Software.cs:32)
- Bundle text 'E2EE group audio/video rooms with live transcription to Brain Memory' -> 'Voice calls with your assistant.' (CallsScreen.cs:187)
- Voice prompt 'You are Ino...' and 'Connected hardware: {summary}' -> the assistant's real name; drop the hardware line (CallsVoiceAndEndpoints.cs:637,3270,3284-3287)

## How an agent uses it

**Today**

- No typed tools. The package registers no tool contributor (software/intochat/calls/Software.cs:56-92). Its only listed operation is 'open' (CallsScreen.cs:188-191).
- The built-in Assistant cannot read or act on screens yet (C-A3b, C-A3c). An outside agent on the MCP endpoint can: an E2E test does it on Calls (Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:37-44).
- An agent that presses 'Call' only changes the screen. Audio starts from a click inside the Flutter window (ui/lib/shell/intochat_app.dart:468; call_media_controller.dart:91-102). Result: 'Connecting', no audio.
- Past calls: ICallArchive has List and Read (CallContracts.cs:160-161) and GET /ai/calls/archive exists (CallsVoiceAndEndpoints.cs:2603-2604), but nothing ever saves a call.
- Memory gets nothing from calls today: the episode signal has no receiver (C-core-loop.md fact 7).
- A way for an open Calls screen to learn that call data changed: not found.

**Target tools**

- calls_list(cursor?, limit<=50) -> {kind:'calls.list', items:[{id,title,startedAt,durationSeconds,lineCount,live}], nextCursor}. Reads ICallArchive.ListAsync. No approval.
- calls_search(query, limit<=50) -> {kind:'calls.list', items:[{id,title,startedAt,matchLine}]}. Calls ICallArchive.Search (new verb). Own calls only; memory_search stays the cross-app search.
- calls_read(id, cursor?, maxChars?) -> {kind:'calls.call', id,title,startedAt,endedAt,summary,lines:[{speaker,text,at}],nextCursor}. ICallArchive.ReadAsync plus ICallTranscript.Read. No approval.
- calls_delete(id) -> {kind:'calls.deleted', id}. Asks first (RequiresApproval, honoured by C-A2). Calls ICallArchive.Delete, the same verb the screen's Delete button calls.
- Generic screen tools (C-A3b, C-A3c): read the open Calls screen, select a call, search, press Delete (asks first). Call, End, Mute, Microphone, Interrupt are person-only.

**Example**

Person: "What did I ask on this morning's call about the budget?"
Assistant -> calls_search({query:"budget"}) -> {kind:"calls.list", items:[{id:"c-0914", title:"Today 09:14", matchLine:"Move the budget review..."}]}
Assistant -> calls_read({id:"c-0914"}) -> lines with speaker, text and time
Assistant answers in chat with the lines it found. No window opens by itself.
Person: "Delete that call."
Assistant -> calls_delete({id:"c-0914"}) -> an approval card appears in chat. After "Allow once": {kind:"calls.deleted", id:"c-0914"}. The open Calls window drops the row.

## Speed and load

- The server sends 'speaking' before every audio chunk (CallsVoiceAndEndpoints.cs:3213). The client turns each into an HTTP screen act and a re-render (call_media_controller.dart:369,513). Send on change only.
- Each caption line is an HTTP round trip plus a write of the whole saved screen state, up to 100 lines (call_media_controller.dart:489-497; CallsScreen.cs:788-791,805).
- The whole transcript is re-sent as up to 100 bordered panels on every update (CallsScreen.cs:605-620). Use plain Text rows; show the newest 100 live and page older lines.
- Row keys use string.GetHashCode (CallsScreen.cs:608). The value differs per process run and repeats for equal lines. Use the line's turn id (CallContracts.cs:44).
- CallTranscript.Append stores the full line array each time (CallsGrains.cs:592-602). Append in batches of one to two seconds from the talk loop, not per line.
- CallArchive keeps up to 200 full records with transcripts in one saved blob (CallsGrains.cs:20; CallContracts.cs:150). Keep headers there and lines in the transcript grain.
- Voice clients are built twice per call: once to check, disposed, then again in the socket (CallsApplication.cs:1143-1147; CallsVoiceAndEndpoints.cs:3109).
- Device lists are re-read on window open and on each picker toggle (ui/lib/shell/intochat_app.dart:96-97,448-449; call_media_controller.dart:110-111). Read once per window.
- No speed figure is promised. Measure time to first reply audio and caption delay on the real setup and keep the raw numbers, as workstream F does.

## Work

**For M1**

1. Declare the screen Hidden with the D1 property (CallsScreen.cs:160). Change the D2 table row and its installed-apps test so Calls is absent.
2. Remove Chat's 'Call {assistant}' button (ChatScreen.cs:1081-1086) under D2a. Workstream C owns that file. The button returns in M2.
3. D4 as planned: delete the E2EE button, SFrame panel, key rotation and transport switch (CallsScreen.cs:125-132,247-269,861-904) and the Flutter label 'LiveKit E2EE'.
4. D5 as planned: delete Record, camera, share and Copy Link with their signals (CallsScreen.cs:89-102,313,538-541,707-728). Also delete the room join box (:396-405); see overlaps.
5. D14: delete the two settings rows that no code reads (CallsScreen.cs:1003-1004).
6. Delete the dead code in delete_now. Keep the serializer ids of removed screen-state fields reserved (CallsScreen.cs:33-35,44-48), as C-S1 does.
7. Fix descriptions that promise video, E2EE and signals never sent (CallsScreen.cs:187; Software.cs:32-33; package.manifest.json:8).
8. Edit the tests that assert deleted controls: CallRoomLifecycle.feature:11-16, CallsSteps.cs:151-165, Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:36-48,79-81.
9. Keep chat dictation working: /ai/transcribe and the dictation branch (call_media_controller.dart:94-96,445-487) stay. C-C3 changes where the text lands.
10. Ask the person who runs F2 preflight to record whether the cluster voice service runs at all. Nothing in the repository proves it.

**For M2**

1. Owner picks the default voice path. Recommended: speech on the Mac, thinking through the Assistant's chat client, so both sides are captioned and interrupt works (CallsVoiceAndEndpoints.cs:985-1013).
2. Make that path the default in SdkVoiceClients.Talk (CallsVoiceAndEndpoints.cs:947-1014). Calls does not use the cluster speech model until it can caption the person and accept interrupt.
3. Capture captions on the server in the talk loop (CallsVoiceAndEndpoints.cs:3344-3356,3620-3650) and append them in batches to ICallTranscript. Remove the client-to-screen caption path.
4. Save the call when the socket closes: register CallRecordRecorder (Software.cs:56-92) and call it from the socket handler (CallsVoiceAndEndpoints.cs:3107-3130). Drop the never-called helper (CallsGrains.cs:488-513).
5. Keep transcripts out of the archive blob: CallArchive stores header and summary, lines stay in ICallTranscript per call (CallsGrains.cs:20,587-612). Follow A6b for the changed state.
6. Add two verbs to ICallArchive: Search and Delete (CallContracts.cs:146-162). Delete also clears the call's transcript and forgets its memory episode through C-A4's forget-by-source.
7. One memory write per call at its end, through C-A4. Delete the per-line episode (CallsScreen.cs:793-810) and CallMemoryIndexer's own write (CallsApplication.cs:162-185).
8. Rewrite CallsScreen.cs on existing controls (see layout). Screen state keeps only the selected call, the search text and the mute flag. Calls and lines come from the grains.
9. Live update: CallsScreen subscribes to the archive and the live transcript as a grain observer, the way ChatScreen does (ChatScreen.cs:123,195-205,746-810).
10. Send call state only when it changes (CallsVoiceAndEndpoints.cs:3213) and drop the per-chunk screen act in the client (call_media_controller.dart:363-369,500-531).
11. Trim call_media_controller.dart to audio only: start, end, mute, microphone, interrupt, dictation. Remove joinGroupRoom and the LiveKit connect branch (:227-272,318-361).
12. Add CallsToolContributor with four tools (agent_tools) inside an existing file; the package is at its 20-file limit (ZeroTrashArchitectureFacts.cs:282). Register it in Software.cs.
13. Add 'calls' to the screen tool list (C-A3b). Mark Call, End, Mute, Microphone and Interrupt person-only with the C-S1 key prefix: their audio effect happens only on a click in Flutter.
14. One settings row, 'Save calls to memory', read by the save step and added through C-S1's pane structure. Default on; the empty state says so once.
15. Use the assistant's real name, as Chat does (ChatScreen.cs:1083), in place of 'Ino' (CallsScreen.cs:177; call_media_controller.dart:422; CallsGrains.cs:518).
16. Set the stage to Ready, restore Chat's Call button, add a 'calls' fixture and goldens (B1, B2), rewrite Specs/, and regenerate openapi.json if any route changed (eng/openapi.cs).

**Later**

- The cluster speech model as a choice. Needs the gateway bridge to send the person's words and accept interrupt (NvidiaSparkPersonaPlexBridge.cs), plus F12a's busy message.
- The assistant starts or ends a call, asking first each time. Needs Flutter audio that follows call state and one audio owner across windows (intochat_app.dart:89).
- A call started from a chat thread, with a summary and an 'Open in Calls' card in that thread. Today each call gets a new conversation id (CallsApplication.cs:1135-1136).
- A speaker picker, once reply playback can target a device (audio_out.dart:52-98).
- Group and video calls. Decide: finish them (video tiles, invites, a media server both machines reach) or delete the room server code together with the cloud repo owner.
- Voice state before the click (ready, busy, not reachable) from /ai/calls/readiness, which the client never calls today (CallsVoiceAndEndpoints.cs:2717).
- Keyboard shortcuts for Mute and Interrupt. Button has no shortcut field today (sdk/IntoChat.Sdk.UI/Controls/Actions.cs:31-45).
- Remove livekit_client and flutter_webrtc from the client once device listing has another source (livekit_call_bridge.dart:46-150).

## What gets deleted

**Safe to delete in M1**

- CallsDomain.cs:88-106 CallFloor: no reference in software, sdk, os, tests or ui.
- CallsLiveKitRuntime.cs:1487-1567 LiveKitVideoFramePump: defined, never used.
- CallsTransports.cs:322-348 MeshCallTransport: defined, never registered, never used.
- CallsApplication.cs:457-606 InoCursorSignals and CloudSkyDiveClientSession, together with their two [JsonSerializable] lines (CallsTransports.cs:636-637). No other user.
- CallsScreen.cs:113-114,764-766 CallsSetUtterance signal and handler: no sender in ui/lib, specs or tests.
- CallsScreen.cs:98-102,719-728 Record and Copy Link signals and handlers, with the spec that asserts them: CallRoomLifecycle.feature:11-16 and CallsSteps.cs:151-165 (D5).
- CallsScreen.cs:89-96,313,707-717 camera and share signals, with their client cases (call_media_controller.dart:117-126,131-132,170-175) and the fields those leave unread (D5).
- CallsScreen.cs:125-132,247-269,861-904 SFrame panel, key rotation, transport switch, with the Calls lines of Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:36-48,79-81 (D4).
- CallsScreen.cs:1003-1004 two settings rows. Their keys, LiveTranscriptionDefaultOn and PreferredTransport, have no reader anywhere (D14).

**Delete only together with its replacement**

- CallDock control, C# side, with the M2 screen rewrite: sdk/IntoChat.Sdk.UI/Node.cs:57, Controls/Media.cs:7,41-45, and its name in ScreenApprovalExtractor.cs:87.
- CallDock control, Dart side, same change: controls.dart:65, layout_node_parser.dart:255-260, data_nodes.dart:126, layout_view_host.dart:264, ui_models.dart:43, ic_call_dock.dart. Regenerate the wire.
- CallDock tests, same change: UiKitV5NodeRoundTripFacts.cs:84, slice10_apps_v5_test.dart:32, ic_view_host_v5_all_56_nodes_test.dart:183, calls_ui_and_media_test.dart:57-97, design/figcraft.connect.json:502-506.
- Signals append-utterance, sync-media and sync-devices (CallsScreen.cs:116-123,768-859): only after server-side captions and state land in M2.
- Tests that drive those three signals, same change: CallsSteps.cs:166-176, ComputeQuotaPropagationFacts.cs:191-216, talk_socket_quota_test.dart:69-119, calls_ui_and_media_test.dart:246-306.
- CallMemoryIndexer (CallsApplication.cs:155-190), its registration (Software.cs:82) and Wave6CallsAndTalkFacts.cs:58: when C-A4's single memory write replaces it.
- The 'Call ended (Ns).' chat post (CallsVoiceAndEndpoints.cs:514-521): with the M2 save step. It posts into a conversation that is made new for each call.
- CallsActiveRooms counter (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:114; CallsScreen.cs:647,675) with the assertion at CallsSteps.cs:131-139,164. It counts clicks, not rooms.
- LiveKitHealthCheck (CallsLiveKitRuntime.cs:595-692): never registered, but D5 cites its config read (:616-622). Delete once D5 drops that; the same key is read at CallsApplication.cs:966.
- SpeechTranscribed (CallContracts.cs:72-77): never emitted, but a public contract type named in Software.cs:33 and package.manifest.json:8. Delete with those texts. Cloud repo not checked.
- MlsSFrameKeyProvider, P2pWebRtcCallTransport and the two metrics they write: only with an edit of WaveCMeshAndCryptoRatchetFacts.cs:119-133 and Stage12E2eeCallsAndSFrameFacts.cs. Rooms decision first.
- MeshDirectCallSignalBroker and its two routes (Software.cs:99; CallsTransports.cs:413-426): with openapi/openapi.json:2800-2822 and Wave6CallsAndTalkFacts.cs:54. Rooms decision first.
- CallRoom grain, invites, JoinCallHandler, LiveKit adapter and host: used by two feature files, CallsSteps.cs:41-89, Wave6CallsAndTalkFacts.cs:39,55-62 and StartCallHandler. ICallRoom is [Shareable].
- CloudRtcCallTransport: the only caller of the cloud route /compute/v1/rtc/token (CallsTransports.cs:300). Ask the cloud repo owner before removing it.
- Cross-brain call sharing (CallArchiveSync, /ai/calls/sync, share verbs at CallContracts.cs:155-159): no producer once rooms are off screen. ICallArchive is [Shareable]; decide with rooms.

## Done when

1. Spec: a scripted voice session that hears one line, speaks one line and closes leaves one record in ICallArchive.ListAsync with a start time, an end time and two transcript lines.
2. Spec, tool changes data: after approval, calls_delete makes ICallArchive.ListAsync omit the call, and a memory search for its text returns nothing (C-A4 forget-by-source).
3. Spec, open screen shows it: with a view observer attached to CallsScreen, saving or deleting a call through the contract produces a new view generation whose list shows the change.
4. Spec, screen click seen by tool: after the screen's Delete and its confirm, calls_list omits the call. The handler and the tool call the same ICallArchive verb.
5. Spec, approval waits: in C's integration host calls_delete changes nothing until 'Allow once'; Deny keeps the call. screen_act on Call, End, Mute, Microphone or Interrupt is refused.
6. Screen test: the rendered tree has no callDock and no Panel inside a Panel, and none of these words: E2EE, SFrame, LiveKit, PersonaPlex, P2P, SFU, Ino, Brain Memory.
7. Goldens (B2) of the 'calls' fixture in both default themes at 1080x720 and 680x500 show no overflow. A C# spec and a Dart test both prove 'a new call starts unmuted'.
8. By hand on a packaged Mac build with the cluster on: a spoken reply, both sides captioned, Interrupt stops the speech, and the call is listed after End. The pull request holds the log.

## Depends on

**Steps of the existing plan**

- D1, D1a: the Hidden state and its refusal at every opener. Used at M1 and flipped to Ready at M2.
- D2, D2a: apply the state and remove Chat's Call button. This brief asks D2 to list Calls as Hidden, not Ready.
- D4, D5, D14: the planned removal of untrue controls, untrue text and unread settings rows in this package.
- A6, A6b: calls and transcripts are saved through grain state (A6). The changed archive shape and the new screen-state key follow A6b's rules.
- B1, B2: a 'calls' view fixture and goldens once the screen is rewritten. B3: the toolbar row stays on one line. B5: one border per level. B11: the copy scan.
- C-C4: the stick-to-end flag on the scroll control, for live captions. C-C5: the delete-confirm pattern. C-C3: dictation shares this package's endpoint and Dart controller.
- C-A1, C-A2: the approval loop and the approval flag on contributed tools, for calls_delete.
- C-A3b, C-A3c: screen read and act; 'calls' joins the screen tool list. C-S1: the person-only key prefix and the pane structure for the one settings row.
- C-A4: one memory episode per call at its end, none with other people on the call, and forget-by-source on delete.
- E4a: the loopback-trust sites in this package (CallsVoiceAndEndpoints.cs:2935,2986,3146) are on E's list. Calls does not fix them on its own.
- F12, F12a: when thinking runs on the cluster, a busy answer must reach the call as one sentence, not a silent retry.
- F10, F11a: they edit the cluster voice client in this package (CallsVoiceAndEndpoints.cs:647-658,1062-1080). They matter to Calls only if cluster speech is offered again.

**Where the existing plan already covers this app, and where this brief differs**

- The D table lists Calls as 'Ready for voice' at M1 (D-honest-apps.md:97) and D2's test expects it listed. This brief says Hidden at M1: the cluster path is unproven and no call is saved.
- D5 shows room join and copy controls when a LiveKit server is configured. This brief removes them: by reading, join never reaches LiveKit (Software.cs:76-80; CallsApplication.cs:620). Read, not run.
- D5 turns 'Copy Link' into 'Copy room name'. With no room controls on screen that button is not needed.
- D5's file list omits the client cases for camera and share (call_media_controller.dart:117-126,131-132) and the spec that asserts the dock (CallsSteps.cs:151-165). Add them.
- D4's file list omits the E2E test that asserts the E2EE button on Calls (Stage12E2eeCallsMeshUxAndCapstoneE2EFacts.cs:36-48,79-81).
- D4 keeps MlsSFrameKeyProvider because a ratchet pins it. Agreed for M1. After D4 its only callers are tests; it waits for the rooms decision.
- C-A4 item 8 already gives Calls one memory write per call. This brief adds: delete CallMemoryIndexer's write too, or each call is stored twice once the recorder is registered.
- C-core-loop.md puts 'the voice tool executor' out of scope. Agreed. This brief promises no tools inside a voice turn.
- F12 gives cluster voice one seat with a busy answer. Agreed. This brief recommends that Calls not take that seat by default, so a team is not limited to one call at a time.
- DESIGN.md non-goals exclude rebuilding video calls. Agreed: rooms and video are under later.

**Shared work no step covers yet**

- An owner decision that DESIGN.md section 10 does not list: the default voice path for Calls. Recommended: speech on the Mac, thinking on the cluster. The other choice is the cluster speech model.
- Only if cluster speech is chosen: the gateway bridge must send the person's words as text and accept an interrupt frame (NvidiaSparkPersonaPlexBridge.cs). No F step covers it.
- A design frame for the new Calls screen. DESIGN.md lists redrawing pages as a non-goal, so the B2 golden is the only reference unless the owner asks for a frame.
- A client-side time format. Caption times are formatted on the server; when the kernel runs on another machine its time zone may differ. B7 covers shortcut and device names only.
- Optional: one shared helper for 'a screen observes a grain', so each app does not copy ChatScreen's subscribe, renew and unsubscribe code (ChatScreen.cs:746-810).

## Size and risks

M1 is S: one attribute, one Chat button, the D4, D5 and D14 deletions and five dead classes. M2 is L: server-side captions and saving, two contract verbs, a full screen rewrite, four tools, a trimmed Flutter controller, and rewrites of three spec files, three C# test files and three Flutter test files. It stays L only because rooms, assistant-started calls, the chat card and cluster speech are left for later. With any of those it is XL, as the checker said. Calls is the last of the M2 apps; if it slips, it stays Hidden and harms nothing else.

- The owner may want the cluster speech model as the headline. Then M2 cannot be Ready: that path has no captions of the person and no interrupt, and no step adds them.
- Speech on the Mac needs voice models downloaded there (perception package) or an OpenAI key. Without either the call cannot start, and the screen must say so plainly.
- Whether the Assistant's tools and memory work inside a voice turn was not confirmed. The chat client is the same one (CallsVoiceAndEndpoints.cs:1010); nothing was run.
- Hidden at M1 differs from the approved-pending D table. If the owner prefers 'Ready for voice', then mute, stale captions, the memory pill and the missing history must be fixed in M1.
- Room server code stays dormant but reachable over HTTP (/ai/calls/join, /mesh/v1/calls). It is kept because its contracts are [Shareable] and the cloud repo could not be read.
- Loopback callers are treated as the owner on /ai/talk, /ai/talk/ticket and /ai/transcribe (CallsVoiceAndEndpoints.cs:2934-2937,2985-2988,3146-3151) until E4a lands.
- Each Flutter window builds its own media controller (ui/lib/shell/intochat_app.dart:89). Two Calls windows could both open the microphone. Allow one call at a time per brain.
- Saved state changes shape: 'calls-screen-v6' holds old captions (CallsScreen.cs:41,162) and the archive stops embedding transcripts. Needs A6b's rule or a clean reset.
- The package is at its 20-file limit (ZeroTrashArchitectureFacts.cs:282) and CallsVoiceAndEndpoints.cs is 3,651 lines. Edits there collide with F10, F11a and F12a.
- Everything here was read in code and in the committed design file. The live screen and the cluster were not reached.

## What the check changed

- Verdict changed from 'ship reduced' to Hidden at M1. The checker was right: on the cluster path the person is not captioned, interrupt is dropped, and nothing falls back (CallsVoiceAndEndpoints.cs:660-683,712-797).
- 'An archive write exists' was wrong. Nothing in production saves a call: CallRecordRecorder is never registered (Software.cs:56-92). History is empty today.
- Engine order corrected: a config key beats the router snapshot (CallsVoiceAndEndpoints.cs:1064-1072), and OpenAI realtime is skipped when local speech models are loaded (:963-966).
- Removed invented kit parts (Page, Toolbar, VirtualList, InlineStatus, Footer). The layout uses DockPanel, MasterDetail, ListItem, ScrollViewer, Banner, EmptyState and ContentDialog, which exist.
- Live update now names what exists: the grain-observer pattern ChatScreen uses. No Follow helper is assumed.
- Tools cut from six to four. calls_start and calls_end are gone: audio starts only from a click in the Flutter window, and the assistant opening a microphone is left for later.
- The new ICalls contract and single grain are dropped. Two verbs are added to ICallArchive and lines stay in ICallTranscript, so a caption batch never rewrites 200 records.
- Room server code is no longer deleted in this slice. It is pinned by an architecture ratchet, two feature files, openapi.json and a cloud route. It moves to an owner decision.
- Deletions are split into safe-now and delete-with. CallDock alone touches nine code files and five test or design files; InoCursorSignals also has two JSON context lines.
- Dropped as not in workstreams A to F: router 'voice seat' state words, the chat summary card, the 'Open in Calls' card, the footer model name, the shared tool-result helpers.
- Dropped the rule 'no text under 12': the exported overline token is 11 (ui/lib/theme/figcraft_tokens.g.dart:772). Dropped the speaker picker: playback ignores the choice.
- Applied the cross-app rulings: Calls is held until voice is proven, Chat's Call button goes until then, one memory entry per call, delete result {kind:'calls.deleted', id}.
- design_vs_real now comes from the committed design file (frames 12048, 12055, 33797), not 'could not read'. Storage wording is 'saved through grain state (A6)'.
