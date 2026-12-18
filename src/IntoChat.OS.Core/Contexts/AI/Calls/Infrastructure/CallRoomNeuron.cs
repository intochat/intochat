using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

// The persisted room. Its type name and members are user state: rename nothing here, only add.
internal sealed record CallRoomPersistedState
{
    public bool Initialized { get; init; }
    public string RoomId { get; init; } = string.Empty;
    public string ConversationId { get; init; } = string.Empty;
    public bool IncludeIno { get; init; } = true;
    public CallMediaKind Media { get; init; } = CallMediaKind.Audio;
    public bool AgentDispatched { get; init; }
    public string? AgentDispatchError { get; init; }
    public CallRoomParticipant[] Participants { get; init; } = [];
    public CallRoomParticipant[] Attendees { get; init; } = [];
    public CallRoomInvite[] Invites { get; init; } = [];
}

[Neuron(ICallRoom.Type)]
internal sealed class CallRoomNeuron : Neuron<CallRoomPersistedState>, ICallRoom
{
    // Hosts that compose the module get the roster-backed authority; a bare host still fails closed.
    private static readonly CallAuthority UnrosteredAuthority = new();
    private readonly IServiceProvider? _services;
    private readonly CallAuthority? _authority;

    public CallRoomNeuron() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public CallRoomNeuron(IServiceProvider? services = null)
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
        return CallRoomState.ForActor(snapshot, Context.Caller?.Brain.Value);
    }

    public async Task<CallRoomSnapshot> ConfigureAsync(
        string conversationId,
        bool includeIno,
        CallMediaKind media = CallMediaKind.Audio,
        CancellationToken ct = default)
    {
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            var snapshot = CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value);
            await RequireAsync(snapshot, CallAct.Configure, inviteCode: null, ct).ConfigureAwait(true);
            // Non-host peers may never configure an already-active room with the default assistant enabled or wipe live participants.
            includeIno = false;
            if (State.Initialized && State.Participants.Length > 0)
            {
                return CallRoomState.ForActor(snapshot, Context.Caller?.Brain.Value);
            }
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
        return CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), Context.Caller?.Brain.Value);
    }

    public async Task<CallRoomJoinResult> JoinAsync(
        string conversationId,
        string participantId,
        string displayName,
        bool isHuman,
        bool? includeIno = null,
        string? inviteCode = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(participantId);

        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireAsync(
                CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value),
                CallAct.Join,
                inviteCode,
                ct).ConfigureAwait(true);
        }

        var wasEmpty = State.Participants.Count(static p => p.IsHuman) == 0;
        var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value, fallbackConversationId: conversationId);
        // A join may bring the assistant into a room that lacks it, and may never take it away: the
        // room's assistant is a room decision (Configure/Summon), so one client joining with its
        // own default cannot mute the assistant for everybody else.
        if (sameBrain && includeIno == true)
        {
            room.SetIncludeIno(true);
        }

        room.Join(new Participant(
            ParticipantId.From(participantId),
            string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim(),
            isHuman ? ParticipantKind.Human : ParticipantKind.Agent));

        var next = CallRoomState.Persist(room);
        using var module = sameBrain ? null : OwnModule();
        await Store(next).ConfigureAwait(true);
        if (isHuman && wasEmpty)
        {
            await Publish(new CallRoomStateChanged(
                room.Id.Value,
                room.ConversationId,
                Active: true,
                VideoEnabled: room.Media == CallMedia.Video,
                InitiatorName: string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim())).ConfigureAwait(true);
        }

        return new CallRoomJoinResult(
            CallRoomState.ForActor(CallRoomState.Snapshot(next, Id.Key, Id.Brain.Value), Context.Caller?.Brain.Value),
            wasEmpty);
    }

    public async Task LeaveAsync(string participantId, CancellationToken ct = default)
    {
        if (!State.Initialized) { return; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireAsync(
                CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value),
                CallAct.Leave,
                inviteCode: null,
                ct).ConfigureAwait(true);
        }

        var room = CallRoomState.FromState(State, Id.Key, Id.Brain.Value);
        room.Leave(ParticipantId.From(participantId));
        var resetDispatch = room.HumanCount == 0;
        if (resetDispatch)
        {
            room.MarkAgentDispatched(false, null);
        }

        var hadHumans = State.Participants.Any(static p => p.IsHuman);
        using var module = sameBrain ? null : OwnModule();
        await Store(CallRoomState.Persist(room)).ConfigureAwait(true);
        if (hadHumans && resetDispatch)
        {
            await Publish(new CallRoomStateChanged(
                room.Id.Value,
                room.ConversationId,
                Active: false,
                VideoEnabled: room.Media == CallMedia.Video)).ConfigureAwait(true);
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
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct = default)
    {
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireAsync(
                CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value),
                CallAct.Invite,
                inviteCode: null,
                ct).ConfigureAwait(true);
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var invite = new CallRoomInvite(code.Trim(), expiresAtUtc);
        var invites = State.Invites
            .Where(i => !string.Equals(i.Code, invite.Code, StringComparison.Ordinal))
            .Append(invite)
            .ToArray();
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
        var defaultAgent = (_services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        return Task.FromResult(CallRoomState.FromState(State, Id.Key, Id.Brain.Value).ShouldInoRespond(
            transcript,
            pushToAsk,
            defaultAgent,
            humanCount: humans));
    }

    public async Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default)
    {
        if (!State.Initialized) { return []; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireAsync(
                CallRoomState.Snapshot(State, Id.Key, Id.Brain.Value),
                CallAct.Read,
                inviteCode: null,
                ct).ConfigureAwait(true);
        }

        // The transcript lives in a neighbour neuron of this same brain; a guest reads it through the
        // room's own authorization, as this brain's call-room module.
        using var module = sameBrain ? null : OwnModule();
        return await Brain.Get<ICallTranscript>(ICallTranscript.DefaultKey).Read(skip, take, ct).ConfigureAwait(true);
    }

    private Task RequireAsync(CallRoomSnapshot? snapshot, CallAct act, string? inviteCode, CancellationToken ct)
        => Authority.RequireAsync(snapshot, Id.Brain, Context.Caller, act, inviteCode, ct);

    private bool IsHostBrainCaller()
        => Context.Caller is null || Context.Caller.Brain == Id.Brain;

    private IDisposable? OwnModule()
        => _services?.GetService<EdgeAuthority>() is { } edge
            ? edge.Enter(edge.Module(ICallRoom.Type, Id.Brain))
            : null;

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
