# Chat

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Ready |
| **State when the core jobs are real (M2)** | Ready |
| **Size of this app's own work** | L |

## Verdict

Chat works today for plain question and answer: send, streaming, stop, edit and the chat list are real code, and the screen already matches the newest design frame. It is not honest yet: on a default install chats are lost at restart, every reply is cut off three minutes after it starts even while text is arriving, a tool step that waits for approval is drawn as done and can never be approved, Attach does nothing, and a deleted chat keeps its messages. The assistant has no chat tools, and the plan bars its generic screen tools from Chat, so it cannot find or read an earlier chat. Most fixes are already steps in workstream C; the gap for the owner's main case is the cluster, where nothing trims a long chat to the model's 12,288 tokens and no step owns that.

## What it is for

Chat is the home window. A person asks the assistant a question or gives it a task on a model they pick (the private cluster, a subscription, or this computer), watches the work, approves risky steps, and returns to earlier chats.

**Closest known product:** Closest to the Claude or ChatGPT desktop app. Different here: answers can come from the team's own cluster, and the assistant's work happens in the person's own apps, with approval inside the chat.

**The jobs it must do for real:**

1. Ask and get a streamed answer on a chosen model; stop, edit and ask again; attach a file.
2. See what the assistant did, and approve or deny a risky step inside the chat.
3. Find, continue, rename and delete earlier chats, with no message lost.

**Why these states:** Chat is the home window and its core loop is real, so Preview or Hidden is not an option. M1 makes it honest by hiding or deleting what does nothing and fixing the reply timer. M2 makes approvals, attach, memory, full history and the five tools real. Ready at M1 holds only if A6 lands: without it chats vanish at restart.

## What is real and what is fake today

**Real**

- Paths are under software/intochat unless a top folder is given. Send saves the message once per client id and starts a turn (chat/Internal/Conversation.cs:246-340).
- Streaming text, thinking, tool steps and progress reach the open screen through an observer on the chat's grain (Conversation.cs:390-492; chat/Internal/ChatScreen.cs:218-281, 309-335).
- Stop cancels the running turn at the dispatcher (Conversation.cs:738-767).
- A failed send stays on screen with Retry, Edit and Remove (ChatScreen.cs:462-514, 1351-1374). Tested in chat/Specs/FailedMessageRetryFacts.cs.
- Edit a message and ask again; delete a message with an inline confirm (chat/Internal/Conversation.CardsAndEdits.cs:122-239; ui/lib/controls/display/ic_chat_bubble.dart:446-471).
- Chat list, new chat, select and delete go through the ChatHistory grain (chat/Internal/ChatHistory.cs:30-58, 192-202; ChatScreen.cs:530-575).
- Titles: from the first message, then a short title from a light model (Conversation.cs:276-287, 603-638).
- The model picker reads the router snapshot and saves the pick (ChatScreen.cs:592-613, 878-882). Cluster models found on the LAN are listed (assistant/Internal/ModelRegistry.cs:538-562).
- The Activity button lists real downloads, background runs and notifications (ChatScreen.cs:904-973, 1071-1080).
- The reply line 'Thought for 1.6s · Used 2 tools' is drawn from recorded steps (Conversation.cs:415-449, 507; ui/lib/controls/display/ic_turn_activity.dart:199-212).
- The layout matches the newest design frame: 264 sidebar, title bar, 760 column, composer (ChatScreen.cs:1041-1056).
- A caller check for shared rooms exists and is tested (Conversation.cs:870-896; chat/Specs/SharedRooms.feature), but no screen creates a room.

**Fake or untrue**

