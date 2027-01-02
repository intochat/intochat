# Spaces

> Part of the [app product briefs](00-index.md). Shared work is owned by the [production readiness design](../production-readiness-and-sharing/DESIGN.md); step ids such as `B4` or `C-A1` refer to its workstream files.
> Read from code on 2027-01-02. Nothing was built or run.

| | |
| :--- | :--- |
| **State in the first honest build (M1)** | Deleted |
| **State when the core jobs are real (M2)** | Deleted |
| **Size of this app's own work** | M |

## Verdict

Nobody can use Spaces today. The window is a stage set: fixed servers, channels and roster, messages kept only in the window's own saved state, and an "@Ino" reply that is one canned sentence with no model call. The invite link has no handler, its signing key is random per process, and the assistant switch shows success even when the backend call fails. The real parts are a members-and-roles grain that no product code creates, and a friends directory that Calls and the relay depend on but that has no screen and no test. The plan builds no message store and no way to reach a second person before pairing (M3), so delete the fake window now, test the friends directory, and bring Spaces back later on Chat's shared rooms.

## What it is for

Spaces is where a small team talks in named channels, with an assistant that sees that space and nothing private.

**Closest known product:** Slack or Discord channels. The AI-native part: the assistant is a listed member with room-only access, and an admin can remove it. Today that removal only changes a key group (Space.cs:229-246); no message is encrypted with it.

**The jobs it must do for real:**

1. Talk with invited people in a channel: a message reaches their machines and is still there after a restart.
2. Bring people in and out: create a space, invite by code, see who is a member, remove someone.
3. Ask the assistant about this space only, and let an admin remove it for everyone.

**Why these states:** The Spaces window is deleted at M1 and stays absent at M2; the package stays loaded, because it holds the friends directory that Calls and the relay use (SpacesSoftware.cs:66-70). Nothing in the window is reusable: its messages, servers, channels, roster, invite and assistant reply are all local or fixed text. No core job can be real before M3: the plan builds no message store for Spaces (D-honest-apps.md, Not in scope), every install shares the brain id 'owner' until E2, and pairing arrives with E7. A space with only you and the assistant is Chat. The plan's step D2 only hides the screen; this brief deletes it in the same change, because D1a breaks the same tests either way and a hidden fake is still trash. If the owner does not give licence to delete (DESIGN.md section 10, decision 5), D2's Hidden stands at M1 and the same deletion runs at M2. Spaces returns Later as a new screen. Owner's memory (2026-12-18) already records that Spaces 'exists but works poorly'.

## What is real and what is fake today

**Real**

- Paths are relative to the repo root. Bare file names are in software/intochat/spaces. Nothing was built or run; every line is read from code.
- The Space grain saves title, channels and members and publishes spaces.changed on every write (Space.cs:20-31,48-58; ISpace.cs:66-69).
- Adding a channel or issuing an invite needs Admin or Owner, and an invite cannot carry a higher role than its issuer (Space.cs:98-103,128-138). Tested by spaces.feature:3-8.
- The invite check rejects a changed role, a wrong space and an expired time, inside one running process (SpaceInviteSigner.cs:21-46). A join cannot raise an existing member's role (Space.cs:160-164).
- The consent call adds or removes the assistant from a key group when the mesh key service is loaded (Space.cs:229-246; software/intochat/mesh/MeshSoftware.cs:114).
- The key group itself is unit tested apart from Spaces: removing the assistant changes the group secret (tests/IntoChat.Tests.Unit/Mesh/Stage11MultiDeviceSyncAndE2eeSpacesFacts.cs:49-60).
- Friends directory: make, redeem and revoke friend codes, unfriend, lock-out after misses, pinned keys (FriendDirectory.cs:57-132; FriendRoster.cs:37-51,106-125).
- Every friend action requires the owner in person; an agent caller is refused (Internal/Friends/PersonActs.cs:12-27; FriendDirectory.cs:205-209).
- Friend codes resolve between two brains on one kernel (FriendDirectory.Redeem.cs:18-19) and through a relay when one is configured (FriendDirectory.Redeem.cs:20-31).
- The package supplies the friend check Calls uses (SpacesSoftware.cs:68-70; CallsDomain.cs:31) and the owner lookup and friends list the relay uses (os/IntoChat.OS/Bus/Relay/BrainRelayKeyDirectory.cs:70,133).
- The screen saves its view state: chosen channel and draft text (SpacesScreen.cs:77,264-269).
- Outside this package, Chat has shared rooms with a participant check and a room-only assistant (chat/Internal/ChatHistory.cs:127-148; Conversation.cs:343-345,870-895). Only a Spec creates one.
- An outside agent can already read and press this screen: screen_read and screen_act exist on the kernel MCP endpoint (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:51-77).

**Fake or untrue**

