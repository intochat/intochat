# Calls

A call is a LiveKit room, hosted by the caller's brain, with people and the assistant in it. The call
has its own record: every human who speaks is transcribed, whether or not the assistant is answering.

## The room

`CallRoom` is the aggregate: membership, invites, media and whether the assistant is included. It is
reached through `ICallRoom` and changed through `CallAuthority`, which decides every act for the host,
a participant, an invitee or a friend. The room lives in the brain that hosts the call.

`POST /ai/calls/start` configures a room and returns a launch plan. `POST /ai/calls/join` issues a
LiveKit token and, when the caller is the host, starts the assistant. `POST /ai/calls/assistant`
brings the assistant into a room that was started without it: the scribe is replaced and the roster
is kept.

## Participants

The join token carries `intoChat.role` (`assistant` or `scribe`) and gives agent participants the
LiveKit `kind` `agent`. Clients read the role, never an identity prefix. A scribe is a
transcription-only agent that joins when the assistant is not in the room; it is not Ino.

## Transcription

There is one writer of transcript segments, `LiveKitTranscriptWriter`. A final segment is appended to
the durable `ai.call-transcript` neuron of the host brain and every segment is published on LiveKit's
official `lk.transcription` text stream with `lk.segment_id`, `lk.transcription_final` and
`lk.transcribed_track_id`. The live rail replaces an interim with its final by the segment id.

There is one caption source per call:

- **1:1.** `RealtimeVoiceTurnEngine` consumes the realtime model's own input transcription
  (`InputAudioTranscriptionDelta`, `.Completed`, `.Failed`). Its audio is already going to the model,
  so the provider's transcript is the live caption source.
- **Group or scribe-only.** `ParticipantSpeechTranscriber` segments each human audio track and
  transcribes it on its own, so every person is attributed exactly and the assistant never needs a
  mixed stream. It publishes rolling interim hypotheses while the person talks and the final line when
  the utterance ends.

When speech-to-text is unavailable the scribe logs the reason instead of returning silently.

## The assistant in a group

In a group the assistant does not hear audio. It receives the speaker-labelled transcript and answers
only when addressed by name or while someone holds Push-to-Ask. `CallPrompt` formats the recent lines;
the model that answers is still the realtime session, so its reply is written by the same transcript
writer.

Tools follow the speaker, not the room. `TalkToolDispatcher` allows private owner tools and
`run_brain_turn` only when the person starting the turn is the call host's owner, so "check my CRM"
works when the owner asks and a guest cannot reach the owner's data.

## After the call

`POST /ai/calls/{roomId}/transcript` serves the durable transcript to late joiners and reconnects. When
the session ends, `IConversation.PostCallSummary` writes the call summary card into the conversation
and indexes one memory episode per participant brain the host can reach, with `OwnerDirect` trust in a
1:1 call and `SharedParticipant` trust in a group.

## Code map

- Domain: `src/Modules/AI/Calls/Domain` (`CallRoom`, `CallAuthority`, `CallFloor`,
  `CallTranscriptLedger`, `TranscriptSegment`, `CallParticipantRole`).
- Application: `src/Modules/AI/Calls/Application` (`ICallRoomRepository`, `ICallTranscriptWriter`,
  `CallPrompt`, `JoinCallHandler`, `StartCallHandler`).
- Infrastructure: `src/Modules/AI/Calls/Infrastructure` (`CallRoomNeuron`,
  `CallTranscriptNeuron`, `InoLiveKitSessionHost`, `LiveKitTranscriptWriter`,
  `ParticipantSpeechTranscriber`, `RealtimeVoiceTurnEngine`, `LiveKitAudioBridge`).
- Contracts: `src/Modules/AI/Contracts/Calls` (`ICallRoom`, `ICallTranscript`, `CallTranscriptLine`).