- Chats are not kept across a restart on a default install: grain state falls back to memory (os/IntoChat.Kernel/Hosting/RuntimeHostStorageConfiguration.cs:33-37). A6 fixes it.
- Every reply is failed 3 minutes after it starts, working or not: the timer is set once and never reset (Conversation.cs:108, 169-184, 362). The text already written is thrown away (692-707).
- When that timer fires the model is not told to stop, so the cluster keeps writing an answer nobody sees. FailReplyAsync has no cancel call (Conversation.cs:685-736).
- A tool step that waits for approval is drawn with the 'done' tick and counted as used (ui/lib/controls/display/ic_turn_activity.dart:126-128, 209-210). It never ran.
- Nothing can answer an approval. No product code makes an approval card (assistant/Internal/TurnPipeline.cs:752, 766 make the only cards). Four built-in tools cannot finish from chat.
- Attach does nothing: the button sends no value (ui/lib/runtime/host/control_view_host.dart:336-338) and the handler only sets a status text (ChatScreen.cs:1637-1647).
- Status text is written in 12 places and never drawn (ChatScreen.cs:27, 359-1653; Render at 1012-1057 does not read it).
- Messages past 100 per chat are dropped for good, silently, at three places (Conversation.cs:270-274, 545-549, 720-724; chat/Options/ChatOptions.cs:6).
- Delete chat removes only the list row. The messages, the agent session and stored transcripts stay (ChatHistory.cs:192-202; Conversation.cs:566-578).
- A chat deleted while a reply runs comes back as 'New chat' when the reply ends (ChatHistory.cs:161-164; Conversation.cs:592-593).
- Chat is not remembered: each reply emits an episode signal that no code receives (Conversation.cs:563-587; memory/Internal/BrainMemory.cs:290-301). C-A4 fixes it.
- Dictation sends the transcript as a message with no review and hides errors (ui/lib/runtime/media/call_media_controller.dart:470-486). 'Listening' is a bare toggle (ChatScreen.cs:1649-1654).
- Empty-chat buttons promise a Google Calendar connect and a meeting import (ChatScreen.cs:1026-1037). The plan records that Connect only writes a status line (C-core-loop.md, fact 16).
- Invented values: voice length '0:24' (ChatScreen.cs:1419), 'files' and 'artcraft' (1460), a GridCraft app and icon for a link with no file (Conversation.cs:816, 824).
- 'Switch to local' falls back to a typed-in model id, ollama/llama3.2, when no local model is listed (ChatScreen.cs:1612-1614).
- Picker rows state what no server reported: '1M Multimodal' (assistant/Internal/ModelRegistry.cs:527), 'Connected · PIN-Vault' (407), a fallback Ollama list (437-439).
- A Chat settings row says 'end-to-end encrypted rooms' (chat/Internal/ChatSettingsContributor.cs:19). Messages are stored as plain text (Conversation.cs:86-93). Encryption here: not found.
- Errors vanish with no message: model pick (ChatScreen.cs:603-605), activity actions (677-680), mark read (696-699).
- Replies show the raw model id, not a name (ChatScreen.cs:1293-1296). ReadPageAsync takes sinceRevision and ignores it (Conversation.cs:228-244).

## Design frame against the real screen

- How read. Design: design/IntoChat.figcraft, document.json, page 3934 '10 · App · Chat & Messenger', read in memory with unzip -p. Code: ChatScreen.cs. The live screen was not read.
- design/README.md:28 says not to parse the design file with scripts. The task allowed a read-only look. Confirm these points with the FigCraft tool before acting on them.
- Match. Newest frame 'Chat v1.8 (WarmPaper)': 264 sidebar with brand row, New chat, Search chats, HISTORY; footer with Command Center and profile; 760 column; composer. Code: ChatScreen.cs:1041-1156.
- Match. The design header has the chat title, an Activity pill and 'Call Ino'; the code has the same three (ChatScreen.cs:1066-1087).
- Differs. The v1.8 composer has no mic; the code draws one (ChatScreen.cs:1509). An older frame shows dictated text waiting in the composer with Send; the code sends it at once.
- Differs. The approval frame has three numbered choices ('Approve & Seal in PIN-Vault', 'Allow Once', 'Chat about this instead...'). The code has Allow once and Deny (ChatScreen.cs:1434-1435).
- Differs. The design reply footer shows a model name ('Copy · Google Gemini 2.5 Pro'). The code shows the raw id (ChatScreen.cs:1293-1296).
- Differs. Design attach chips show name and size ('Book1.xlsx · 42 KB'). The code shows whatever string was sent, and Attach is not wired (ChatScreen.cs:1503, 1637-1647).
- Differs. The design shows a live app card inside a reply. The code branch for it has no producer (ChatScreen.cs:1455-1461).
- Differs. The design hint for Command Center is 'Ctrl + /' in every frame. The code prints '⌥Space' when the server runs on a Mac (ChatScreen.cs:1135). B1a fixes who decides.
- Differs. The design header shows the chat title. The code prints 'IntoChat' for an untitled chat (ChatScreen.cs:1062-1064). B8 changes it to 'New chat'.
- Owner's comment on page 3934 asks for the owner settings row and at most a Command Center row with a hotkey in Chat's sidebar. The code has both. The first brief cut them.
- Page 3934 still holds older frames (app tiles in the sidebar, 'RECENT CHATS', a tool card with raw arguments) beside v1.8. The file does not say which frame wins.

## Target screen at M2

```text
+----------------------+---------------------------------------------------+
| [+ New chat]         | Riga trip                  [Rename] [Activity 1]  |
| [Search chats      ] | ------------------------------------------------- |
| HISTORY              |            [Show earlier messages]                |
| > Riga trip      [x] |                    Find flights to Riga, 12 March |
|   Q3 pricing     [x] | Ino                                               |
|   Budget review  [x] | Two options fit. I saved them to a file.          |
|   Old draft      [x] | > Thought for 2 s - Used 2 tools                  |
|                      | [ @riga-flights.md ]                              |
|                      | +- Needs your approval -----------------------+   |
|                      | | Delete chat "Old draft"?                    |   |
|                      | |                      [Deny]  [Allow once]   |   |
|                      | +---------------------------------------------+   |
|                      | Copy - DeepSeek, private cluster                  |
| -------------------- | ------------------------------------------------- |
| Command Center [key] | (!) Private cluster is starting.    [Use Auto]    |
| Owner                | +---------------------------------------------+   |
|   Profile & Settings | | [IntoChat Auto v] [+] Ask Ino.. [mic][Send] |   |
|                      | +---------------------------------------------+   |
+----------------------+---------------------------------------------------+
Sidebar = SplitPane leading side, 264 wide. Right side = DockPanel:
HeaderBar on top, ScrollViewer (760 column) in the centre, composer below.
The cluster line shows only when the picked model cannot answer now.
```