- Messages live in the window's saved state, not in a grain (SpacesScreen.cs:35,277-278,303). The Space grain has no message field (Space.cs:20-31).
- Two demo messages are seeded and saved on first open (SpacesScreen.cs:85-89,107-114).
- Servers, channels and the default selection are fixed text (SpacesScreen.cs:29-30,83,129-130). No space exists behind either server tab.
- Picking 'Design Guild' changes the subtitle, the grain the consent call hits and the id signed into the invite (SpacesScreen.cs:155,313,337). It lists no other channels or messages.
- Every person's message is signed 'Owner' with an invented id (SpacesScreen.cs:278). The '@Ino' reply is one canned sentence; no model is called (SpacesScreen.cs:281-291).
- The invite is signed by the screen, skipping the grain's role check (SpacesScreen.cs:337 against Space.cs:117-142). The signing key is random per process (SpaceInviteSigner.cs:10).
- The link 'intochat://space/join' has no handler: not found. '24h Friend Code' is 8 characters of the invite nonce behind 'IC-24H-' (SpacesScreen.cs:339) and cannot be redeemed.
- The consent switch swallows grain errors and still shows a success banner with its own epoch number (SpacesScreen.cs:310,318-330).
- The screen starts at 'allowed, epoch 1' (SpacesScreen.cs:38-39); the grain starts at 'not allowed' (Space.cs:28). The first 'Revoke' removes nobody (Space.cs:242) yet the banner says 'cryptographically evicted'.
- After a restart the key group is gone (native/intochat_net/src/mls.rs:16) and the grain skips re-creating it (Space.cs:231-234), so add or remove throws and the screen hides it. Read from code, not run.
- 'The assistant cannot read the room' has no backing: no code in the package encrypts or reads a message with the group key (not found).
- No product code calls InitializeAsync, CreateChannelAsync, CreateInviteAsync, JoinWithSignedInviteAsync or CrystallizeChannelSkillAsync; only Specs do (SpacesSteps.cs:80-81,90,104,205-206).
- InitializeAsync has no check: any caller can run it again and replace members and channels (Space.cs:66-87). A join with no verified caller replaces a member record by typed name (Space.cs:159-170).
- The channel 'skill' export stores a four-line header with no messages (Space.cs:195-196).
- Huddle buttons only open Calls (SpacesScreen.cs:146-148). The roster is four fixed badges; 'Sizzy' and 'Vex' are copied from the design frame (SpacesScreen.cs:203-206; design nodes 33132, 33134).
- Settings shows 'Max channels' and 'Max members'; the grain never checks them (SpacesSoftware.cs:23-27; SpacesSettingsContributor.cs:13-14; Space.cs:89-115,144-175).
- Settings toggle 'Allow Room-Safe AI in Shared Spaces' writes a flag nothing else reads (settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:180-184; settings/Internal/SettingsScreen.cs:55,467).
- package.manifest.json names scripts/spaces.cs (missing), says SandboxScript where code says HostTrusted, and alias 'ISpace' where code says 'spaces.space' (lines 9,15,19-21; SpacesSoftware.cs:48; ISpace.cs:74).
- Two version values: 1.6.0 on the screen bundle (SpacesScreen.cs:98) and 1.0.0 on the package and manifest (SpacesSoftware.cs:33). The bundle text promises 'Voice Huddles' (SpacesScreen.cs:99).
- Tests pin the fake: scenario 3 asserts the link, 'IC-24H-' and 'SharedRoomOnly' (SpacesSteps.cs:181-193); the Stage11 E2E asserts 'OpenMLS Epoch' screen text (lines 39-49,71-81).
- The friends directory has no test and no screen: nothing in tests/ or in any Specs folder calls it (not found).
- The open window follows no signal: a change made in the grain by anyone else never reaches it (no subscription in SpacesScreen.cs).

## Design frame against the real screen

- How read. Design: the committed file design/IntoChat.figcraft, document.json read in memory; page node 4634, frames 32971 (light) and 33247 (dark). The live FigCraft tool was not used (401).
- How read. Real: the Render method in SpacesScreen.cs:116-249, as code. No running screen was read.
- The page title says 'Spaces (5 States)'. One state is drawn, once light and once dark (nodes 32971, 33247). No empty, loading, error or invite frame exists.
- Frame: a 1160x720 window with a 230 sidebar, a 608 feed and a 280 right pane (nodes 32971, 32988-32990). Code declares no window size and nests one split pane in another (SpacesScreen.cs:75,210-219).
- Frame sidebar: 'CHANNELS', four channels and a footer '● IntoChat Core · Mesh' (33100-33104, 33093). Code adds server tabs, a primary 'Invite People' button and a huddles group (SpacesScreen.cs:125-148).
- Frame channels: design-system, orleans-runtime, release-v11, incidents (33121, 33102-33104). Code: #general, #design-v5, #architecture (SpacesScreen.cs:83).
- Frame header: channel name and '12 members · ● Huddle' (33122-33123). Code: 'Server: id' subtitle, a status pill, an epoch badge and a consent button (SpacesScreen.cs:155-165).
- Frame messages are plain lines with author and time (33106, 33128). Code wraps each message in a bordered panel with two badges and no time (SpacesScreen.cs:173-186).
- Frame shows a Linear issue card in the feed (33107, 33125-33126). Code has no link cards.
- Frame composer is one field with 'Send' inside (33109-33110). Code has a text box plus a separate primary Send button and a longer placeholder (SpacesScreen.cs:188-196).
- Frame right pane 'Space Pulse': '● Live', a pinned note and three agents with states (33111-33134). Code: four badges titled 'SPACE PULSE · ONLINE', no pinned note (SpacesScreen.cs:198-208).
- The frame has no invite dialog. Code has one (SpacesScreen.cs:222-246).
- The frame breaks house rules: colour-only dots for Live, Huddle and the footer (33112, 33123, 33093; design/DESIGN.md:17) and a Windows caption drawn inside the window (32983).

