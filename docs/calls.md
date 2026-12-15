# Calls

A call is a LiveKit room with its own identity, hosted by the brain of the participant who started
it, with people and the assistant in it. The call has its own record: every human who speaks is
transcribed, whether or not the assistant is answering.

## The room

`CallRoom` is the aggregate: membership, invites, media and whether the assistant is included. It is
reached through `ICallRoom` and changed through `CallAuthority`, which decides every act for the host,
a participant, an invitee or a friend. The room lives in the brain that hosts the call.

A call is a session, not a thread: `CallId.Mint()` gives each started call its own id, and the LiveKit
room name is that id. Two people starting a call from the same thread therefore get two rooms instead
of sharing one media room and one assistant identity. The thread remembers the call it is in
(`ThreadEntry.ActiveCallRoomId`, `ActiveCallHostBrainId`), so a client reads the room and its host
instead of guessing a room name from the thread id.

`POST /ai/calls/start` configures a room and returns a launch plan. `POST /ai/calls/join` issues a
LiveKit token and, when the caller is the host, starts the assistant. `POST /ai/calls/assistant`
brings the assistant into a room that was started without it: the roster is kept and later turns are
answered. Any participant may ask for it; the room repository decides the act and the host brain
still runs and pays for it. A join may bring the assistant in, and never takes it away: one client's
default cannot mute Ino for the room. The agent participant is always present while the call is
live, so captions, the record and the episodes continue whether or not the assistant can answer.

## Participants

The join token carries `intoChat.role` (`assistant` or `human`) and gives the agent participant the
LiveKit `kind` `agent`. Clients read the role, never an identity prefix. A room whose assistant is
not answering still has that participant in it — it captions and publishes a `capabilities` event
(`answer: false`) so the client never offers Ask Ino for a room that cannot answer. The event is
published again whenever a person joins, so a late joiner is not left guessing.

## Invites

`POST /ai/calls/{roomId}/invite` mints a host-addressed code and answers with a `joinPath`. When
`IntoChatOS:PublicUrl` is configured the path is an absolute address on the deployment's public
origin, because a relative one resolves against whatever origin the sender's client runs on
(localhost on a desktop build). `POST /ai/calls/join-by-invite` redeems it on the host brain.

The shell has one way in besides a deep link: **⌘K → Join a call** takes the shared link or the
bare code and enters the same overlay, through `callInviteCodeFromInput` and
`POST /ai/calls/join-by-invite`. `callInviteCodeFromInput` accepts only what a host can mint
(`{hostBrain}~{roomId}.{secret}`); anything else is reported in the dialog instead of opening a
call that cannot connect. A member already in the thread can also join by room id through
`POST /ai/calls/join`, where `NormalizeRoomId` maps a thread-shaped id to `call-{conversation}`.

## Room size

`CallRoom` has no member ceiling: `Join` adds to the roster and never refuses a person, and a room
holds everyone the host's invite admits. What a deployment can carry — the LiveKit server's
capacity and the one `ParticipantSpeechTranscriber` per human track — is not measured or reported
today: `GET /ai/calls/readiness` (`VoiceReadiness`) answers only whether the cloud, local and
dictation voice paths are ready, and there is no `IntoChatOS:Calls` capacity setting. A constant in
the domain is never the reason a person cannot join.

## Transcription

There is one writer of transcript segments, `LiveKitTranscriptWriter`. A final segment is appended to
the durable `ai.call-transcript` neuron of the host brain and every segment is published on LiveKit's
official `lk.transcription` text stream with `lk.segment_id`, `lk.transcription_final` and
`lk.transcribed_track_id`. The live rail replaces an interim with its final by the segment id.

There is one caption source in every call: the person's own audio track.
`ParticipantSpeechTranscriber` segments each human track and transcribes it with the brain's `Hear`
role, so every person is attributed exactly and no call depends on the realtime model's own
transcription. It publishes rolling interim hypotheses while the person talks and the final line when
the utterance ends. The realtime session keeps no input transcription of its own; the assistant's
reply is the only other producer of segments.

