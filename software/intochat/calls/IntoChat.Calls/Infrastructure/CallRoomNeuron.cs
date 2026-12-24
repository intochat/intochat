using IntoChat.Access;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.UI;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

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

internal interface ICallRoomGrain : ICallRoom, IGrainWithStringKey;

[GrainType(ICallRoom.Type)]
internal sealed class CallRoomNeuron : AggregateGrainBase<CallRoomPersistedState>, ICallRoomGrain
{
    private static readonly CallAuthority UnrosteredAuthority = new();
    private readonly IServiceProvider? _services;
    private readonly CallAuthority? _authority;

    [ActivatorUtilitiesConstructor]
    public CallRoomNeuron(
        [PersistentState("call-room", "brain-state")] IPersistentState<CallRoomPersistedState> state,
        IServiceProvider? services = null)
        : base(state)
    {
        _services = services;
        _authority = services?.GetService<CallAuthority>();
    }

    private CallAuthority Authority => _authority ?? UnrosteredAuthority;

    public async Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
    {
        if (!State.Initialized) { return null; }
        var snapshot = CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value);
        if (IsHostBrainCaller()) { return snapshot; }

        await RequireAsync(snapshot, CallAct.Read, inviteCode: null, ct).ConfigureAwait(true);
        return CallRoomState.ForActor(snapshot, Caller?.Brain.Value);
    }

    public async Task<CallRoomSnapshot> ConfigureAsync(
        string conversationId, bool includeIno, CallMediaKind media = CallMediaKind.Audio, CancellationToken ct = default)
    {
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            var snapshot = CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value);
            await RequireAsync(snapshot, CallAct.Configure, inviteCode: null, ct).ConfigureAwait(true);
            includeIno = false;
            if (State.Initialized && State.Participants.Length > 0) { return CallRoomState.ForActor(snapshot, Caller?.Brain.Value); }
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
        await Store(next).ConfigureAwait(true);
        return CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), Caller?.Brain.Value);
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
            await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Join, inviteCode, ct).ConfigureAwait(true);
        }

        var wasEmpty = State.Participants.Count(static p => p.IsHuman) == 0;
        var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value, fallbackConversationId: conversationId);
        if (sameBrain && includeIno == true) { room.SetIncludeIno(true); }
        var resolvedName = string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim();
        room.Join(new Participant(ParticipantId.From(participantId), resolvedName, isHuman ? ParticipantKind.Human : ParticipantKind.Agent));

        var next = CallRoomState.Persist(room);
        using var module = sameBrain ? null : OwnModule();
        await Store(next).ConfigureAwait(true);
        if (isHuman && wasEmpty)
        {
            await Publish(new CallRoomStateChanged(room.Id.Value, room.ConversationId, true, room.Media == CallMedia.Video, resolvedName)).ConfigureAwait(true);
            await Publish(new CallStarted(room.Id.Value, room.ConversationId, "peer")).ConfigureAwait(true);
        }

        return new CallRoomJoinResult(CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), Caller?.Brain.Value), wasEmpty);
    }

    public async Task LeaveAsync(string participantId, CancellationToken ct = default)
    {
        if (!State.Initialized) { return; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Leave, null, ct).ConfigureAwait(true); }

        var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value);
        room.Leave(ParticipantId.From(participantId));
        var resetDispatch = room.HumanCount == 0;
        if (resetDispatch) { room.MarkAgentDispatched(false, null); }

        var hadHumans = State.Participants.Any(static p => p.IsHuman);
        using var module = sameBrain ? null : OwnModule();
        await Store(CallRoomState.Persist(room)).ConfigureAwait(true);
        if (hadHumans && resetDispatch)
        {
            await Publish(new CallRoomStateChanged(room.Id.Value, room.ConversationId, false, room.Media == CallMedia.Video)).ConfigureAwait(true);
            await Publish(new CallEnded(room.Id.Value, room.ConversationId, TimeSpan.Zero, 0)).ConfigureAwait(true);
        }
    }

    public async Task<CallRoomSnapshot> IncludeInoAsync(CancellationToken ct = default)
    {
        RequireSameBrain();
        if (!State.Initialized) { throw new InvalidOperationException($"Call room '{Id.Key}' is not configured."); }

        var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value);
        room.SummonAssistant();
        var next = CallRoomState.Persist(room);
        await Store(next).ConfigureAwait(true);
        return CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value);
    }

    public async Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default)
    {
        RequireSameBrain();
        var next = State with
        {
            Initialized = true,
            RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
            AgentDispatched = dispatched,
            AgentDispatchError = error,
        };
        await Store(next).ConfigureAwait(true);
    }

    public async Task<CallRoomInvite> IssueInviteAsync(
        string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct = default)
    {
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Invite, null, ct).ConfigureAwait(true); }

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
        await Store(next).ConfigureAwait(true);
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
            transcript, pushToAsk, IntoChat.Chat.Contracts.ChatDefaults.DefaultAgentId, humanCount: humans));
    }

    public async Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default)
    {
        if (!State.Initialized) { return []; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain) { await RequireAsync(CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value), CallAct.Read, null, ct).ConfigureAwait(true); }

        using var module = sameBrain ? null : OwnModule();
        return await Brain.Get<ICallTranscript>(ICallTranscript.DefaultKey).Read(skip, take, ct).ConfigureAwait(true);
    }

    private Task RequireAsync(CallRoomSnapshot? snapshot, CallAct act, string? inviteCode, CancellationToken ct)
        => Authority.RequireAsync(snapshot, Id.Brain, Caller, act, inviteCode, ct);

    private bool IsHostBrainCaller() => Caller is { } caller && caller.Brain == Id.Brain;

    private IDisposable? OwnModule()
        => _services?.GetService<CallerAuthority>() is { } edge ? edge.Enter(edge.Module(ICallRoom.Type, Id.Brain)) : null;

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