## Target screen at M2

```text
RETURN SCREEN (Later, after M3 pairing). No Spaces window at M1 or M2.
Native title bar. Inside: page frame (B4), one toolbar row, one split.
+------------------------------------------------------------------------+
| Acme team · # design    3 members        [Search] [Members] [Invite]  |
+-------------------+----------------------------------------------------+
| Acme team       v | Mira  10:02                                        |
| Channels          | Shipping the pricing page today.                   |
| # general         |                                                    |
| # design       3  | Assistant  10:03                                   |
| # releases        | Three open points in this channel: ...             |
|                   |                                                    |
| New channel       | Tomas  10:05                                       |
|                   | Looks good.                                        |
|                   |                                                    |
|                   | You  10:06   Not sent. Your text is kept. [Retry]  |
|                   +----------------------------------------------------+
|                   | Message # design                           [Send]  |
+-------------------+----------------------------------------------------+
Members (side drawer): Mira · Owner / Tomas · Member [Remove] /
  Assistant · Room only [Remove].  Invite: one code, time left, New code.
Trouble only (banner above the feed): "Not reachable. New messages
  arrive when it is back." [Try again]
Empty: "No spaces yet" / "Create a space, then invite someone."
  [New space]
```

- This is the screen for the return. Only parts that exist in sdk/IntoChat.Sdk.UI/Controls today are used, plus the page frame that step B4 adds as a host default.
- No window buttons are drawn. The native title bar is the only title bar (DESIGN.md section 11).
- Toolbar row = HeaderBar (Layout.cs:128): title 'space · # channel', subtitle member count, actions SearchBox (Inputs.cs:243), Members and Invite as plain buttons.
- Sidebar and content = one SplitPane with a fixed leading width (Layout.cs:120). The root column sets MaxWidth 0 so the feed uses the full window (B4).
- Sidebar rows = ListItem with Selected for the active channel and TrailingBadge for an unread count, the only badge (Display.cs:60). The space switcher is a MenuAnchor.
- Feed = ChatBubble rows with AuthorName; a failed send uses Failed and ErrorText (Display.cs:77). Composer = ChatComposer (Inputs.cs:805). These are the controls Chat uses (chat/Internal/ChatScreen.cs:1497).
- Members = Drawer, closed by default (Overlays.cs:13), with ListItem rows: name, role as subtitle. The assistant is one row, 'Assistant', caption 'Room only'.
- Remove member asks in a ContentDialog (Overlays.cs:30). Invite, join and adding or removing the assistant carry the person-only mark from C-S1, so screen_act refuses them (C-A3c).
- Status = Banner with one action, shown only when something is not normal (Display.cs:152). Empty = EmptyState with one button (Display.cs:31). No epoch number, no engine names.
- One primary action: Send. Enter sends. Section labels and sizes come from exported tokens, never from a number in code.
- Screen state keeps only: active space, active channel, open drawer, unsaved draft. Typing uses ShowEphemeral (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59).
- Lists and messages are read from the grain when a window attaches (Screen.cs:211) and after each own action. Other people's messages arrive through the shared live-update work.
- A feed page is 50 messages with a 'Load earlier' row. A virtual list control: not found in the kit, and none is assumed.
- Control keys are named and stable for the screen tools: spaces.channel.<id>, spaces.composer, spaces.send, spaces.members, spaces.invite, spaces.channel.new.
- The design frame is redrawn before any screen code: Members in place of 'Space Pulse', no drawn caption, no colour-only dots, empty and error states added.

## Changes a person will notice

- At M1 the fix is removal. The items below are rules for the return, each tied to a fault in today's screen.
- One primary action. Today four controls can be primary at once: Invite People, the active channel, Send and Enable Room-Safe AI (SpacesScreen.cs:133,143,165,196).
- The active channel is a selected row in a list, not a button that changes variant (SpacesScreen.cs:138-143).
- One split, with members in a drawer. Today a split pane sits inside a split pane, plus a titled panel (SpacesScreen.cs:198-219).
- No success banners such as 'Posted to #x.' (SpacesScreen.cs:303). The screen speaks only when something failed.
- A failed send stays in the feed marked 'Not sent' with Retry and the text kept. Never show success for a call that threw (SpacesScreen.cs:318-330).
- Author and time on every message, taken from the grain. Today a message has no time at all (SpacesScreen.cs:19-25).
- The invite is one real code from the grain with its time left and 'New code'. No link is shown until something can open it.
- The assistant is a member row with Remove, which asks the person. It is not a header switch with a status pill and an epoch badge (SpacesScreen.cs:156-165).
- Unknown space and channel ids are refused. Today open and select-channel accept any text (SpacesScreen.cs:251-265).
- Status is words with an icon, shown only when not normal. No colour-only dot (design/DESIGN.md:17).
- Keyboard: composer focused on open, Tab in reading order, Esc closes the drawer, arrow keys move through channels.

**Wording**

