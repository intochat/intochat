// Consolidated by IntoChat OS v1.6 Slice 10.

// Source: Infrastructure/CallArchiveNeuron.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Sdk.Orleans;
    using IntoChat.Sdk.UI;
    using IntoChat.Sdk.UI.Theme;
    using IntoChat.Sdk.UI.Controls;
    using IntoChat.Sdk.UI.Screens;
    using IntoChat.Sdk.UI.Signals;
    using Orleans;
    using Orleans.Concurrency;
    using Orleans.Runtime;

    [GenerateSerializer, Alias("calls.archive-state")]
    internal sealed record CallArchiveState
    {
        [Id(0)] public CallRecordDto[] Records { get; init; } = [];
        [Id(1)] public CallShareDto[] Shares { get; init; } = [];
    }

    [GrainType(ICallArchive.Type)]
    internal sealed class CallArchive(
        [PersistentState("call-archive", "brain-state")] IPersistentState<CallArchiveState> state)
        : Neuron<CallArchiveState>(state), ICallArchive
    {
        public async Task SaveHostedAsync(CallRecordDto record, CallShareDto[] shares, CancellationToken ct = default)
        {
            RequireSelf();
            ArgumentNullException.ThrowIfNull(record);
            ArgumentNullException.ThrowIfNull(shares);

            var records = Upsert(State.Records, record);
            var nextShares = State.Shares
                .Where(existing => !shares.Any(s => string.Equals(s.ShareId, existing.ShareId, StringComparison.Ordinal)))
                .Concat(shares)
                .ToArray();
            if (nextShares.Length > ICallArchive.MaxShares) { nextShares = nextShares[^ICallArchive.MaxShares..]; }

            await Store(State with { Records = records, Shares = nextShares });
        }

        public async Task ImportAsync(CallRecordDto record, CancellationToken ct = default)
        {
            RequireSelf();
            ArgumentNullException.ThrowIfNull(record);
            await Store(State with { Records = Upsert(State.Records, record) });
        }

        public Task<CallShareDto[]> PendingForAsync(BrainId participant, CancellationToken ct = default)
        {
            RequireSelfOr(participant);
            var pending = State.Shares
                .Where(share => string.Equals(share.ToBrain, participant.Value, StringComparison.Ordinal))
                .OrderBy(static share => share.CreatedAt)
                .ToArray();
            return Task.FromResult(pending);
        }

        public Task<CallRecordDto?> ReadForAsync(string callId, BrainId participant, CancellationToken ct = default)
        {
            RequireSelfOr(participant);
            var shared = State.Shares.Any(share =>
                string.Equals(share.CallId, callId, StringComparison.Ordinal)
                && string.Equals(share.ToBrain, participant.Value, StringComparison.Ordinal));
            if (!shared) { return Task.FromResult<CallRecordDto?>(null); }

            return Task.FromResult(State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal)));
        }

        public async Task MarkDeliveredAsync(string shareId, CancellationToken ct = default)
        {
            var share = State.Shares.FirstOrDefault(s => string.Equals(s.ShareId, shareId, StringComparison.Ordinal));
            if (share is null) { return; }
            if (this.Caller is { } caller
                && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
                && !string.Equals(caller.Brain.Value, share.ToBrain, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Share '{shareId}' is not addressed to '{caller.Brain.Value}'.");
            }

            var next = State.Shares.Where(c => !string.Equals(c.ShareId, shareId, StringComparison.Ordinal)).ToArray();
            await Store(State with { Shares = next });
        }

        public Task<CallArchiveItem[]> ListAsync(int take = 50, CancellationToken ct = default)
        {
            RequireSelf();
            var count = Math.Clamp(take, 1, ICallArchive.MaxRecords);
            var items = State.Records
                .OrderByDescending(static r => r.EndedAt)
                .Take(count)
                .Select(static r => new CallArchiveItem(
                    r.CallId, r.HostBrain, r.ConversationId, r.StartedAt, r.EndedAt, r.Media,
                    [.. r.Participants.Select(static p => p.DisplayName)], r.Transcript.Length, r.Summary))
                .ToArray();
            return Task.FromResult(items);
        }

        public Task<CallRecordDto?> ReadAsync(string callId, CancellationToken ct = default)
        {
            RequireSelf();
            return Task.FromResult(State.Records.FirstOrDefault(r => string.Equals(r.CallId, callId, StringComparison.Ordinal)));
        }

        private static CallRecordDto[] Upsert(IReadOnlyList<CallRecordDto> existing, CallRecordDto record)
            => existing
                .Where(r => !string.Equals(r.CallId, record.CallId, StringComparison.Ordinal))
                .Append(record)
                .OrderByDescending(static r => r.EndedAt)
                .Take(ICallArchive.MaxRecords)
                .ToArray();

        private void RequireSelf()
        {
            if (this.Caller is { } caller && !string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException($"Call archive '{Id.Brain.Value}' admits only its own brain or its module scope.");
            }
        }

        private void RequireSelfOr(BrainId participant)
        {
            if (this.Caller is not { } caller) { return; }
            if (string.Equals(caller.Brain.Value, Id.Brain.Value, StringComparison.Ordinal)
                || string.Equals(caller.Brain.Value, participant.Value, StringComparison.Ordinal))
            {
                return;
            }

            throw new UnauthorizedAccessException($"Call archive '{Id.Brain.Value}' is not readable by '{caller.Brain.Value}'.");
        }
    }
}