- Same skeleton as today and as the design frame: SplitPane, DockPanel, HeaderBar, ScrollViewer, ChatComposer (ChatScreen.cs:1044-1056). No new kit part is needed.
- Sidebar: New chat Button, SearchBox, ListItem rows with one trailing delete. Footer keeps two rows: Command Center with a key label from the client (B1a) and the profile row.
- Header: chat title ('New chat' when untitled, B8). Actions: Rename (Button plus ContentDialog) and the existing ActivityCenter. No Call button until Calls is Ready.
- Timeline: newest page first, one 'Show earlier messages' Button on top. No virtual list exists in the kit or in workstream B, so paging does that job.
- Tool work: the existing TurnActivity line per reply, collapsed. A waiting step says it is waiting.
- Approval: the existing ApprovalCard with Allow once and Deny (C-A1). Answered by the person only. An expired card has no buttons.
- Changed file or window: the existing HyperlinkPill, made from the tool result (assistant/Internal/TurnPipeline.cs:756-766; ChatScreen.cs:1278-1282).
- Cluster: nothing when it can answer. Otherwise one Banner in the slot the quota banner uses (ChatScreen.cs:1518-1521), with the cluster's own state words from F7 and one action.
- Composer: model button opens the existing Popover with ProviderModelPicker; Attach (C-C2); mic puts text in the draft (C-C3); Send becomes Stop while a reply runs (ChatScreen.cs:1499).
- Delete chat asks first with ContentDialog (C-C5). Delete message keeps its inline confirm.
- States: empty = EmptyState with one sentence and the mascot. Error = Banner that says what happened, what did not change, and one action (design/DESIGN.md:56-59).
- The open screen shows an agent's change through grain observers: Conversation notifies the screen on every save (Conversation.cs:854-860; ChatScreen.cs:283-300). ChatHistory gets the same in M2.
- Controls keep their stable keys (btn:new-chat, textbox:search-chats, thread:{id}, composer:chat, picker:models) so outside agents' screen tools keep working.

## Changes a person will notice

- Delete chat is one click on a trash icon with no confirm (ChatScreen.cs:1123-1125, 558-575). C-C5 adds the confirm.
- After deleting the open chat the screen opens 'main', which may have no list row and can show the deleted chat's old messages (ChatScreen.cs:572; ChatHistory.cs:161-164).
- Rename has a verb and no control (chat/Contracts/IConversation.cs:56).
- Search matches titles only and lives in the screen (ChatScreen.cs:1093-1095). Each keystroke is a round trip that redraws everything (ChatScreen.cs:577-582, 1104).
- Every New chat click stores another empty chat (ChatScreen.cs:531-545).
- With the cluster off the person learns it only after the reply fails, as raw error text (Conversation.cs:704-707).
- Edit and delete failures show raw exception text (ChatScreen.cs:1723, 1760, 1901).
- Attach chips show the raw string that was sent, such as a full path (ChatScreen.cs:1503). C-C2 shows name and size.
- Opening the model picker or Activity waits for 8 reads on the server (ChatScreen.cs:584-589, 646-650, 926-934).
- The picker has a fixed height of 368 and hand-set font sizes 10.5 and 13 (ui/lib/controls/overlays/ic_provider_model_picker.dart:124, 230, 369). B5 owns the type floor.
- The quota box is a bordered Panel around a bordered Banner (ChatScreen.cs:1571-1588). B5's one-border rule applies.
- Chat declares no default or minimum window size (ChatScreen.cs:122), yet B2 plans a golden at Chat's minimum size.
- The shortcut label is chosen by the server's operating system, not the person's (ChatScreen.cs:1135). B1a fixes it.
- The manifest says category App; the screen says System (chat/package.manifest.json:20; ChatScreen.cs:122). Pick one.

**Wording**