- Package description 'Encrypted community and team Spaces with signed invites and CAS-grounded skill crystallization.' (SpacesSoftware.cs:45) -> 'Friends list and friend codes. No window.'
- Manifest 'IntoChat Spaces' / 'Group spaces, shared conversation threads, and member presence signals.' (package.manifest.json:7-8) -> regenerated from the descriptor (D3)
- Settings row '24h Friend Invite Code' -> removed (D2a)
- Settings row 'Allow Room-Safe AI in Shared Spaces' -> removed (C-S1)
- Marketplace 'Link notes to Tasks, Spaces, and Chat threads' (marketplace/Internal/MarketplaceStoreCatalog.cs:448) -> drop 'Spaces' (D11 owns the card)
- Return screen: 'Invite People' -> 'Invite'
- Return screen: 'TEXT CHANNELS' -> 'Channels'
- Return screen: 'VOICE HUDDLES', 'Daily Standup', 'Design Pairing' -> removed (voice lives in Calls)
- Return screen: 'Server: intochat-core' -> removed (internal id)
- Return screen: 'Room Assistant · SharedRoomOnly' -> 'Assistant', caption 'Room only', shown in Members only
- Return screen: 'Revoke Room-Safe AI' / 'Enable Room-Safe AI' -> 'Remove assistant' / 'Add assistant'
- Return screen: 'OpenMLS Epoch #3' -> removed
- Return screen: 'Message #design-v5 (mention @Ino for SharedRoomOnly assistant)...' -> 'Message # design'
- Return screen: 'Share this signed E2EE mesh invite link or 24-hour Friend Code. ...' -> 'Share this code. It works once and expires in 24 hours.' (only when both are true)
- Return screen: 'SPACE PULSE · ONLINE' -> 'Members'
- Return screen: 'Room-Safe AI cryptographically evicted (OpenMLS Epoch #4).' -> 'Assistant removed.' Add 'It can no longer read this space' only once messages use the group key.
- '@Ino · Room only' (sdk/IntoChat.Sdk.AI/Agents/SharedRoomAgentPolicy.cs:18) -> 'Assistant'. The constant is shared with Chat rooms, so workstream C owns the change.

## How an agent uses it

**Today**

- No typed tools. SpacesSoftware registers no tool contributor (SpacesSoftware.cs:55-72), so the built-in Assistant cannot list, read or post. It can only open the window (window_open).
- An outside agent on the kernel MCP endpoint can read and press the screen with screen_read and screen_act (os/IntoChat.Kernel/Mcp/Tools/ScreenTools.cs:51-77). The E2E test reads it that way (lines 35-38).
- A post made that way (signal spaces.ui.send-message, SpacesScreen.cs:56-57,272-278) lands only in that window's local list. No grain, person or other app sees it.
- One declared operation, 'open' (SpacesScreen.cs:100-103). It takes a channel id and accepts any text (SpacesScreen.cs:44-45,251-257).
- The expert path, neurons_call on spaces.space, reaches the grain. No space is ever created by the product, so a read returns an empty space (Space.cs:60-64).
- Through that path an outside agent could run InitializeAsync, which has no check (Space.cs:66-87). Friend actions are safe: they refuse any caller that is not the owner in person (PersonActs.cs:12-27).
- No record of who acted: every message says 'Owner' (SpacesScreen.cs:278). Opening at a space, channel or message: not found.
- After M1: no screen and no tools. window_open, screen_read and screen_act for 'spaces' must answer 'not available' (D1a, extended to unknown ids).

**Target tools**

- spaces_list(cursor?) -> {kind:'spaces.list', items:[{id,title,memberCount,unread}], nextCursor}. Read only. Later only; M1 and M2 ship no Spaces tools.
- spaces_read(id) -> {kind:'spaces.space', id, title, channels:[{id,name,unread}], members:[{id,name,role}], assistantOn}. Read only.
- spaces_message_list(id, channelId, cursor?, limit<=50) -> {kind:'spaces.message_list', items:[{id,author,createdBy,at,preview}], nextCursor}. Read only.
- spaces_message_search(query, id?, cursor?) -> the same list shape with spaceId and channelId per hit. Searches Spaces only; recall across apps is memory_search.
- spaces_message_send(id, channelId, text) -> {kind:'spaces.message', id, channelId, at, createdBy:'assistant'}. Asks first: the text leaves this computer.
- spaces_member_delete(id, memberId) -> {kind:'spaces.member_deleted', id}. Asks first: it removes a person from the space.

**Example**

Today and through M2: Person: "Post this in Spaces." Assistant: "Spaces is not in this build." Nothing opens and nothing is sent.
After the return: Person: "Tell the design channel the pricing page ships Friday."
Assistant\: spaces_list() finds 'Acme team'; spaces_read(id) finds channel 'design'.
Assistant\: spaces_message_send(id, channelId, text). The chat shows a card: "Send to 3 people in # design?" with Allow once and Deny (C-A1).
The person presses Allow once. The message is saved by the same verb the Send button calls and shows in the open window as sent by Assistant.
Not possible for the Assistant, by tool or by screen: create an invite, join with a code, add or remove the assistant, delete a space. Those are for the person only.
Creating a space or a channel has no typed tool; the Assistant does it through the generic screen tools, and screen_act asks first (C-A3c).

## Speed and load