// Source: Infrastructure/CallRoomNeuron.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Sdk.Orleans;
    using IntoChat.Invocation;
    using IntoChat.Sdk.Identity.Keys;
    using IntoChat.Sdk.Identity.Relay;
    using IntoChat.Access;
    using IntoChat.Sdk.Identity;
    using IntoChat.Sdk.Identity.Access;
    using IntoChat.Sdk.Identity.Friends;
    using IntoChat.Software.Calls.Domain;
    using Microsoft.Extensions.DependencyInjection;
    using Orleans;
    using Orleans.Runtime;

    [GenerateSerializer, Alias("calls.room-state")]
    internal sealed record CallRoomPersistedState
    {
        [Id(0)] public bool Initialized { get; init; }
        [Id(1)] public string RoomId { get; init; } = string.Empty;
        [Id(2)] public string ConversationId { get; init; } = string.Empty;
        [Id(3)] public bool IncludeIno { get; init; } = true;
        [Id(4)] public CallMediaKind Media { get; init; } = CallMediaKind.Audio;
        [Id(5)] public bool AgentDispatched { get; init; }
        [Id(6)] public string? AgentDispatchError { get; init; }
        [Id(7)] public CallRoomParticipant[] Participants { get; init; } = [];
        [Id(8)] public CallRoomParticipant[] Attendees { get; init; } = [];
        [Id(9)] public CallRoomInvite[] Invites { get; init; } = [];
    }

    [GrainType(ICallRoom.Type)]
    internal sealed class CallRoom : Neuron<CallRoomPersistedState>, ICallRoom
    {
        private static readonly CallAuthority UnrosteredAuthority = new();
        private readonly CallAuthority? _authority;
        private readonly CallerAuthority? _callerAuthority;
        private readonly IGrainBrainResolver? _brains;

        [ActivatorUtilitiesConstructor]
        public CallRoom(
            [PersistentState("call-room", "brain-state")] IPersistentState<CallRoomPersistedState> state,
            CallAuthority? authority = null,
            CallerAuthority? callerAuthority = null,
            IGrainBrainResolver? brains = null)
            : base(state)
        {
            _authority = authority;
            _callerAuthority = callerAuthority;
            _brains = brains;
        }

        private CallAuthority Authority => _authority ?? UnrosteredAuthority;

        public async Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
        {
            if (!State.Initialized) { return null; }
            var snapshot = CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value);
            if (IsHostBrainCaller()) { return snapshot; }

            await RequireAsync(snapshot, CallAct.Read, inviteCode: null, ct);
            return CallRoomState.ForActor(snapshot, this.Caller?.Brain.Value);
        }

        public async Task<CallRoomSnapshot> ConfigureAsync(
            string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default)
        {
            var sameBrain = IsHostBrainCaller();
            if (!sameBrain)
            {
                var snapshot = CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value);
                await RequireAsync(snapshot, CallAct.Configure, inviteCode: null, ct);
                includeIno = false;
                if (State.Initialized && State.Participants.Length > 0) { return CallRoomState.ForActor(snapshot, this.Caller?.Brain.Value); }
            }

            ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
            var next = State with
            {
                Initialized = true,
                RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
                ConversationId = conversationId.Trim(),
                IncludeIno = includeIno,
                Media = media,
                AgentDispatched = false,
                AgentDispatchError = null,
                Participants = [],
                Attendees = [],
            };
            using var module = sameBrain ? null : OwnModule();
            await Store(next);
            return CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), this.Caller?.Brain.Value);
        }

        public async Task<CallRoomJoinResult> JoinAsync(
            string conversationId, string participantId, string displayName, bool isHuman,
            bool? includeIno = null, string? inviteCode = null, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
            ArgumentException.ThrowIfNullOrWhiteSpace(participantId);
            var sameBrain = IsHostBrainCaller();
            if (!sameBrain)
            {
                await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Join, inviteCode, ct);
            }

            var wasEmpty = State.Participants.Count(static p => p.IsHuman) == 0;
            var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value, fallbackConversationId: conversationId);
            if (sameBrain && includeIno == true) { room.SetIncludeIno(true); }
            var resolvedName = string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim();
            room.Join(new Participant(ParticipantId.From(participantId), resolvedName, isHuman ? ParticipantKind.Human : ParticipantKind.Agent));

            var next = CallRoomState.Persist(room);
            using var module = sameBrain ? null : OwnModule();
            await Store(next);
            if (isHuman && wasEmpty)
            {
                await Emit(new CallRoomStateChanged(room.Id.Value, room.ConversationId, true, room.Media == CallMedia.Video, resolvedName), ct);
                await Emit(new CallStarted(room.Id.Value, room.ConversationId, "peer"), ct);
            }

            return new CallRoomJoinResult(CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), this.Caller?.Brain.Value), wasEmpty);
        }

        public async Task LeaveAsync(string participantId, CancellationToken ct = default)
        {
            if (!State.Initialized) { return; }
            var sameBrain = IsHostBrainCaller();
            if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Leave, null, ct); }

            var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value);
            room.Leave(ParticipantId.From(participantId));
            var resetDispatch = room.HumanCount == 0;
            if (resetDispatch) { room.MarkAgentDispatched(false, null); }

            var hadHumans = State.Participants.Any(static p => p.IsHuman);
            using var module = sameBrain ? null : OwnModule();
            await Store(CallRoomState.Persist(room));
            if (hadHumans && resetDispatch)
            {
                await Emit(new CallRoomStateChanged(room.Id.Value, room.ConversationId, false, room.Media == CallMedia.Video), ct);
                await Emit(new CallEnded(room.Id.Value, room.ConversationId, TimeSpan.Zero, 0), ct);
            }
        }

        public async Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default)
        {
            this.RequireSameBrain();
            if (!State.Initialized) { throw new InvalidOperationException($"Call room '{Id.Key}' is not configured."); }

            var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value);
            room.SummonAssistant();
            var next = CallRoomState.Persist(room);
            await Store(next);
            return CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value);
        }

        public async Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default)
        {
            this.RequireSameBrain();
            var next = State with
            {
                Initialized = true,
                RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
                AgentDispatched = dispatched,
                AgentDispatchError = error,
            };
            await Store(next);
        }

        public async Task<CallRoomInvite> IssueInviteAsync(
            string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default)
        {
            var sameBrain = IsHostBrainCaller();
            if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Invite, null, ct); }

            ArgumentException.ThrowIfNullOrWhiteSpace(code);
            var invite = new CallRoomInvite(code.Trim(), expiresAtUtc);
            var invites = State.Invites.Where(i => !string.Equals(i.Code, invite.Code, StringComparison.Ordinal)).Append(invite).ToArray();
            var next = State with
            {
                Initialized = true,
                RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
                ConversationId = string.IsNullOrWhiteSpace(State.ConversationId) ? conversationId.Trim() : State.ConversationId,
                Invites = invites,
            };
            using var module = sameBrain ? null : OwnModule();
            await Store(next);
            return invite;
        }

        public Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default)
            => Task.FromResult(IsInviteValidCore(code, nowUtc));

        public Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default)
        {
            if (!State.IncludeIno) { return Task.FromResult(false); }

            var persistedHumans = State.Participants.Count(static p => p.IsHuman);
            var humans = persistedHumans > 0 ? persistedHumans : fallbackHumanCount ?? 0;
            return Task.FromResult(CallRoomState.FromState(State, Id.Key, Id.Brain.Value).ShouldInoRespond(
                transcript, pushToAsk, IntoChat.Sdk.AI.Agents.ChatDefaults.DefaultAgentId, humanCount: humans));
        }

        public async Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default)
        {
            if (!State.Initialized) { return []; }
            var sameBrain = IsHostBrainCaller();
            if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Read, null, ct); }

            using var module = sameBrain ? null : OwnModule();
            var transcriptKey = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId;
            var resolver = _brains ?? Services.GetRequiredService<IGrainBrainResolver>();
            return await resolver.ResolveBrain(Id.Brain).Get<ICallTranscript>(transcriptKey).Read(skip, take, ct);
        }

        private Task RequireAsync(CallRoomSnapshot? snapshot, CallAct act, string? inviteCode, CancellationToken ct)
            => Authority.RequireAsync(snapshot, Id.Brain, this.Caller, act, inviteCode, ct);

        private bool IsHostBrainCaller() => this.Caller is { } caller && caller.Brain == Id.Brain;

        private IDisposable? OwnModule()
            => _callerAuthority is { } edge ? edge.Enter(edge.Module(ICallRoom.Type, Id.Brain)) : null;

        private void RequireSameBrain()
        {
            if (!IsHostBrainCaller())
            {
                throw new UnauthorizedAccessException($"Call room '{Id.Key}' admits only its host brain '{Id.Brain.Value}' for this operation.");
            }
        }

        private bool IsInviteValidCore(string? code, DateTimeOffset nowUtc)
        {
            if (!State.Initialized || string.IsNullOrWhiteSpace(code)) { return false; }
            var trimmed = code.Trim();
            return State.Invites.Any(i => string.Equals(i.Code, trimmed, StringComparison.Ordinal) && i.ExpiresAtUtc > nowUtc);
        }
    }
}

