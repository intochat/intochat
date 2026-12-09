# Calls: ownership, transcripts, and a DDD refactor

Status: investigation + first refactor slice on `fix/memory-import-scripts-and-call-floor`.

This document explains why the call/transcript area is hard to reason about, where the
friend-call failure comes from, what the official frameworks expect, and three code-oriented
refactor options. It ends with the option this branch implements and the follow-ups.

---

## 1. What exists today

### 1.1 The four identities hidden inside `hostBrain`

A call currently has one overloaded parameter, `hostBrain`, which means all of these at once:

| Identity | Who it really is | Where it is used |
| --- | --- | --- |
| Conversation host | The brain that owns the `ConversationNeuron` for the thread | `CallsEndpoints.TryResolveSharedCallTarget`, `ChatThreadSummaryDto.HostBrainId` |
| Call/media host | The brain that owns the `CallRoomNeuron` and the LiveKit agent | `ICallRoomRepository` every method, `JoinCallHandler`, `InoLiveKitSessionHost` |
| Payer | The brain whose `ModelRole.Talk` / `Hear` / `Speak` credentials fund the call | `VoiceClients.Talk(hostBrain)`, `ParticipantSpeechTranscriber(brainId: hostBrain)` |
| Memory sink | The brain that stores the post-call episode | `ConversationNeuron.IndexCallEpisodeMemoryAsync` |

For a DM **you created**, all four are your brain, and the code works.

For a DM **your friend created** (a remote-hosted thread), the conversation host is your
friend's brain, but the HTTP request and the kernel running the agent are yours. The code
then tries to make your kernel act as the owner of your friend's brain:

```csharp
// StartCallHandler (before this branch)
var targetBrain = hostBrain ?? caller.Brain;      // friend's brain
var isHostCaller = targetBrain == caller.Brain;   // false
if (!isHostCaller) { includeIno = false; }
...
await rooms.ConfigureAsync(targetBrain, ...);     // writes a neuron in the friend's brain
```

The authority layer refuses that cross-brain write:

```csharp
// src/Modules/Identity/Authority/BrainAuthorityDecisions.cs:28-31
if ((!sameBrainSystem && (person is null || state.AccountId != person.Account) && !circleMember)
    || state.BrainId != brain)
{
    return CallDecision.Deny(CallDenial.OutsideWorkspace,
        "The target scope does not match this brain.");
}
```

The failure surfaces as the call-stage pill in the screenshot: the agent either never joins
(`agentDispatchError`) or joins and immediately errors (`ino.call.events` error packet), so the
transcript rail stays on “Live transcript will appear here.”

### 1.2 Who transcribes today

There are **three** transcript paths in the tree:

1. **Realtime input transcription** — `TalkEndpoint.BuildSessionOptions` sets
   `TranscriptionOptions { ModelId = gpt-4o-transcribe }`. `RealtimeVoiceTurnEngine` reads
   `InputAudioTranscriptionCompleted`. This only runs when audio is forwarded to the realtime
   session (`CallFloor.Route == Assistant`, i.e. 1:1 or Push-to-Ask).
2. **Per-participant STT** — `ParticipantSpeechTranscriber` runs a VAD segmenter and calls
   `voiceClients.Hear(hostBrain)` per utterance. This runs when `Route == Transcribe`
   (group calls) and in the scribe-only room.
3. **Client-side STT** — `LiveKitCallController.publishLocalTranscript` publishes a
   `transcript` packet on `ino.call.events`, but the server's `OnDataReceived` only decodes
   `ino.call.control`; the packet is never persisted. It is effectively dead code today.

The UI also listens to three transports:

- `ino.call.events` data packets (`handleDataReceived`),
- `lk.transcription` text streams (`registerTextStreamHandler`),
- the deprecated `TranscriptionEvent` (`handleTranscription`).

So “who does the transcript?” has no single answer in the code. The honest answer is:
**whichever path happened to be active, on the host brain's credentials.**

### 1.3 Who pays today