- Today each keystroke in the message box saves the whole state, every message included (SpacesScreen.cs:35,190-195,268-269). At M1 this goes with the screen.
- Today the message array grows without limit inside saved screen state and every render filters all channels (SpacesScreen.cs:118-121,277-303). Gone at M1.
- Today the first open writes state only to seed two demo messages (SpacesScreen.cs:110-113). Gone at M1.
- M1 result: one screen grain fewer and one saved state blob fewer ('spaces-screen-v5', SpacesScreen.cs:77).
- Return: typing a draft uses ShowEphemeral, with no save per keystroke (sdk/IntoChat.Sdk.UI/Screens/Screen.cs:59). The draft is saved on send or when typing stops.
- Return: read one page of one channel from the grain, 50 messages, as Chat reads pages (chat/Internal/ChatScreen.cs:840-845). No message bodies in saved screen state.
- Return: subscribe to changes only while a window is open (Screen.cs:211-213) and refresh once per change notice.
- Return: keep the view far below the 2 MB cap (sdk/IntoChat.Sdk.UI/Runtime/ScreenViewCodec.cs:16). No attachments in the view.

## Work

**For M1**

1. Paths are relative to the repo root. Bare file names are in software/intochat/spaces (Contracts, Internal, Internal/Friends, Specs). 'E2E' = tests/IntoChat.Tests.E2E/Kernel.
2. In the D2 change, delete Internal/SpacesScreen.cs and its three registrations (SpacesSoftware.cs:41,60-62). Nothing is declared Hidden because nothing is left to hide.
3. Same change: delete ISpacesScreen and the UI import (ISpace.cs:3,107-108), scenario 3 (spaces.feature:14-18; SpacesSteps.cs:31-34,135-197) and the counter sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:102.
4. Same change: delete E2E/Stage11MultiDeviceSyncE2eeSpacesAndP2pSharingE2EFacts.cs (its one test reads fake screen text) and drop 'spaces' from E2E/KernelFullSystemDurabilityFacts.cs:13; rename All18AppScreens.
5. Delete the channel 'skill' export (Space.cs:45,177-207; ISpace.cs:46-52,97-100) with scenario 2 (spaces.feature:10-12; SpacesSteps.cs:27,30,49,199-218). Keep state id 5 reserved.
6. Delete the three unused channel kinds (ISpace.cs:10-12). Keep TextThread = 0.
7. With D14: delete SpacesSettingsContributor.cs and its registration (SpacesSoftware.cs:63). Also delete SpacesOptions and its validator by moving the package class to plain ISoftware (SpacesSoftware.cs:21-34,52-53).
8. With D3: regenerate package.manifest.json from the descriptor (missing script, wrong isolation, alias 'ISpace') and delete software.json, a byte-identical copy.
9. With D2a and C-S1: the Settings row '24h Friend Invite Code' and the toggle 'Allow Room-Safe AI in Shared Spaces' with its flag and handler go (SettingsWorkspaceAndSystemPanes.cs:175-184; SettingsScreen.cs:55,467).
10. Tell the truth in what stays: reword the package description and the project description, which promise encryption, signed invites and 'skill crystallization' (SpacesSoftware.cs:45; IntoChat.Software.Spaces.csproj:5).
11. Remove project references the package stops using. Line 18 (Sdk.AI) is used only by the screen and scenario 3; check lines 21, 23, 24 and 25 by build (IntoChat.Software.Spaces.csproj).
12. Leave Space.cs, SpaceInviteSigner.cs and scenario 1 untouched in M1. Their fate is an M2 decision that needs a search of the private cloud repo.
13. Gates for this change: Release build, architecture tests, the Spaces Specs, and the Kernel AOT publish, because package wiring changes (AGENTS.md section 4, gates 1 to 4).

**For M2**

1. No Spaces window at M2. The work is to prove what stays and to remove the rest.
2. Add Specs for the friends directory in Specs/: a code made on brain A and redeemed on brain B makes both friends; a used code fails; misses lock out; unfriend clears both sides (FriendDirectory.cs:57-132).
3. Add one test that Calls admits a friend and refuses a stranger through the real friend check (Internal/Friends/FriendsRuntimePorts.cs:25-32; software/intochat/calls/Internal/CallsDomain.cs:31,74-80).
4. Decide the Space grain with the owner. Search the private cloud repo for ISpace first; the vision puts standalone Spaces in the Cloud tier (VISION.md:48).
5. Recommended: delete Space.cs, SpaceInviteSigner.cs and ISpace.cs with scenario 1, and edit tests/IntoChat.Architecture.Tests.Unit/WaveCMeshAndCryptoRatchetFacts.cs:110-112. No product code calls them.
6. If kept instead: refuse a second InitializeAsync (Space.cs:66-87), stop a join replacing a member by typed name (Space.cs:159-170), re-create the key group when missing (Space.cs:231-234), and test on the grain.
7. Set the package title to what it holds, for example 'Friends' (SpacesSoftware.cs:44). Keep the id intochat/spaces so the settings key IntoChatOS:Software:intochat:spaces does not move.
8. Design: mark the Spaces frames as not built (design/IntoChat.figcraft page node 4634, frames 32971 and 33247) and drop Spaces from the B10 picture list.
9. Docs, through A15: correct docs/specs/product-spec.md:36, which lists Spaces as a shipped messaging mode.