Captions do not depend on the assistant answering: a room whose voice model is unavailable, or that
was started without the assistant, runs the same per-track ear, so its transcript, record and
episodes still exist. When speech-to-text is unavailable the reason reaches the rail and the log
instead of returning silently.

## The assistant in a group

`CallSession` holds who is in the room and whether the assistant answers, built from the room events
and read instead of counting participants at each decision. `CallTurnPolicy` is the only place that
decides whether the assistant speaks:

- **1:1 with the owner** — when a native realtime speech-to-speech model (`ModelRole.Talk`) is bound, it receives the audio and answers on its own turn detection with context and tools assembled by `VoiceContextAssembler`; when `ModelRole.Talk` is unbound (local setup, DGX Spark / `IInferenceConnection`, or cloud TTS), `CascadedBrainResponder` answers the transcribed utterance through `ConversationChatClient` and `ModelRole.Speak`.
- **Group** — audio is never forwarded. A turn addressed to the assistant by name, or one covered by
  Push-to-Ask, is answered from the speaker-labelled transcript by `CascadedBrainResponder`; every other turn is captured only.
- **No answering model** — every turn is captured and none is answered; captions continue.

`CallPrompt` formats the recent lines. Tools follow the speaker, not the room:
`TalkToolDispatcher` allows private owner tools and `run_brain_turn` only when the person starting the
turn is the call host's owner, so "check my CRM" works when the owner asks and a guest cannot reach
the owner's data.

## After the call

`POST /ai/calls/{roomId}/transcript` serves the durable transcript to late joiners and reconnects.

At hang-up the session builds one `CallRecordDto` from the durable transcript and the room roster.
`CallRecordRecorder` stores it in the host brain's `ICallArchive` and enqueues one `CallShareDto` per
**registered** participant; guests get live captions only and no share. The host's own memory episode
is written by `CallMemoryIndexer`.

Each registered participant pulls its pending shares (on the next join through `JoinCallHandler`, or
via `POST /ai/calls/sync`), imports the record into its own `ICallArchive`, writes its own
`IPersonalMemory.RecordEpisode` (Qdrant chunks + the relate graph, `VoiceVideoCall` source,
`OwnerDirect` in a 1:1 call / `SharedParticipant` in a group), then acknowledges the share. The share
is removed on delivery, so the pull is idempotent.

The local archive is read with `GET /ai/calls/archive` (list) and `GET /ai/calls/archive/{roomId}`
(one record). `IConversation.PostCallSummary` still writes the summary card into the conversation.

## Code map

- Domain: `src/IntoChat.OS.Core/Contexts/AI/Calls/Domain` (`CallRoom`, `CallAuthority`, `CallSession`,
  `CallTurnPolicy`, `CallFloor`, `CallTranscriptLedger`, `TranscriptSegment`, `Pcm16Wav`,
  `CallParticipantRole`).
- Application: `src/IntoChat.OS.Core/Contexts/AI/Calls/Application` (`ICallRoomRepository`, `ICallTranscriptWriter`,
  `CallPrompt`, `CallRecordRecorder`, `CallArchiveSync`, `CallMemoryIndexer`, `JoinCallHandler`,
  `StartCallHandler`).
- Infrastructure: `src/IntoChat.OS.Core/Contexts/AI/Calls/Infrastructure` (`CallRoomNeuron`,
  `CallTranscriptNeuron`, `CallArchiveNeuron`, `InoLiveKitSessionHost`, `LiveKitTranscriptWriter`,
  `ParticipantSpeechTranscriber`, `RealtimeVoiceTurnEngine`, `LiveKitAudioBridge`).
- Contracts: `src/Modules/AI/Contracts/Calls` (`ICallRoom`, `ICallTranscript`, `ICallArchive`,
  `CallTranscriptLine`, `CallRecordDto`, `CallShareDto`).