- `InoLiveKitSessionHost.RunRoomSessionAsync` calls `voiceClients.Talk(hostBrain)`.
- `ParticipantSpeechTranscriber` calls `voiceClients.Hear(hostBrain)`.
- `TalkEndpoint.BuildSessionOptions` adds a second STT model (`gpt-4o-transcribe`) to the
  realtime session.

Therefore the **call host brain pays** for the realtime model, the per-speaker STT, and TTS.
A guest pays nothing for the call itself. Memory embeddings are paid by each brain that stores
its own episode (local Ollama or the brain's configured embedder).

### 1.4 Why memory is not reliably per-participant

`ConversationNeuron.IndexCallEpisodeMemoryAsync` already enumerates the conversation members
and the call participants, but it entered the **conversation host's** module scope for every
target:

```csharp
// before this branch
if (Sup.PersonalMemory(targetBrain) is not { } personalMemory) { continue; }
using var _ = Sup.OwnModuleIfForeign();   // still the conversation host's brain
await personalMemory.RecordEpisode(...);  // target brain's neuron
```

The proxy call to the target brain's `ai.personal-memory` is made as the conversation host, so
the target brain's authority rejects it and the `catch` logs it at debug. The host's memory is
written; the guest's is not.

---

## 2. What the official docs say

### 2.1 LiveKit transcriptions are text streams, not a custom packet

From [LiveKit Agents — Text and transcriptions](https://docs.livekit.io/agents/build/text/):

> Transcriptions use the `lk.transcription` text stream topic. They include a
> `lk.transcribed_track_id` attribute and the sender identity is the transcribed participant.

> The `TranscriptionReceived` client event and the `publish_transcription()` method are
> deprecated. They use a separate delivery mechanism from text streams.

From [LiveKit — Sending text](https://docs.livekit.io/transport/data/text-streams/):

> Participants who join a room after a stream has been initiated will not receive any of it.
> LiveKit does not include long-term persistence for text streams. All data is transmitted in
> realtime between connected participants only.

Implications for us:

- `ino.call.events` is a private data-packet protocol, not the framework's transcript channel.
  It works, but it is not what the SDK's `TranscriptionEvent` / `useTranscriptions` consumers
  expect.
- If we switch to `lk.transcription`, we must also persist the transcript ourselves (LiveKit
  will not). We already do that via `CallRecord` → `CallSummaryDto` → personal memory.
- Late joiners do not get earlier transcript text. If the UI should show the full transcript
  to a late joiner, it must read our persisted transcript, not only the live stream.

### 2.2 OpenAI realtime transcription is a separate session and is billed to the key owner

From [OpenAI — Realtime transcription](https://platform.openai.com/docs/guides/realtime-transcription):

> Use realtime transcription when your application needs text from a microphone, call, or
> other live audio stream without a spoken assistant response.

> Create a short-lived client secret in an authenticated request handler on your server. Keep
> `OPENAI_API_KEY` on the server.

Implications:

- The realtime conversation session can carry `audio.input.transcription` (our
  `TranscriptionOptions`), and that transcription is billed to the key that opened the session.
- A transcription-only session (`intent=transcription`) is the right tool if we want captions
  without an assistant. It is a **different** session type from the conversation session.
- If each participant should pay for their own captions, the server must mint a short-lived
  transcription credential per participant and the client must open its own transcription
  session. That is a product decision, not something the current single-agent design does.

### 2.3 Agent dispatch is per room and per worker

LiveKit's agent dispatch creates a worker job for a room; the worker is a participant in that
room. It does not make a kernel in brain A able to act as the owner of brain B. This is why the
agent must be hosted by the brain whose owner it acts as. Our `IInoCallAgentHost` is an
in-process host, so “the brain that runs the agent” and “the brain that owns the call” must be
the same brain.

---

## 3. The main source of complexity

> **The call room is modeled as a neuron inside the conversation host's brain, but a call is a
> multi-tenant session owned by the caller. The code compensates with a `hostBrain` parameter
> on every port, three authorization checks, four representations of the same room, and a
> transcript that exists only as a side effect of the assistant session.**

Concretely:

- `CallRoom` is rehydrated/mapped in `CallRoomNeuron.Rehydrate`, `ToPersistedState`,
  `ToSnapshot`, `NeuronCallRoomRepository.FromSnapshot`, and the `ICallRoomRepository`
  default methods. That is five places to change for one field.
- `ICallRoomRepository` is a repository with default methods that contain application logic
  (`DefaultConfigureAsync`, `DefaultJoinParticipantAsync`), while the real implementation
  throws `NotSupportedException` for `SaveAsync`. The port is not a port.
- `CallRoomNeuron` repeats the authorization decisions that `NeuronCallRoomRepository` also
  makes, with different fallbacks.
- The transcript has four shapes: `CallRecord` lines, `CallCaptionEntry` (UI),
  `CallSummaryDto` / `CallTranscriptLineDto`, and `MemoryTurnChunkInput`.
- The transcript's lifecycle is tied to the assistant session. If the assistant does not
  join, nobody transcribes.

---

## 4. Options

### Option A — Minimal surgery: keep one brain, add an explicit `CallHost`

**Idea:** keep the `CallRoom` aggregate where it is, but make the call host explicit and never
derive it from the conversation. The caller's brain hosts the call, runs the agent, and pays.
The shared conversation is a separate reference.

```csharp
// Calls/Domain/CallOwnership.cs
internal sealed record CallOwnership(
    BrainId CallHost,          // runs the agent, owns the media room, pays
    BrainId ConversationHost,  // owns the thread the call belongs to
    string ConversationId,     // thread id (may be remote)
    string AgentConversationId // local conversation the agent reads/writes
)
{
    public static CallOwnership Resolve(BrainId caller, BrainId? conversationHost, string conversationId, string roomId)
    {
        var host = conversationHost ?? caller;
        var callHost = caller; // the kernel that can act as an owner
        var agentConversation = host == caller ? conversationId : roomId;
        return new CallOwnership(callHost, host, conversationId, agentConversation);
    }
}
```

```csharp
// StartCallHandler
var ownership = CallOwnership.Resolve(caller.Brain, hostBrain, conversationId, resolvedRoom);
await rooms.ConfigureAsync(
    ownership.CallHost, CallId.From(resolvedRoom), ownership.AgentConversationId,
    includeIno, media, ct);

return CallLaunchPlan.ForPeerRoom(
    resolvedRoom, includeIno, videoEnabled,
    hostBrain: ownership.CallHost.Value,
    conversationBrain: ownership.ConversationHost.Value);
```

```dart
// LiveKitCallController.connect
_hostBrain = ticket.hostBrain ?? _hostBrain; // call host, not the thread host
await api.joinCall(
  roomId: resolvedRoomId,
  conversationId: conversationId,
  hostBrain: _hostBrain,
  conversationHost: _conversationHost,
);
```

**Pros:** small diff; fixes the friend-call failure; who-pays becomes obvious; existing
conversation/memory code can be reused.
**Cons:** still one `CallRoom` per call host, still the repository mapping duplication; the
shared thread does not get a call summary card for remote-hosted DMs (the summary goes to the
local call conversation); late joiners still need a persisted transcript read.

### Option B — DDD split: `CallSession` + `CallTranscript` + `CallMemory` (recommended)

**Idea:** separate the three lifecycles that are currently fused:

1. **CallSession** — local aggregate in the call host's brain. Owns participants, media,
   invites, agent state. One per call host. It is the only thing that talks to LiveKit.
2. **CallTranscript** — a first-class aggregate/event stream. It does not depend on the
   assistant session. A `CallScribe` participant (or the agent) appends final lines; the
   transcript is persisted at call end and can be read by late joiners.
3. **CallMemory** — a per-brain sink. The host fans out the transcript to each participant's
   `ai.personal-memory` as that brain's own AI module. The shared conversation gets a summary
   card through a participant-authored contract, not by impersonating the thread owner.

```csharp
// Calls/Domain/CallSession.cs
internal sealed class CallSession
{
    public CallId Id { get; }
    public BrainId Host { get; }
    public string AgentConversationId { get; }
    public CallMedia Media { get; private set; }
    public CallState State { get; private set; }
    public IReadOnlyCollection<CallParticipant> Participants => _participants.Values;
    public CallTranscript Transcript { get; } = new();

    public void Join(CallParticipant participant) { ... }
    public void Leave(ParticipantId id) { ... }
    public void AppendTranscript(TranscriptLine line) => Transcript.Append(line);
}
```

```csharp
// Calls/Application/CallScribe.cs
internal interface ICallScribe
{
    Task JoinAsync(CallId roomId, BrainId brain, string conversationId, CancellationToken ct);
    Task LeaveAsync(CallId roomId, CancellationToken ct);
}

// The scribe is independent of the assistant: it joins when the call starts,
// transcribes every human track, and writes the transcript into CallSession.
internal sealed class LiveKitCallScribe(IMediaRoomPort media, IVoiceClients voice, ICallSessionRepository sessions)
    : ICallScribe
{
    public async Task JoinAsync(CallId roomId, BrainId brain, string conversationId, CancellationToken ct)
    {
        var session = await sessions.GetOrCreateAsync(roomId, brain, conversationId, ct);
        await media.JoinAsync(roomId, new Participant($"scribe-{brain.Value}", "Scribe", ParticipantKind.Agent), ct);
        // per-track ParticipantSpeechTranscriber -> session.AppendTranscript(...)
    }
}
```

```csharp
// Calls/Application/CallMemoryFanout.cs
internal sealed class CallMemoryFanout(INeuronProxies brains, EdgeAuthority edge)
{
    public async Task PersistAsync(CallSession session, CallSummaryDto summary, CancellationToken ct)
    {
        foreach (var participant in session.Participants.Where(p => p.Kind == ParticipantKind.Human))
        {
            using var scope = edge.Enter(edge.Module(AIModule.ModuleName, participant.Brain));
            await brains.Get<IPersonalMemory>(new NeuronId(participant.Brain, "ai.personal-memory", IPersonalMemory.DefaultKey))
                .RecordEpisode(summary.ToEpisode(participant), ct);
        }
    }
}
```

```csharp
// The shared thread gets a participant-authored summary, not an owner impersonation.
[Shared]
Task PostCallSummaryFromParticipant(CallSummaryDto summary, string id, CancellationToken ct = default);
```

**Pros:** the transcript no longer depends on Ino; late joiners can read it; each brain owns
its memory; the shared thread gets a correct summary; `hostBrain` disappears from every port.
**Cons:** larger migration; needs a persisted transcript read API and a participant-authored
summary contract; needs a product decision on who pays for the scribe (host vs per-user).

### Option C — Fully local-first: each participant transcribes and remembers locally

**Idea:** no shared transcript service. Each client runs its own VAD + STT (via its own
kernel's `/ai/transcriptions` or a realtime transcription session), publishes the result on
`lk.transcription` with its own identity, and writes the final transcript into its own memory.
The room is only media.

```dart
// LiveKitCallController: local-first captions
Future<void> _onLocalSpeechSegment(Uint8List pcm16) async {
  final text = await api.transcribe(pcm16); // POST /ai/transcriptions on my kernel
  if (text.isEmpty) return;
  await room.localParticipant?.sendText(text, options: SendTextOptions(
    topic: 'lk.transcription',
    attributes: {
      'lk.transcribed_track_id': localParticipant!.identity,
      'lk.segment_id': segmentId,
      'lk.transcription_final': 'true',
    },
  ));
  await api.recordCallTranscript(roomId, text); // my memory, my brain
}
```

```csharp
// Server: a participant's own memory, written by its own kernel
[HttpPost("/ai/calls/{roomId}/transcript")]
public async Task<IResult> RecordTranscript(string roomId, TranscriptLine line)
{
    // The caller is the speaker; write to the caller's brain only.
    await personalMemory.RecordTurnChunk(roomId, MemorySourceKind.VoiceVideoCall,
        MemoryTrustLevel.OwnerDirect, title, line.ToChunk(), ct);
    return Results.NoContent();
}
```

**Pros:** perfect privacy and cost isolation; each person pays for their own STT; memory is
always local; no cross-brain writes; works even if the host's agent is down.
**Cons:** each client must run VAD/STT and upload audio; captions can be duplicated unless the
UI dedupes; the shared conversation still needs a summary; the host's agent still needs the
transcript for its own turn context. It is a bigger client change and a different billing
model.

---

## 5. Comparison

| Concern | A: explicit `CallHost` | B: DDD split | C: local-first |
| --- | --- | --- | --- |
| Fixes friend-call “target scope” | Yes | Yes | Yes |
| Transcript works without Ino | Scribe only | Yes (independent scribe) | Yes (client-side) |
| Who pays for STT/realtime | Call host (caller) | Call host (caller), configurable | Each participant |
| Memory per participant | Yes (fan-out fix) | Yes (first-class sink) | Yes (local write) |
| Late joiner sees history | No (live only) | Yes (persisted transcript) | Partial (local only) |
| Shared thread summary card | Local thread only | Yes (participant contract) | Needs a summary service |
| Diff size | Small | Medium/large | Large (client + server) |
| Risk | Low | Medium | High |
| Framework alignment | Good | Best | Good (official `lk.transcription`) |

**Recommendation: B, delivered in slices.**

- **Slice 1 (this branch):** explicit call host + per-participant memory fan-out + a
  first-class `CallTranscript` domain object. This is A plus the transcript seam that B needs.
- **Slice 2:** make the scribe independent of the assistant and persist/read the transcript
  (`ICallTranscriptStore`), so a failed Ino does not lose captions and late joiners can read
  them.
- **Slice 3:** publish one official `lk.transcription` text stream (delete the custom
  transcript packet and the client-side `publishLocalTranscript`), and add a
  participant-authored `PostCallSummaryFromParticipant` so the shared thread gets the card.
- **Slice 4 (product decision):** choose host-pays or per-participant-pays. If per-participant,
  mint short-lived transcription credentials per participant (OpenAI realtime transcription
  session) and write each brain's memory locally.

---

## 6. What this branch changed

### 6.1 `CallTranscript` is now a domain object

`src/Modules/AI/Voice/CallTranscript.cs` owns the lines, turn-keyed upsert (interim → final),
the line cap, and speaker identity. `CallRecord` (`src/Modules/AI/Voice/CallRecord.cs`) is now
a thin call-summary adapter over it instead of a second transcript implementation.

### 6.2 The call is hosted by the caller

- `StartCallHandler` sets `callHost = caller.Brain`, keeps the conversation host separate,
  and gives a remote-hosted thread its own local agent conversation.
- `CallLaunchPlan` and `RoomJoinToken` now carry `HostBrain` (call host) and
  `ConversationBrain` (thread host).
- `JoinCallHandler` only dispatches the agent on the call host's kernel. A guest never
  dispatches the host's paid agent.
- `CallsEndpoints` treats `hostBrain` on join/leave/invite as the call host, and accepts an
  optional `conversationHost` for activity notifications.

### 6.3 Memory fan-out uses the target brain's own module

`ConversationSupport.ModuleOf(targetBrain)` enters `AIModule` in the target brain, and
`IndexCallEpisodeMemoryAsync` / `SafeRecordTurnChunkAsync` use it. The call summary now lands
in every participant's memory, not only the conversation host's.

### 6.4 The active-call probe checks the local brain too

`ChatWorkspaceNeuron.ProbeActiveCallRoomAsync` looks in the conversation brain and the local
brain, so the active-call pill follows a call hosted by the local user in a friend's thread.

### 6.5 UI follows the call host

- `CallLaunchPlan` / `RoomJoinTicket` parse `hostBrain` and `conversationBrain`.
- `LiveKitCallController` updates its call host from the join ticket and uses it for
  join/leave/invite.
- `ChatCallCoordinator` does not reuse a remembered room id for a friend-hosted thread; it
  starts the call locally and lets the server resolve the call host.
- The “Ino unavailable” phase no longer fires just because this client did not dispatch the
  agent; a guest waits for the host's agent instead.
- The incoming-call notification now carries the call host
  (`ThreadDirectoryNeuron.OpenThreadActionUrl` → `parseIncomingCallActionUrl`), so tapping the
  notification joins the room in the caller's brain instead of the guest's brain.

### 6.6 Transcript attribution is preserved into memory

`CallTranscriptLineDto` now carries the stable `SpeakerId` (a brain id for calls) alongside the
display name. `ConversationNeuron.IndexCallEpisodeMemoryAsync` uses it to mark the correct
speaker as the owner of each chunk, so a host's own words are not demoted to
`SharedParticipant` just because their display name differs from their account id.

### 6.7 Tests

- `CallTranscriptFacts` covers interim/final upsert, no-final-overwrite, speaker order, and
  blank input.
- `CallRecordFacts`, `CallRoomFacts`, and `HostBrainCallRoomSiloFacts` still pass.

---

## 7. Follow-ups (in order)

1. **Independent scribe.** Start a `CallScribe` for every call, regardless of `IncludeIno`.
   The scribe joins the room as `agent-scribe-*`, transcribes every human track, and writes
   `CallSession.Transcript`. The assistant can join later without affecting captions.
2. **Persisted transcript read.** Add `ICallTranscriptStore` / `GET /ai/calls/{roomId}/transcript`
   so a late joiner sees the lines spoken before they arrived.
3. **One official transcript channel.** Publish `lk.transcription` text streams with
   `lk.transcribed_track_id`, `lk.segment_id`, `lk.transcription_final`. Delete the
   `ino.call.events` `transcript` case and `publishLocalTranscript`.
4. **Participant-authored summary.** Add
   `IConversation.PostCallSummaryFromParticipant` so a friend-hosted thread gets the call
   summary card without the caller impersonating the thread owner.
5. **Billing decision.** Document and enforce who pays: host-pays (current) or per-participant
   transcription credentials. Show it in the call readiness UI.
6. **Retire the duplicate turn state.** `RealtimeVoiceTurnEngine.SessionTurnState` and
   `TalkSessionBridge.SessionTurnState` are the same state machine; move it to
   `CallTranscript`/`CallTurn` once the transcript is the single source of truth.

---

## 8. Code map

| Concern | File |
| --- | --- |
| Call aggregate | `src/Modules/AI/Calls/Domain/CallRoom.cs` |
| Floor / route | `src/Modules/AI/Calls/Domain/CallFloor.cs` |
| Ports and join handler | `src/Modules/AI/Calls/Application/CallPorts.cs` |
| Start handler | `src/Modules/AI/Calls/Application/StartCallHandler.cs` |
| HTTP endpoints | `src/Modules/AI/Calls/Presentation/CallsEndpoints.cs` |
| LiveKit agent host | `src/Modules/AI/Calls/Infrastructure/InoLiveKitSessionHost.cs` |
| Per-speaker STT | `src/Modules/AI/Calls/Infrastructure/ParticipantSpeechTranscriber.cs` |
| Realtime turn engine | `src/Modules/AI/Calls/Infrastructure/RealtimeVoiceTurnEngine.cs` |
| Transcript domain | `src/Modules/AI/Voice/CallTranscript.cs` |
| Call summary | `src/Modules/AI/Voice/CallRecord.cs` |
| Memory fan-out | `src/Modules/AI/Conversations/ConversationNeuron.cs` |
| UI controller | `ui/lib/src/calls/livekit_call_controller.dart` |
| UI stage | `ui/lib/src/calls/call_stage_view.dart` |
| UI launcher | `ui/lib/src/calls/call_overlay_shell.dart` |