**Later**

- Spaces returns only after M3: unique brain id (E2), tunnel and envelopes (E4, E5), pairing (E7) and scopes (E8). Before that a second person cannot be reached.
- One message store. A channel is one Chat shared-room conversation (software/intochat/chat/Internal/ChatHistory.cs:127-148). No second chat engine in the Spaces package.
- A space directory grain: list, create and read spaces; members and roles; a map from channel to conversation. Saved through grain state (A6).
- Invites built on the friends roster or E7 pairing: signed with a durable key, usable once, checked on the other machine. Today's per-process signer is not reused (SpaceInviteSigner.cs:10).
- The new screen from the sketch, redrawn in FigCraft first, with named controls so the Assistant's screen tools can read and act on it (C-A3b, C-A3c).
- Messages from other people appear in the open window through the observer pattern Chat uses today (software/intochat/chat/Internal/ChatScreen.cs:195-200,762-775), made shared.
- The six typed tools, on the same contract verbs the screen calls. Send and member removal ask first (C-A1, C-A2).
- The room assistant is Chat's room-only authority (software/intochat/chat/Internal/Conversation.cs:343-345). Decide first whether one admin may switch it on for all members.
- Voice stays in Calls. Spaces gets no huddle buttons; a channel may link to a call once Calls has shared rooms (critic ruling: Calls owns voice).
- Search stays inside Spaces. Recall across apps is memory_search (critic ruling). Shared decisions go to memory only as room-scoped entries, never into a private memory.
- Remove the test caller hook from production code once the test harness supplies the caller (Space.cs:271-278, if the grain still exists).
- Flutter leftovers decided once with the other removed apps: 'spaces' icon entries (ui/lib/theme/ic_asset_resolver.dart:115; ic_icon.dart:218) and two icon files. The return needs them.

## What gets deleted

**Safe to delete in M1**

- Internal/SpacesScreen.cs, whole file, with its registrations (SpacesSoftware.cs:41,60-62). Other users found only in the three tests listed below; none in software/, sdk/, os/, ui/.
- ISpacesScreen and the UI import (ISpace.cs:3,107-108). Only users: SpacesScreen.cs:80 and SpacesSteps.cs:163, both deleted with it.
- Scenario 3 and its steps (spaces.feature:14-18; SpacesSteps.cs:31-34,135-197). It asserts the fake link, the fake code and jargon text. spaces.feature.cs is generated and not in git.
- tests/IntoChat.Tests.E2E/Kernel/Stage11MultiDeviceSyncE2eeSpacesAndP2pSharingE2EFacts.cs, whole file. Its one test asserts fake screen text. No other file names it.
- 'spaces' in tests/IntoChat.Tests.E2E/Kernel/KernelFullSystemDurabilityFacts.cs:13. Edit once, in the same change that drops the other removed apps from that list.
- Counter SpacesMessages (sdk/IntoChat/Telemetry/IntoChatTelemetry.cs:102). Only readers: SpacesScreen.cs:279 and SpacesSteps.cs:144,152,184, all deleted above.
- Channel 'skill' export: Space.cs:45,177-207 and ISpace.cs:46-52,97-100, with scenario 2 (spaces.feature:10-12; SpacesSteps.cs:27,30,49,199-218). No other caller found.
- Channel kinds BroadcastFeed, VoiceStage, CanvasPin (ISpace.cs:10-12). No reader in software/, sdk/, os/, tests/, ui/. The private cloud repo could not be checked.
- Internal/SpacesSettingsContributor.cs. Its only user is the registration at SpacesSoftware.cs:63 (step D14).
- software.json: byte-identical to package.manifest.json; the loader reads only the manifest name (os/IntoChat.OS/Provisioning/Software/SoftwareCatalog.cs:10). Step D3.
- The script entry in package.manifest.json:19-21. scripts/spaces.cs does not exist. Step D3 regenerates the file.

**Delete only together with its replacement**

- SpacesOptions and its validator (SpacesSoftware.cs:21-31): only with the package class moved to plain ISoftware (SpacesSoftware.cs:34,52-53), as software/intochat/settings/Software.cs:20 does.
- Settings row '24h Friend Invite Code' (settings/Internal/Panes/SettingsWorkspaceAndSystemPanes.cs:175-179): in D2a. E7 adds a true pairing row later.
- Settings toggle 'Allow Room-Safe AI in Shared Spaces' with its flag and handler (same file :180-184; settings/Internal/SettingsScreen.cs:55,467): in C-S1. Keep serializer id 17 reserved.
- Test caller hook 'db.test.caller' (Space.cs:271-278): only when the test harness supplies the caller. Scenario 1 needs it today (SpacesSteps.cs:52-57,78,88,101,115). TaskLedger.cs:223 has the same hook.
- Space.cs, SpaceInviteSigner.cs and ISpace.cs: only with scenario 1 and its steps, an edit to WaveCMeshAndCryptoRatchetFacts.cs:110-112, and a search of the private cloud repo (M2).
- Project references in IntoChat.Software.Spaces.csproj (lines 18, 21, 23, 24, 25): each only after a build shows no user is left. Line 18 loses its last users with the screen and scenario 3.
- Package title 'Spaces' and capability 'spaces@1' (SpacesSoftware.cs:44,49): rename only with the M2 grain decision. No reader of 'spaces@1' found in this repo.
- The words 'Spaces Invite Modal' in a test title (ui/test/productivity_v5_suite_test.dart:116): rename when ui/ is next touched, with the Flutter gates.
- The Spaces frames in design/IntoChat.figcraft (page node 4634; frames 32971, 33247): mark as not built or remove in the B9a session, together with dropping Spaces from the B10 list.