// Source: Infrastructure/CallRoomState.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Domain;

    internal static class CallRoomState
    {
        public static CallRoomModel FromState(
            CallRoomPersistedState state,
            string neuronKey,
            string hostBrain,
            string? fallbackConversationId = null)
        {
            var room = new CallRoomModel(
                CallId.From(string.IsNullOrWhiteSpace(state.RoomId) ? neuronKey : state.RoomId),
                !string.IsNullOrWhiteSpace(state.ConversationId) ? state.ConversationId : fallbackConversationId ?? "main",
                state.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
                state.IncludeIno,
                hostBrain);
            room.MarkAgentDispatched(state.AgentDispatched, state.AgentDispatchError);
            RestoreParticipantsAndInvites(room, state);
            return room;
        }

        private static void RestoreParticipantsAndInvites(CallRoomModel room, CallRoomPersistedState state)
        {
            foreach (var attendee in state.Attendees)
            {
                room.RecordAttendee(new Participant(
                    ParticipantId.From(attendee.Id),
                    attendee.DisplayName,
                    attendee.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
            }

            foreach (var participant in state.Participants)
            {
                room.Join(new Participant(
                    ParticipantId.From(participant.Id),
                    participant.DisplayName,
                    participant.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
            }

            foreach (var invite in state.Invites) { room.IssueInvite(invite.Code, invite.ExpiresAtUtc); }
        }

        public static CallRoomPersistedState Persist(CallRoomModel room)
        {
            ArgumentNullException.ThrowIfNull(room);
            return new CallRoomPersistedState
            {
                Initialized = true,
                RoomId = room.Id.Value,
                ConversationId = room.ConversationId,
                IncludeIno = room.IncludeIno,
                Media = room.Media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio,
                AgentDispatched = room.AgentDispatched,
                AgentDispatchError = room.AgentDispatchError,
                Participants = [.. room.Participants.Select(static p => new CallRoomParticipant(p.Id.Value, p.DisplayName, p.Kind == ParticipantKind.Human))],
                Attendees = [.. room.Attendees.Select(static p => new CallRoomParticipant(p.Id.Value, p.DisplayName, p.Kind == ParticipantKind.Human))],
                Invites = [.. room.Invites.Select(static i => new CallRoomInvite(i.Code, i.ExpiresAtUtc))],
            };
        }

        public static CallRoomSnapshot Snapshot(CallRoomPersistedState state, string neuronKey, string hostBrain)
        {
            ArgumentNullException.ThrowIfNull(state);
            return new CallRoomSnapshot(
                RoomId: string.IsNullOrWhiteSpace(state.RoomId) ? neuronKey : state.RoomId,
                ConversationId: state.ConversationId,
                IncludeIno: state.IncludeIno,
                Media: state.Media,
                AgentDispatched: state.AgentDispatched,
                AgentDispatchError: state.AgentDispatchError,
                Participants: state.Participants,
                Invites: state.Invites,
                HostBrain: hostBrain,
                Attendees: state.Attendees);
        }

        public static CallRoomSnapshot ForActor(CallRoomSnapshot snapshot, string? callerBrain)
        {
            ArgumentNullException.ThrowIfNull(snapshot);
            return string.Equals(snapshot.HostBrain, callerBrain, StringComparison.Ordinal) || callerBrain is null
                ? snapshot
                : snapshot with { Invites = [] };
        }
    }
}

// Source: Infrastructure/CallSummaryRecorder.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using System.Globalization;
    using System.Text;
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Software.Calls.Infrastructure.Wire;
    using IntoChat.Sdk.AI.Agents;
    using IntoChat.Sdk.AI.Knowledge;
    using IntoChat.Sdk.AI.Models;
    using IntoChat.Software.Calls.Application;
    using IntoChat.Software.Calls.Domain;
    using IntoChat.Sdk.AI.Voice;
    using Microsoft.Extensions.AI;
    using Microsoft.Extensions.Logging;

    internal sealed record CallSummaryAiPayload(
        string? SummaryProse = null,
        string[]? KeyDecisions = null,
        string[]? ActionItems = null);

    internal sealed record StructuredCallSummary(
        string SummaryProse,
        string[] KeyDecisions,
        string[] ActionItems);

    internal static class CallSummaryGenerator
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

        private static readonly string[] DecisionMarkers =
        [
            "decided", "decision", "agreed", "we will ", "we'll ", "let's go with",
            "confirmed", "approved", "settled on", "finalized", "concluded", "chosen",
        ];

        private static readonly string[] ActionMarkers =
        [
            "action item", "todo", "to-do", "follow up", "follow-up", "i will ", "i'll ",
            "need to ", "needs to ", "please send", "next step", "schedule ", "assign ",
            "by tomorrow", "by friday", "by monday", "before launch", "will send", "will share",
            "will create", "will update", "will review", "can you ",
        ];

        public static async Task<StructuredCallSummary> GenerateAsync(
            IReadOnlyList<CallTranscriptLineDto> transcript,
            IReadOnlyList<string> participants,
            IReadOnlyList<string> toolsUsed,
            TimeSpan duration,
            string mode,
            IChatClient? chatClient,
            ILogger? logger = null,
            TimeSpan? timeout = null,
            CancellationToken ct = default)
        {
            var fallback = GenerateFallback(transcript, participants, toolsUsed, duration, mode);
            if (chatClient is null || transcript.Count == 0)
            {
                return fallback;
            }

            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeout ?? DefaultTimeout);

                var transcriptText = new StringBuilder();
                foreach (var line in transcript.TakeLast(120))
                {
                    if (string.IsNullOrWhiteSpace(line.Text)) { continue; }
                    transcriptText.Append(line.Speaker).Append(": ").AppendLine(line.Text.Trim());
                }

                if (transcriptText.Length == 0)
                {
                    return fallback;
                }

                var messages = new List<ChatMessage>
                {
                    new(ChatRole.System,
                        "You summarize completed voice and video calls into concise structured JSON. "
                        + "Return ONLY a JSON object with exact keys: "
                        + "{\"summaryProse\": string, \"keyDecisions\": string[], \"actionItems\": string[]}. "
                        + "Keep summaryProse to 1-3 clear sentences. Only include real decisions and concrete action items from the transcript; use empty arrays if none."),
                    new(ChatRole.User,
                        $"Mode: {mode}\nDuration: {CallSummaryFormatter.FormatDuration(duration)}\nParticipants: {string.Join(", ", participants)}\n"
                        + (toolsUsed.Count > 0 ? $"Tools used: {string.Join(", ", toolsUsed)}\n" : string.Empty)
                        + "\nTranscript:\n" + transcriptText),
                };

                var response = await chatClient.GetResponseAsync(messages, cancellationToken: timeoutCts.Token).ConfigureAwait(false);
                var raw = ExtractJsonObject(response.Text);
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var parsed = JsonSerializer.Deserialize(raw, PluginsMediaJsonContext.Default.CallSummaryAiPayload);
                    if (parsed is not null && !string.IsNullOrWhiteSpace(parsed.SummaryProse))
                    {
                        var decisions = CleanList(parsed.KeyDecisions);
                        var actions = CleanList(parsed.ActionItems);
                        return new StructuredCallSummary(
                            parsed.SummaryProse.Trim(),
                            decisions.Length > 0 ? decisions : fallback.KeyDecisions,
                            actions.Length > 0 ? actions : fallback.ActionItems);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger?.LogDebug(ex, "AI post-call summarization failed or timed out; using deterministic fallback.");
            }

            return fallback;
        }

        public static StructuredCallSummary GenerateFallback(
            IReadOnlyList<CallTranscriptLineDto> transcript,
            IReadOnlyList<string> participants,
            IReadOnlyList<string> toolsUsed,
            TimeSpan duration,
            string mode)
        {
            var label = string.Equals(mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video call" : "Voice call";
            var durationText = CallSummaryFormatter.FormatDuration(duration);
            var participantText = participants.Count > 0
                ? string.Join(", ", participants.Where(static p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase))
                : "You";

            var prose = new StringBuilder();
            prose.Append(label)
                .Append(" (")
                .Append(durationText)
                .Append(") with ")
                .Append(participantText)
                .Append(". ")
                .Append(transcript.Count)
                .Append(transcript.Count == 1 ? " transcript line captured." : " transcript lines captured.");
            if (toolsUsed.Count > 0)
            {
                prose.Append(" Tools used: ").Append(string.Join(", ", toolsUsed)).Append('.');
            }

            var decisions = new List<string>();
            var actionItems = new List<string>();
            var seenDecisions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in transcript)
            {
                var text = line.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text)) { continue; }

                if (MatchesAny(text, DecisionMarkers) && decisions.Count < 5)
                {
                    var item = $"{line.Speaker}: {text}";
                    if (seenDecisions.Add(item)) { decisions.Add(item); }
                }

                if (MatchesAny(text, ActionMarkers) && actionItems.Count < 8)
                {
                    var item = $"{line.Speaker}: {text}";
                    if (seenActions.Add(item)) { actionItems.Add(item); }
                }
            }

            return new StructuredCallSummary(prose.ToString(), [.. decisions], [.. actionItems]);
        }

        private static bool MatchesAny(string text, string[] markers)
        {
            foreach (var marker in markers)
            {
                if (text.Contains(marker, StringComparison.OrdinalIgnoreCase)) { return true; }
            }
            return false;
        }

        private static string[] CleanList(string[]? items)
            => items is null
                ? []
                : items.Where(static x => !string.IsNullOrWhiteSpace(x))
                    .Select(static x => x.Trim())
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

        private static string? ExtractJsonObject(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) { return null; }
            var start = raw.IndexOf('{');
            var end = raw.LastIndexOf('}');
            return start >= 0 && end > start ? raw[start..(end + 1)] : null;
        }
    }

    internal static class CallSummaryFormatter
    {
        public static string FormatDuration(int durationSeconds)
            => FormatDuration(TimeSpan.FromSeconds(Math.Max(1, durationSeconds)));

        public static string FormatDuration(TimeSpan duration)
        {
            var totalSeconds = Math.Max(1, (int)Math.Round(duration.TotalSeconds));
            var minutes = totalSeconds / 60;
            var seconds = totalSeconds % 60;
            return minutes > 0
                ? string.Create(CultureInfo.InvariantCulture, $"{minutes}m {seconds:00}s")
                : string.Create(CultureInfo.InvariantCulture, $"{seconds}s");
        }

        public static string FormatMarkdown(CallSummaryDto summary)
        {
            ArgumentNullException.ThrowIfNull(summary);
            var modeLabel = string.Equals(summary.Mode, "video", StringComparison.OrdinalIgnoreCase) ? "Video Call" : "Voice Call";
            var durationLabel = FormatDuration(summary.DurationSeconds);
            var participants = summary.Participants is { Length: > 0 }
                ? string.Join(", ", summary.Participants.Where(static p => !string.IsNullOrWhiteSpace(p)))
                : "You";
            var lineCount = summary.Transcript?.Length ?? 0;

            var sb = new StringBuilder();
            sb.Append("### ").Append(modeLabel).Append(" Summary (").Append(durationLabel).Append(')').AppendLine();
            sb.Append("**Duration:** ").Append(durationLabel)
                .Append(" · **Participants:** ").Append(participants)
                .Append(" · **Transcript:** ").Append(lineCount).Append(lineCount == 1 ? " line" : " lines").AppendLine();

            var prose = !string.IsNullOrWhiteSpace(summary.SummaryProse)
                ? summary.SummaryProse.Trim()
                : CallSummaryGenerator.GenerateFallback(
                    summary.Transcript ?? [],
                    summary.Participants ?? [],
                    summary.ToolsUsed ?? [],
                    TimeSpan.FromSeconds(Math.Max(1, summary.DurationSeconds)),
                    summary.Mode).SummaryProse;

            sb.AppendLine().AppendLine("#### Summary").AppendLine(prose);

            if (summary.KeyDecisions is { Length: > 0 })
            {
                sb.AppendLine().AppendLine("#### Key Decisions");
                foreach (var decision in summary.KeyDecisions)
                {
                    if (!string.IsNullOrWhiteSpace(decision))
                    {
                        sb.Append("- ").AppendLine(decision.Trim());
                    }
                }
            }

            if (summary.ActionItems is { Length: > 0 })
            {
                sb.AppendLine().AppendLine("#### Action Items");
                foreach (var item in summary.ActionItems)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        sb.Append("- [ ] ").AppendLine(item.Trim());
                    }
                }
            }

            if (summary.ToolsUsed is { Length: > 0 })
            {
                sb.AppendLine().Append("**Tools Used:** ").AppendLine(string.Join(", ", summary.ToolsUsed));
            }

            return sb.ToString().TrimEnd();
        }

        public static string FormatRecordMarkdown(CallRecordDto record)
        {
            ArgumentNullException.ThrowIfNull(record);
            var durationSeconds = Math.Max(1, (int)Math.Round((record.EndedAt - record.StartedAt).TotalSeconds));
            var participants = record.Participants is { Length: > 0 }
                ? record.Participants.Select(static p => string.IsNullOrWhiteSpace(p.DisplayName) ? p.BrainId : p.DisplayName).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                : ["You"];
            var transcript = record.Transcript is { Length: > 0 }
                ? record.Transcript.Select(static l => new CallTranscriptLineDto(l.Speaker, l.Text, l.At, l.SpeakerId)).ToArray()
                : [];
            var dto = new CallSummaryDto(
                record.CallId,
                record.Media,
                durationSeconds,
                participants,
                record.ToolsUsed ?? [],
                transcript,
                record.StartedAt,
                record.EndedAt,
                record.SummaryProse,
                record.KeyDecisions,
                record.ActionItems);
            return FormatMarkdown(dto);
        }

        public static string FormatTranscriptMarkdown(string title, IReadOnlyList<(string TimeLabel, string Speaker, string Text)> lines)
        {
            var sb = new StringBuilder();
            sb.Append("# Transcript · ").AppendLine(string.IsNullOrWhiteSpace(title) ? "Call" : title.Trim());
            sb.AppendLine();
            foreach (var (timeLabel, speaker, text) in lines)
            {
                sb.Append("- [").Append(timeLabel).Append("] **").Append(speaker).Append("**: ").AppendLine(text);
            }
            return sb.ToString().TrimEnd();
        }
    }

    internal static partial class CallSummaryRecorder
    {
        public static async Task PostVoiceSessionSummaryAsync(
            ChatThreadHandle conversation, CallRecord callRecord, Voice.CallTranscriptLine[] lines, string hostBrainId,
            string conversationId, DateTimeOffset startedAt, TimeProvider clock, CallRecordRecorder? recordRecorder, ILogger logger,
            IChatClient? chatClient = null)
        {
            var elapsed = clock.GetElapsedTime(callRecord.Started);
            var endedAt = clock.GetUtcNow();
            var callId = $"voice-call-{callRecord.Started}";
            try
            {
                var assistantName = await ResolveAssistantNameAsync(conversation).ConfigureAwait(false);
                StructuredCallSummary? structured = null;
                string[] toolsUsed = [];
                if (callRecord.BuildSummary(callId, elapsed, endedAt, assistantName) is { } draft)
                {
                    toolsUsed = draft.ToolsUsed;
                    structured = await CallSummaryGenerator.GenerateAsync(
                        draft.Transcript, draft.Participants, draft.ToolsUsed, elapsed, draft.Mode, chatClient, logger, ct: CancellationToken.None).ConfigureAwait(false);
                    var enriched = draft with
                    {
                        SummaryProse = structured.SummaryProse,
                        KeyDecisions = structured.KeyDecisions,
                        ActionItems = structured.ActionItems,
                    };
                    await conversation.PostCallSummaryAsync(enriched, callId).ConfigureAwait(false);
                }

                if (recordRecorder is not null && lines.Length > 0 && !string.IsNullOrWhiteSpace(hostBrainId))
                {
                    var p = new CallRecordParticipantDto(hostBrainId, hostBrainId, hostBrainId, CallRecordParticipantDto.RoleHost);
                    var mapped = lines.Select(static l => new CallTranscriptLine(l.TurnId, l.SpeakerId, l.SpeakerName, l.Text, l.At, l.IsFinal)).ToArray();
                    structured ??= await CallSummaryGenerator.GenerateAsync(
                        mapped.Select(static l => new CallTranscriptLineDto(l.Speaker, l.Text, l.At, l.SpeakerId)).ToArray(),
                        [hostBrainId, assistantName], toolsUsed, elapsed, "voice", chatClient, logger, ct: CancellationToken.None).ConfigureAwait(false);
                    await recordRecorder.RecordAsync(
                        new BrainId(hostBrainId), callId, conversationId, "voice", startedAt, endedAt, [p], mapped,
                        $"Voice call · {CallSummaryFormatter.FormatDuration(elapsed)}", hostBrainId, CancellationToken.None,
                        structured.SummaryProse, structured.KeyDecisions, structured.ActionItems, toolsUsed).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { WarnPostSummaryFailed(logger, ex); }
        }

        private static async Task<string> ResolveAssistantNameAsync(ChatThreadHandle conversation)
        {
            _ = await conversation.ReadAsync().ConfigureAwait(false);
            return "Ino";
        }

        public static async Task PostLiveKitSummaryAsync(
            ChatThreadHandle conversation, BrainId hostBrain, CallId roomId, string conversationId, bool videoEnabled,
            string assistantName, CallRecord callRecord, ICallTranscript transcript, INeuronProxies neuronProxies,
            string hostAccount, IReadOnlyDictionary<string, string>? observedHumans, TimeProvider clock, CallRecordRecorder? recordRecorder, ILogger logger,
            IChatClient? chatClient = null)
        {
            try
            {
                var lines = await transcript.Read(0, 2_000, CancellationToken.None).ConfigureAwait(false);
                if (lines.Length == 0) { return; }

                var elapsed = clock.GetElapsedTime(callRecord.Started);
                var endedAt = clock.GetUtcNow();
                var mode = videoEnabled ? "video" : "voice";
                var draft = callRecord.BuildSummary(roomId.Value, elapsed, endedAt, assistantName, mode);
                if (draft is null) { return; }

                var transcriptDtos = lines.Select(static l => new CallTranscriptLineDto(l.Speaker, l.Text, l.At, l.SpeakerId)).ToArray();
                var structured = await CallSummaryGenerator.GenerateAsync(
                    transcriptDtos, draft.Participants, draft.ToolsUsed, elapsed, mode, chatClient, logger, ct: CancellationToken.None).ConfigureAwait(false);

                var summary = draft with
                {
                    Transcript = transcriptDtos,
                    SummaryProse = structured.SummaryProse,
                    KeyDecisions = structured.KeyDecisions,
                    ActionItems = structured.ActionItems,
                };
                await conversation.PostCallSummaryAsync(summary, $"livekit-call-{roomId.Value}-{callRecord.Started}").ConfigureAwait(false);
                if (recordRecorder is null) { return; }

                await SaveLiveKitArchiveAsync(
                    hostBrain, roomId, conversationId, mode, videoEnabled, elapsed, endedAt,
                    lines, neuronProxies, hostAccount, observedHumans, recordRecorder, structured, draft.ToolsUsed).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Failed to post LiveKit call summary for room {RoomId}.", roomId.Value);
            }
        }

        private static async Task SaveLiveKitArchiveAsync(
            BrainId hostBrain, CallId roomId, string conversationId, string mode, bool videoEnabled,
            TimeSpan elapsed, DateTimeOffset endedAt, CallTranscriptLine[] lines, INeuronProxies neuronProxies,
            string hostAccount, IReadOnlyDictionary<string, string>? observedHumans, CallRecordRecorder recordRecorder,
            StructuredCallSummary structured, string[] toolsUsed)
        {
            var room = await neuronProxies.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value)).GetSnapshotAsync(CancellationToken.None).ConfigureAwait(false);
            var label = videoEnabled ? "Video call" : "Voice call";
            await recordRecorder.RecordAsync(
                hostBrain, roomId.Value, conversationId, mode, endedAt - elapsed, endedAt,
                LiveKitRoomParticipantTracker.BuildRecordParticipants(room, hostBrain, hostAccount, observedHumans),
                lines, $"{label} · {CallSummaryFormatter.FormatDuration(elapsed)}", hostAccount, CancellationToken.None,
                structured.SummaryProse, structured.KeyDecisions, structured.ActionItems, toolsUsed).ConfigureAwait(false);
        }

        [LoggerMessage(Level = LogLevel.Warning, Message = "posting the voice call summary into the conversation")]
        private static partial void WarnPostSummaryFailed(ILogger logger, Exception exception);
    }
}