- "IntoChat" as the title of an untitled chat (ChatScreen.cs:1063) -> "New chat" (B8)
- "Ask anything, connect Google Calendar, import .ics or .sqlite meeting history, or start a voice call." (ChatScreen.cs:1023, 1197) -> "Ask a question or give a task."
- "Couldn't complete reply: {raw error}" (Conversation.cs:707) -> "The reply could not be finished. Your message is saved. Try again."
- "Turn timed out." (Conversation.cs:176) -> "No answer arrived for 3 minutes, so the reply was stopped. Your message is saved."
- "No AI model provider is configured yet ... place a local GGUF model under ~/.intochat/models/llama-cpp." (Conversation.cs:706) -> "No model is set up. Your message is saved. Open Settings to connect one."
- Banner title "Error" (ChatScreen.cs:1186) -> "Could not load this chat"
- "Save & rerun" (ChatScreen.cs:1251) -> "Save and ask again"
- "Add BYO key" (ChatScreen.cs:1549) -> "Add your own key"
- "Attach file or import meeting history (.ics, calendar.sqlite, plaud.sqlite)" (ui/lib/controls/inputs/ic_chat_composer.dart:282) -> "Attach a file"
- "Muse Glimmer 1.5 Uncensored (1M Multimodal · PGX Spark)" (assistant/Internal/ModelRegistry.cs:527) -> the model's name; a size only if the cluster reports it
- "PGX Spark Cluster", "PGX Spark Connected" (assistant/Internal/ModelRegistry.cs:555, 574) -> "Private cluster"
- "Ollama Local" (ModelRegistry.cs:443) -> "Ollama on this computer"; "On-Device Local" (494) -> "On this computer"; "{n} GGUF ready" (500) -> "{n} models ready"
- "Connected · PIN-Vault" (ModelRegistry.cs:407) -> "Connected"
- "Add your X API key in Settings to use these models. Keys are encrypted in PIN-Vault." (ic_provider_model_picker.dart:285) -> "Add your X key in Settings to use these models."
- "Local models run privately by default" (ic_provider_model_picker.dart:419) -> remove
- "Manage AI Providers…" (ic_provider_model_picker.dart:429) -> "Model settings"
- "No active downloads, orchestrations, or background jobs." (ui/lib/controls/overlays/ic_activity_center.dart:202) -> "Nothing is running."
- Package text "IntoChat AI Chat & Unified Messenger with Provider Router Popover, Live Task Progress, and Inline Neuron UI Cards." (ChatScreen.cs:182) -> "Chat with your assistant."
- "Unified sovereign & shared messaging, chat history, live turn streaming, and interactive cards." (chat/ChatSoftware.cs:26) -> "Chats with your assistant, kept on this computer."

## How an agent uses it

**Today**

- The built-in assistant has no chat tools. ChatSoftware registers only a settings contributor and the screen (chat/ChatSoftware.cs:49-50). It cannot list, read or search chats.
- The built-in assistant cannot read or press any app screen today (DESIGN.md:35). When C-A3b and C-A3c land, Chat is on the fixed never list for acting and off the default list for reading.
- Outside agents on the MCP endpoint reach Chat with screen_read and screen_act on app 'ino' (tests/IntoChat.Tests.E2E/Kernel/McpScreenUserJourneysFacts.cs:94) or with a raw neuron call.
- The desktop client itself sends text through screen act: dictation (ui/lib/runtime/media/call_media_controller.dart:477-482) and 'ask:' commands (ui/lib/shell/intochat_app.dart:247-262).
- The package lists two 'operations', open and send, as text only (ChatScreen.cs:183-187). They are not callable. The apps list shows them (marketplace/Runtime/Workspace/Endpoints/AppsEndpoints.cs:97).
- A message posted by any caller starts a turn with the owner's rights; the right comes from the chat, not the caller (Conversation.cs:293-312, 342-348).
- Tool steps of a reply are saved on the message with name, arguments and output (Conversation.cs:415-449, 507, 537).
- A tool descriptor's 'needs approval' flag is read by no code (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:8). A delete tool added today would run at once. C-A2 fixes it.
- A tool receives only the brain id, not the caller or the current chat (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19).
- The chat list emits a change signal that nothing reads (ChatHistory.cs:168, 201, 249). An open screen learns of list changes only when it re-reads for another reason.

**Target tools**

- chat_list(limit?: 1-50, cursor?) -> {kind:'chat.list', items:[{id, title, updatedAt, lastLine}], nextCursor}. Newest first. Calls IChatHistory.ReadHistoryAsync, as the sidebar does. No approval.
- chat_search(query, limit?: 1-50) -> same shape as chat_list, only chats whose title or last line matches. Calls the new IChatHistory search verb, as the search box does. No approval.
- chat_read(id, limit?: 1-50, cursor?, maxChars?) -> {kind:'chat.thread', id, title, messages:[{id, role, author, text, at}], nextCursor}. Text only. Calls IConversation.ReadPageAsync.
- chat_update(id, title) -> {kind:'chat.thread', id, title}. Renames one chat. Calls IConversation.RenameAsync, as the Rename button does. No approval.
- chat_delete(id) -> asks first: approval card, answered by the owner in person (C-A1, C-A2) -> {kind:'chat.deleted', id}. Calls IChatHistory.DeleteThreadAsync, which by then removes the messages too.

**Example**

Person: "Find the chat where we planned the Riga trip and call it 'Riga trip, March'."
chat_search({query:"Riga"}) -> {kind:'chat.list', items:[{id:'c-81f', title:'Flights and hotel', lastLine:'Two options fit.'}]}
chat_read({id:'c-81f', limit:10}) -> the last 10 messages, text only
chat_update({id:'c-81f', title:'Riga trip, March'}) -> {kind:'chat.thread', id:'c-81f', title:'Riga trip, March'}
The row in the open chat list changes without reopening.
Person: "Now delete the old draft chat."
chat_delete({id:'c-2a0'}) -> the chat shows a card: Delete chat "Old draft"? [Deny] [Allow once]. Nothing is deleted until the person presses Allow once.