## Done when

1. M1: the D2 list test on a default device returns no 'spaces' tile, and the MCP tool screen_list returns no 'spaces'.
2. M1: a test shows window_open with 'spaces' and 'app.spaces' publishes no open request and answers 'not available'; a stored pin or tab for 'spaces' is absent from the projected shell.
3. M1: git grep over software/, sdk/ and tests/ finds none of: SpacesScreen, ISpacesScreen, SpacesMessages, 'spaces.ui.', 'intochat://space', 'IC-24H-' in the Spaces package, CrystallizeChannelSkill, SpacesOptions.
4. M1: a screen test of the Settings People pane finds no text containing 'Spaces', 'Room-Safe' or 'Friend Invite Code'.
5. M1: the D3 manifest test passes for intochat/spaces (id, isolation, aliases match the descriptor; no script entry) and git ls-files finds no software/intochat/spaces/software.json.
6. M1: Release build, architecture tests, the Spaces Specs (scenario 1 still green) and the Kernel AOT publish pass. KernelFullSystemDurabilityFacts passes without 'spaces'.
7. M2: new Specs pass: a friend code made on brain A and redeemed on brain B lists each as the other's friend; the same code fails a second time; unfriend removes both entries.
8. M2: a test shows Calls admits a caller who is a friend and refuses one who is not, using the real friend check from this package.

## Depends on

**Steps of the existing plan**

- D1, D1a: the shared tile filter and the refusal at every opener. Spaces leaves every list and every opener through them.
- D2: the change that applies states to every package. This brief deletes the Spaces screen in that change and fixes the two E2E tests it breaks.
- D2a: removes the Settings row that advertises Spaces and drops saved pins and tabs that point at a screen that is gone.
- D3: regenerates the Spaces manifest from the descriptor, deletes software.json, and adds the manifest test.
- D14: deletes the two Spaces settings fields that nothing reads.
- C-S1: deletes the 'Allow Room-Safe AI' toggle, which only changes screen state, and defines the person-only mark the return screen needs.
- A6: saved grain state, so the friends roster survives a restart in a packaged build.
- B1: Spaces leaves the fixture list in the same change that deletes the screen, as B1 already requires.
- A15: corrects the product spec and vision lines that list Spaces as shipped.
- Later: E2, E4, E5, E7, E8 (reach and admit a second person); C-A1, C-A2 (ask first for send and member removal); C-A3b, C-A3c (screen tools); B4 (page frame); B9a, B10 (redrawn frame).

**Where the existing plan already covers this app, and where this brief differs**

- D decision table and D2 say 'Spaces: screen Hidden, package stays loaded'. This brief agrees on the package and goes further on the screen: delete the file. Nothing in it can be bound later.
- D4 keeps an allow-list reason 'screen is Hidden' so Spaces may keep untrue strings. With the screen deleted, Spaces needs no allow-list entry.
- D2's file list does not name the two E2E tests that read 'spaces' (Stage11 E2E; KernelFullSystemDurabilityFacts.cs:13). Both fail once the screen is refused or gone, hidden or deleted.
- D's scope says specs that pass by finding demo strings are rewritten or deleted. No D step names Spaces scenario 3 (spaces.feature:14-18). This brief deletes it.
- D14 deletes the two settings fields. This brief also removes the SpacesOptions class behind them, which nothing reads.
- D (Not in scope) and DESIGN.md section 3 exclude a Spaces message store and a Spaces rebuild. This brief agrees and puts the rebuild in Later, after M3.
- D fact 27 says the OS relay uses the friend checks. More exactly: Calls uses the friend check (CallsDomain.cs:31); the relay uses the owner lookup and the friends list (BrainRelayKeyDirectory.cs:70,133).
- B1 lists 'spaces' among the first nine fixtures and B10 lists Spaces for a reference picture. Both drop Spaces until the return.
- E7 pairs devices; the friends directory pairs people by code. E-trust-spine.md:563 keeps the friends roster as optional. The return must choose one way to bring a person in.
- D says live push to an open screen is not designed (D-honest-apps.md:863). The return cannot ship without it; see needs_new_shared_work.
- Critic ruling applied: posting is spaces_message_send and removal is spaces_member_delete; search stays inside the app; Calls owns voice; storage is grain state (A6).

**Shared work no step covers yet**