// Source: Infrastructure/CallTranscriptNeuron.cs
namespace IntoChat.Software.Calls.Infrastructure
{
    using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
    using IntoChat.Software.Calls.Contracts;
    using IntoChat.Software.Calls.Infrastructure.Voice;
    using IntoChat.Sdk.Orleans;
    using IntoChat.Software.Calls.Domain;
    using Orleans;
    using Orleans.Concurrency;
    using Orleans.Runtime;

    [GenerateSerializer, Alias("calls.transcript-state")]
    internal sealed record CallTranscriptState
    {
        [Id(0)] public CallTranscriptLine[] Lines { get; init; } = [];
    }

    [GrainType(ICallTranscript.Type)]
    internal sealed class CallTranscript(
        [PersistentState("call-transcript", "brain-state")] IPersistentState<CallTranscriptState> state)
        : Neuron<CallTranscriptState>(state), ICallTranscript
    {
        public async Task<int> Append(CallTranscriptLine[] lines, CancellationToken ct = default)
        {
            this.RequireSameBrain();
            ArgumentNullException.ThrowIfNull(lines);
            if (lines.Length == 0) { return 0; }

            var next = CallTranscriptLedger.Apply(State.Lines, lines, ICallTranscript.MaxLines);
            if (next.AsSpan().SequenceEqual(State.Lines)) { return 0; }

            await Store(State with { Lines = next });
            return lines.Length;
        }

        public Task<CallTranscriptLine[]> Read(int skip = 0, int take = 500, CancellationToken ct = default)
        {
            this.RequireSameBrain();
            var start = Math.Clamp(skip, 0, State.Lines.Length);
            var count = Math.Min(Math.Clamp(take, 1, 500), State.Lines.Length - start);
            return Task.FromResult(State.Lines.AsSpan(start, count).ToArray());
        }
    }
}