## Speed and load

- While a reply streams, the whole view (sidebar plus every message) is rebuilt and sent about every 60 ms (ChatScreen.cs:309-335). Slow the flush to about 5 a second and page the timeline.
- ReadPageAsync returns every message on every refresh (Conversation.cs:228-244). Return the newest page; load older ones on request.
- Each chat change re-reads the whole chat list and the whole chat (ChatScreen.cs:856-875). Re-read only what changed.
- Thinking text, tool arguments and tool output of every old reply ride in every view (ChatScreen.cs:1268-1276). Cap the stored output in M1; with paging the view stays small.
- The full message list is written to grain state on every message, twice per turn (Conversation.cs:269-289, 544-559). Pages end that growth.
- The title call runs inside reply completion for up to 6 s and holds the chat's grain (Conversation.cs:595-600, 613-614). Run it after the reply settles.
- The chat list is saved twice per turn for a preview line (ChatHistory.cs:150-169; Conversation.cs:325, 592-593). Once is enough.
- A saved screen write is used to pass status: after every send, on attach, on voice (ChatScreen.cs:512, 1646, 1653). Save only the open chat id.
- At the cluster's measured 27.6 tokens a second (DESIGN.md:38), the 3-minute timer cuts any answer past about 5,000 tokens. The output limit is 8,192 (assistant/Contracts/AssistantOptions.cs:28).

## Work

**For M1**

1. Land the existing M1 steps that edit Chat: C-C1, C-C3, C-C5, C-S5, C-S6, C-A7a, B1a, B8. The items below are extra. Every edit to ChatScreen.cs goes through workstream C (DESIGN.md 6.9).
2. Hide Attach until C-C2: pass no OnAttach (chat/Internal/ChatScreen.cs:1507). The button is drawn only when it is set (ui/lib/controls/inputs/ic_chat_composer.dart:279).
3. Reply timer: reset it on every stream event, keep the text already written, and cancel the turn when it fires (chat/Internal/Conversation.cs:169-184, 362, 390-492, 685-736).
4. Draw a waiting or running tool step as waiting, not done, with the words 'Needs your approval. Approving arrives in a later build.' (ui/lib/controls/display/ic_turn_activity.dart:126-128, 209-210).
5. Remove the two empty-chat promo buttons and build the empty state once (ChatScreen.cs:1021-1040, 1193-1216). Update tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs:257-264 with it.
6. Call button: the cross-app ruling removes it for the first build; it returns when Calls is Ready (ChatScreen.cs:1081-1086). Keep the Command Center and profile rows (ChatScreen.cs:1128-1145).
7. Cap the stored output of each tool step (Conversation.cs:435, 445) so one large result cannot push the view past 2 MiB (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16-23).
8. Say the 100-message limit out loud until M2 removes it: one line at the top of a chat that reached it (Conversation.cs:270-274; ChatScreen.cs:1158).
9. Delete chat: stop a running reply first, and open the newest remaining chat, not 'main' (ChatScreen.cs:558-575; chat/Internal/ChatHistory.cs:161-164, 192-202).
10. Offer 'Switch to local' only when a local model is listed; drop the typed-in ollama/llama3.2 (ChatScreen.cs:1561-1569, 1612-1614). Update ComputeQuotaPropagationFacts.cs:186.
11. No link pill when neither app nor file is known; drop the GridCraft default (Conversation.cs:816, 824).
12. Show errors that are swallowed today as one Banner line: model pick, activity actions, mark read (ChatScreen.cs:603-605, 677-680, 696-699).
13. Cluster down: one sentence that names the private cluster and says the message is saved, in place of the raw error (Conversation.cs:704-707).
14. Apply delete_now and the copy fixes. Re-take the chat fixture and goldens of B1a and B2 after these changes.

**For M2**