- An app id with no registered screen must be refused like a Hidden one. Today window_open publishes for any id (CapabilityRoutingContextProvider.cs:426-432) and saved pins stay (WorkspaceProjectionEndpoints.cs:244-246).
- Live update of an open screen from a backend change, as one shared helper. Smallest mechanism today: Chat's hand-written grain observer with a 3-minute renewal (ChatScreen.cs:195-200,762-775). Needed for the return.
- A Chat contracts project or an SDK seam, so another package can use shared-room conversations. Package-to-package references are capped at zero (IdealArchitectureRatchetFacts.cs:15,44-50). Needed for the return.
- Who acted, person or assistant, recorded on each write and set by the test harness, so the 'db.test.caller' hook can leave production code (Space.cs:271-278; TaskLedger.cs:223).
- One JSON shape for typed tool results and errors, built once, so apps do not hand-write result strings. No existing step covers it.
- Open an app at an item (space, channel, message). window_open takes an app id and a file path only (CapabilityRoutingContextProvider.cs:381-383). Needed for the return.
- One confirm pattern for a person's own destructive click, such as Remove member. ContentDialog exists (sdk/IntoChat.Sdk.UI/Controls/Overlays.cs:30); no rule says when to use it.

## Size and risks

M covers M1 and M2 together, with D1 to D3, D14 and C-S1 landed. M1 is deletion in about 12 files: 6 in the package, 1 SDK telemetry file, 2 E2E tests, the csproj, the feature and steps files, plus the Kernel AOT gate. M2 is two new test groups for the friends directory and the grain decision, which adds an architecture test edit. The first brief said S; it counted one screen file and missed scenario 2, the counter, the options class and the friends tests. The return (Later) is XL and is not in this size: it needs pairing, a Chat contracts split, live update, six tools and a new screen.

- The friends directory lives in this package. Removing the package, not just the screen, breaks the Calls friend check and the relay's key lookup (SpacesSoftware.cs:66-70).
- The friends directory has no test. M1 deletes code around it with only the build and the AOT publish as a safety net, until the M2 Specs exist.
- Between M1 and M2 the Space grain stays reachable by outside agents through neurons_call, with InitializeAsync unguarded (Space.cs:66-87). It holds no product data today.
- The private cloud repo could not be checked. The vision places standalone Spaces in the Cloud tier (VISION.md:48), so it may use ISpace. Search it before the contract is deleted.
- Existing installs: the saved blob 'spaces-screen-v5' stays orphaned in storage, and a saved pin or tab for 'spaces' is not filtered today (WorkspaceProjectionEndpoints.cs:244-246).
- The owner asked to polish every app. Spaces vanishes at M1 and M2. That needs his explicit yes, under DESIGN.md section 10, decision 5.
- Return: if Spaces gets its own message store the product has two chat engines. The Chat contracts split is the precondition.
- Return: Chat's shared-room participant check trusts caller fields the sender fills in and treats an empty caller as the owner (Conversation.cs:249,870-873). Fix before rooms cross machines.
- Return: today's invites can be used many times until expiry (no nonce record, Space.cs:144-175) and die on restart (SpaceInviteSigner.cs:10). Redesign; do not reuse.
- Return: one admin decides for all members that a model may read their messages (Space.cs:215-222). Per-member consent is an open product decision.
- Nothing was built or run for this brief. The restart fault in the key group is read from code. The live screen and the live design file were not read.

## What the check changed

- States mapped to the plan: GoLive and Return became M1 Deleted, M2 Deleted, Later rebuild, tied to steps D1a, D2, D2a, D3, D14, C-S1. The brief no longer re-plans hiding, settings rows or the manifest.
- Reason corrected. 'Cannot be real on one machine' was wrong: two brains on one kernel can pair (FriendDirectory.Redeem.cs:18-19). The real reasons: no message store, no space list, no pairing before M3.
- Dropped 'consent survives a restart' from the real list. The test reads screen text only, and after a restart the key group is gone while the grain skips re-creating it (Space.cs:231-234).
- Added faults the first brief missed: InitializeAsync is unguarded, a join can replace a member record, and the first 'Revoke' removes nobody while the banner says 'evicted'.
- Deletions made safe. The skill export goes only with scenario 2; the counter only with scenario 3; SpacesOptions only with the move to plain ISoftware; the test caller hook stays for scenario 1.
- The half-hold is closed. The Space grain gets an M2 decision, delete or fix, after a search of the cloud repo. The first brief kept it with no caller and no fixes.
- Added missing work: tests for the friends directory and the Calls friend check, the two E2E tests, the unused Settings flag, and refusal of unknown app ids.
- Removed invented kit parts (Page, Toolbar, Inspector, VirtualList, Follow helper, RefreshFromDomainAsync on the base). The sketch uses HeaderBar, SplitPane, ListItem, ChatBubble, ChatComposer, Drawer, Banner.
- Removed the drawn window buttons from the sketch and the fixed type size; the native title bar and exported tokens rule.
- Tools cut from 8 to 6 and renamed by ruling: spaces_message_send, spaces_member_delete, spaces_message_search. Creating a space or channel goes through the screen tools. None ship before the return.
- Live update: named Chat's grain observer as the smallest mechanism that exists, and listed a shared helper as new shared work, because workstream D states live push is not designed.
- Facts corrected: two version values, not three; 'Sizzy' and 'Vex' come from the design frame; the 256 KB view budget was not found (the cap is 2 MB); the E2E uses screen_read plus an HTTP post.
- 'Design Guild changes nothing but the subtitle' corrected: it also changes which grain the consent call hits and the id signed into the invite (SpacesScreen.cs:313,337).
- Done checks made testable: dropped the repo-wide word search that Mesh, Calls and the mascot list would fail, the two-machine one-second check, and the unreadable invite check.
- Size raised from S to M.