1. Approvals: use the existing ApprovalCard and AnswerCardAsync exactly as C-A1 defines; Chat adds nothing of its own. An expired card has no buttons (ChatScreen.cs:1422-1436).
2. Real delete: DeleteThreadAsync also clears the chat's messages, the saved agent session (assistant/Contracts/IAgentThreadSession.cs:14) and, through C-A4, its episodes (ChatHistory.cs:192-202).
3. Keep every message: remove the three 100-caps (Conversation.cs:270-274, 545-549, 720-724); keep older messages in pages, saved through grain state (A6). ReadPageAsync takes a cursor.
4. Timeline shows the newest page and a 'Show earlier messages' Button; C-C4 keeps the view at the end (ChatScreen.cs:1041, 1158-1378).
5. Search verb on IChatHistory over titles and last lines. The sidebar SearchBox calls it; the in-screen filter goes (ChatScreen.cs:1093-1095; chat/Contracts/IChatHistory.cs).
6. Rename: a header Button opens a ContentDialog with a text field and calls the existing RenameAsync (chat/Contracts/IConversation.cs:56; sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30).
7. Chat list follows changes: give ChatHistory the observer pair Conversation already has (Conversation.cs:119-138) and subscribe the screen (ChatScreen.cs:747-779).
8. New chat/Internal/ChatToolContributor.cs with the five tools, registered in ChatSoftware.cs:44-51. No tool for send, new chat, stop, model pick, attach or approval answers.
9. Attach with name and size chips (C-C2 on B13). Dictated text lands in the draft (C-C3).
10. Cluster line: one Banner above the composer when the picked cluster model cannot answer now; F12a's busy sentence once in the reply (ChatScreen.cs:1518-1521).
11. Reply footer shows the model's name from the router row, not the id (ChatScreen.cs:1293-1296). New chat reuses the open empty chat (ChatScreen.cs:531-545).
12. Run the title call after the reply settles (Conversation.cs:595-600). One chat-list write per turn, not two (Conversation.cs:325, 592-593).
13. Split ChatScreen.cs (1,964 lines) into screen, timeline and composer files. Declare a minimum window size; none is set today (ChatScreen.cs:122).
14. Write the done_when specs. Update tests that bind verbs by name: tests/IntoChat.Tests.Unit/Modules/Chat/ChatWireBindingFacts.cs:18-37, tests/IntoChat.Tests.E2E/Kernel/BootFacts.cs:150-175.

**Later**

- Search inside message text. It needs an index; an unmerged branch (origin/stitch/add-sqlite-fts5-chat-search-...) already tried one.
- chat_send and chat_create tools, with a depth limit: a posted message starts a new owner-trusted turn that could post again (Conversation.cs:293-312, 342-348).
- 'Allow for this chat' (C-A1a), Claude Code and Codex bridges (C-A7b, C-A7c), the 'Worked' button (workstream G, after C wave 2).
- Rooms, friend messages, squads, pins, folders, archive and reactions: decide with Spaces, then build a screen or delete the verbs (chat/Contracts/IChatHistory.cs:27-60).
- Send only the changed bubble while a reply streams. It needs a partial view update in the kit; today each update sends the whole view (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59-72).
- Call button back in the header when Calls is Ready. Voice-to-voice: the owner moved it after GoLive on 2026-12-20 (Jeff's Memory).
- Open one chat from another app by a link. It needs an item id on the window-open signal (sdk/IntoChat.Sdk.UI/Signals/WindowSignals.cs:5-8).
- Chat tools for outside agents over MCP. Today /mcp/{software} does not serve tool contributors (os/IntoChat.Kernel/Mcp/SoftwareMcpCatalog.cs:7-18).
- Live model lists for OpenRouter, Anthropic and Google in place of the typed lists (assistant/Internal/ModelRegistry.cs:52-76).
- Inline chart, diagram and app cards in replies, each with a real producer. The design frames show them; no code makes them today.

## What gets deleted

**Safe to delete in M1**

- ChatScreenInstallModel, its handler and its counter (ChatScreen.cs:76-77, 615-637; sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:164). No sender found in software, sdk, os, tests or ui.
- ReadPageOverride test hook (ChatScreen.cs:170, 819-831, 844-846). Nothing sets it. PostMessageOverride stays: chat/Specs/FailedMessageRetryFacts.cs:62 uses it.
- ChatScreenState.Status, SearchQuery, RouterPopoverOpen and the 12 Status writes (ChatScreen.cs:27-29, 359-1653). Never read. Leave serializer ids 1 to 3 unused (A6b).
- ChatContentBlockDto, ChatMessageDto.Blocks, ReasoningProtectedData (chat/Contracts/ChatTypes.cs:47-56, 79-80). No reader or writer found. Leave ids 18 and 19 unused.
- Card branches nothing produces: voice, video, embedded app, diagram, chart (ChatScreen.cs:1401-1420, 1447-1461). Reword chat/Specs/ChatV5Experience.feature:11-12, which names a ChartCard.

**Delete only together with its replacement**

- Empty-chat promo buttons (ChatScreen.cs:1026-1037, 1200-1211): with the asserts at tests/IntoChat.Tests.Unit/CalendarAndMemoryImportFacts.cs:257-264.
- 'Raise cap' and the ollama/llama3.2 fallback (ChatScreen.cs:1553-1558, 1612-1614): with C-S5 and the asserts at tests/IntoChat.Tests.Unit/ComputeQuotaPropagationFacts.cs:160, 185, 186, 241.
- Call button (ChatScreen.cs:1081-1086): with the Calls brief's M1 state. Refresh the fixture at ui/test/neuron_ui/chat_shell_layout_geometry_test.dart:113.
- Direct-send dictation (call_media_controller.dart:475-482) and ChatScreenToggleVoice's bare toggle (ChatScreen.cs:1649-1654): with C-C3 and ui/test/neuron_ui/calls_ui_and_media_test.dart:214-241.
- Status-only attach handler and raw-path attachments (ChatScreen.cs:1637-1647): with C-C2, which replaces both.
- The three Chat settings rows (chat/Internal/ChatSettingsContributor.cs:17-19): in the one pass of C-S1 and D14, after each key is traced through ChatOptions.
- MaxRecentMessages, its three cap sites and its validator (chat/Options/ChatOptions.cs:6; ChatOptionsValidator.cs:15-18; Conversation.cs:270-274, 545-549, 720-724): with M2 paged storage.
- In-screen title filter (ChatScreen.cs:1093-1095): with the M2 search verb.
- Room, friend, squad, pin, folder, archive and reaction verbs (chat/Contracts/IChatHistory.cs:27-60; IConversation.cs:44): only with their specs and a check of the private cloud repo.
- Name table in ResolveModelLabel (ChatScreen.cs:1910-1951): when the label comes from the router row; chat/Specs/ChatV5Experience.feature:7 expects 'IntoChat Auto'.
- Typed cloud model list (assistant/Internal/ModelRegistry.cs:52-76): only with live model listing for those three providers. It is their only model source today.
- AnswerCardAsync, the approve and deny signals and the approval branch (Conversation.CardsAndEdits.cs:9-67; ChatScreen.cs:79-83, 1422-1436): only if C-A1 replaces them. As written, C-A1 builds on them.

## Done when

1. M1, person, packaged Mac build with A6: send a message, quit the app, open it again. The chat and its messages are there.
2. M1, view spec: a new empty chat has no attach button, no Call button, no 'Connect Google Calendar' and no 'Import meeting history'. Its header reads 'New chat'.
3. M1, chat spec with a fake clock: a reply that gets an event every 30 s for 5 minutes is not failed. One with no event for 3 minutes is failed, keeps its text, and the dispatcher gets a cancel.
4. M1, widget test: a tool step with status approval_required shows no 'done' tick and is not counted in 'Used N tools'.
5. M1, person on the LAN: with the cluster on, a message on a cluster model streams an answer and runs one tool. With it off, one sentence names the private cluster and says the message is saved.
6. M2, integration host (C-A0a): the assistant calls chat_update. The next view read of an already open Chat screen shows the new title, with no Open call.
7. M2, integration host: chat_delete shows an approval card and the chat still exists. After Allow once by the owner, its messages, its agent session and its episodes are gone.
8. M2, chat spec: a chat given 300 messages returns all 300 across pages. The first view holds the newest page and 'Show earlier messages', and its JSON is under 500 KB.

## Depends on

**Steps of the existing plan**

- A6: saved grain state on every launch path. Without it 'keeps chats' is untrue. A6b: serializer ids of removed state fields are never reused.
- C-C1, C-C3, C-C5, C-S5, C-S6 (M1): Manage link, dictation into the draft, delete confirm, 'Raise cap' removal, the encrypted-rooms wording.
- C-A7a (M1) and F6 (M1): a picker with no entry that lacks a client, and real context sizes for cluster models.
- B1a, B2, B8 (M1): shortcut label from the client, Chat fixture and goldens, 'New chat' as the untitled header. B5: one border per level and the type floor in the picker.
- D1 and D1a: the readiness property, so Chat's buttons never open a hidden app.
- F7 (M1): a truthful cluster status. F12a (M2): a busy answer shown once in the reply. F14 (M2): the desktop reads the cluster's status.
- C-A0, C-A0a, C-A1, C-A2 (M2): session kept across turns, the integration host, the approval card loop, the approval flag honoured. chat_delete ships only after C-A2.
- C-A4 (M2): replies stored in memory, and 'forget this thread' by source, which real delete calls.
- C-C2 on B13 (M2): Attach with content, not paths. C-C4 (M2): the timeline follows new messages.
- C-S1 with D14: the one pass that removes settings rows nothing reads.

**Where the existing plan already covers this app, and where this brief differs**

- Already covered, not re-planned here: delete confirm (C-C5), dictation review (C-C3), Manage link (C-C1), attach (C-C2, B13), approvals (C-A1, C-A2), memory (C-A4), scroll (C-C4).
- Goes further: real delete. C-A4 forgets a thread's episodes; this brief also clears the messages and the saved agent session, which stay on disk today (ChatHistory.cs:192-202).
- Goes further: the reply timer, the 'done' tick on a waiting step, the 100-message drop and the tool output cap are in no existing step.
- Goes further: five typed chat tools. The plan gives the assistant three fixed screen tools, but C-A3c puts Chat on the never list, so typed tools are the only way into Chat.
- Goes further: Attach is hidden in M1. The plan wires it in M2 (C-C2) and leaves a dead button in the M1 build.
- Disagrees with the first brief, agrees with the plan: the chat approval card and AnswerCardAsync stay. C-A1 reuses them; the first brief deleted them.
- Open disagreement: the cross-app review cut Chat's mic. C-C3 keeps dictation with review in M1 and C-V1 tests it. This brief follows C-C3 until the owner says otherwise.
- F-spark.md:221 keeps queue position out of the chat. This brief adds only one state line before sending, and needs a state value no step provides yet.
- D13 says chat already draws the Markdraw tool's result as a card. No code maps it: cards are made only at assistant/Internal/TurnPipeline.cs:752 and 766.
- DESIGN.md:59 lists a redesign of all screens as a non-goal. Chat's M2 screen keeps today's skeleton; the change is removals plus four small parts.

**Shared work no step covers yet**

- M1 gap: until C-A1 (M2), a tool that needs approval ends the reply with no way to answer (assistant/Internal/TurnPipeline.cs:295-312). Keep those four tools off the belt in M1, or say so.
- Trim a long chat to the model's context. F asks C for it (F-spark.md:862); no C step does it. The cluster model has 12,288 tokens (eng/spark/docker-compose.pgx1.yml:91).
- One cluster state value in the router snapshot, using F7's words, so Chat can show one line before sending. Today there is only free text (sdk/IntoChat.Sdk.AI/Registry/IModelRegistry.cs:70).
- A wording pass on picker rows in the assistant package (ModelRegistry.cs:407, 443, 494, 500, 527, 555, 574). F6 and C-S1 cover other files only.
- One result and error shape for typed tools. No helper exists; each contributor writes JSON strings by hand (sdk/IntoChat.Sdk.Tools/ISoftwareToolContributor.cs:15-19).
- Later: serve typed tools to outside agents, an item id on the window-open signal, and a partial view update for streaming. None is in workstreams A to H.

## Size and risks

L for the chat package alone: 3,884 lines of source, five tools, paged message storage, real delete, a chat-list observer and about ten test files to update. The M1 part is small to medium. Paged storage is the largest single item. It is XL if the shared steps it waits for are counted (A6, B13, C-A0 to C-A4, C-C2, F7, F12a, F14).

- ChatScreen.cs has one owner (C) and many editors: B1a, B8, C-C1 to C-C5, C-S5, C-A1, C-A4, G's 'Worked' button and this brief. Without one order they collide.
- Cluster chat can still fail after M2: up to 12 tool descriptions plus history must fit in 12,288 tokens, and nothing trims history. F6 will then refuse the turn as too long.
- IConversation is marked shareable with shared verbs (chat/Contracts/IConversation.cs:24-62). The private cloud repo could not be checked, so M1 and M2 add verbs and remove none.
- Paged storage is new backend work, not wiring. It should start only after A6 fixes the store, and old chats must load unchanged.
- Real delete crosses three packages (chat, assistant, memory). If one part fails, deleted text stays. The spec must check all three.
- Calls writes spoken lines into chats as assistant messages authored 'user' (calls/Internal/CallsVoiceAndEndpoints.cs:488-491). 'Who said it' is wrong in those chats. Owner: the Calls brief.
- The design file was read by script, against design/README.md:28. Page 3934 holds several generations of frames; a frame other than v1.8 may be the intended one.
- If A6 slips, M1 Chat is Ready on paper and loses every chat at restart. The build must say so, as A6 already requires.
- Dictation depends on the transcribe endpoint in the Calls package (CallsVoiceAndEndpoints.cs:2925). If Calls is switched off, the mic must go with it.

## What the check changed

- One verdict became two states: Ready at M1 (honest, less shown) and Ready at M2 (core jobs real). Work is split the same way.
- Removed invented kit parts (Page, Toolbar, VirtualList, InlineStatus, ContentState, Screen.Follow). None exists (sdk/IntoChat.Sdk.UI/Controls; Screen.cs:53-76). The layout uses existing controls.
- Tools cut from 8 to 5. Dropped chat_send, chat_create, chat_stop and the claim that /mcp/chat serves them. The checker was right: contributors are not served over MCP.
- Approvals: the first brief deleted the chat card and used the confirmations inbox. Reversed. C-A1 builds on the chat card, and no code enforces the approval flag yet.
- 'Chat already feeds memory' was wrong. The episode signal has no receiver (C-core-loop.md fact 7). Moved to fake.
- 'Saved' was wrong for a default install: state is in memory until A6.
- Reply timer restated. It does not end only stuck replies: it fails every reply at 3 minutes and leaves the model running. Confirmed at Conversation.cs:169-184, 362, 685-736.
- New finding: a step waiting for approval is drawn as done (ic_turn_activity.dart:126-128). New finding: a chat deleted mid-reply comes back (ChatHistory.cs:161-164).
- Kept the Command Center and profile rows. The owner's comment in the design file and the 2026-12-20 'portal' decision (Jeff's Memory) both ask for them.
- Deletions corrected: kept PostMessageOverride, the typed cloud list, room specs and quota buttons until their tests or steps move. Five items are now safe for M1.
- The design file was read this time. The code matches frame 'Chat v1.8', so M2 is not a rebuild. The first brief had no design evidence.
- Checker points not taken: its 'hold' verdict (the two-milestone split answers it) and wiring Attach to the desktop picker in the first build (B13 owns attach, in M2).
- Mic kept with review (C-C3) where the first brief and the cross-app review cut it; listed as an open disagreement for the owner.
