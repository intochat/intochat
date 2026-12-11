using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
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

/// <summary>
/// The only authority check on the write path: it runs before the host-brain module scope, and the
/// neuron asks the same <see cref="CallAuthority"/> when a foreign caller reaches it directly.
/// </summary>
internal sealed class NeuronCallRoomRepository(
    INeuronProxies brains,
    CallAuthority authority,
    ICallerAmbient? callers = null,
    EdgeAuthority? edge = null) : ICallRoomRepository
{
    private readonly CallAuthority _authority = authority;

    private BrainId ResolveDefaultBrain() => callers?.Current?.Brain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

    private ICallRoom Proxy(BrainId hostBrain, CallId callId) => brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId.Value));

    private IDisposable? EnterHostModuleIfForeign(BrainId hostBrain)
        => edge is not null && callers?.Current is { } current && current.Brain != hostBrain
            ? edge.Enter(edge.Module(ICallRoom.Type, hostBrain))
            : null;

    private Task RequireAsync(CallRoomSnapshot? snapshot, BrainId host, CallAct act, string? inviteCode, CancellationToken ct)
        => _authority.RequireAsync(snapshot, host, callers?.Current, act, inviteCode, ct);

    // The module may read the full room (invites included) only to decide access; the caller gets it back
    // filtered by ForActor. A host or caller-less call reads it unchanged.
    private async Task<CallRoomSnapshot?> ReadAsHostAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        using (EnterHostModuleIfForeign(hostBrain))
        {
            return await Proxy(hostBrain, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
        }
    }

    private CallRoomSnapshot? ForCaller(CallRoomSnapshot? snapshot)
        => snapshot is null ? null : CallRoomState.ForActor(snapshot, callers?.Current?.Brain.Value);

    public Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct)
        => FindAsync(ResolveDefaultBrain(), callId, ct);

    public async Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await RequireAsync(snapshot, hostBrain, CallAct.Read, inviteCode: null, ct).ConfigureAwait(false);
        return ForCaller(snapshot);
    }

    public async Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();

        BrainId hostBrain;
        CallId roomId;
        if (CallInviteCode.TryParse(trimmed, out var parsedHost, out var parsedRoomId) && BrainId.IsValid(parsedHost))
        {
            hostBrain = new BrainId(parsedHost);
            roomId = parsedRoomId;
        }
        else
        {
            var dot = trimmed.LastIndexOf('.');
            if (dot <= 0) { return null; }
            hostBrain = ResolveDefaultBrain();
            roomId = CallId.From(trimmed[..dot]);
        }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var proxy = Proxy(hostBrain, roomId);
            if (!await proxy.IsInviteValidAsync(trimmed, nowUtc, ct).ConfigureAwait(false)) { return null; }
            return ForCaller(await proxy.GetSnapshotAsync(ct).ConfigureAwait(false));
        }
    }

    public async Task<CallRoomSnapshot> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        var actor = await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Configure, inviteCode: null, ct).ConfigureAwait(false);
        if (actor != CallActor.Host)
        {
            includeIno = false;
            if (snapshot is { Participants.Length: > 0 })
            {
                return ForCaller(snapshot)!;
            }
        }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var configured = await Proxy(hostBrain, callId)
                .ConfigureAsync(conversationId, includeIno, media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio, ct)
                .ConfigureAwait(false);
            return ForCaller(configured)!;
        }
    }

    public async Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        var actor = await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Join, inviteCode, ct).ConfigureAwait(false);
        if (actor != CallActor.Host) { includeIno = null; }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var result = await Proxy(hostBrain, callId)
                .JoinAsync(
                    conversationId,
                    participant.Id.Value,
                    participant.DisplayName,
                    participant.Kind == ParticipantKind.Human,
                    includeIno,
                    inviteCode,
                    ct)
                .ConfigureAwait(false);
            return (ForCaller(result.Snapshot)!, result.WasEmpty);
        }
    }

    public async Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Leave, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            await Proxy(hostBrain, callId).LeaveAsync(participantId.Value, ct).ConfigureAwait(false);
        }
    }

    public async Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Summon, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var included = await Proxy(hostBrain, callId).IncludeInoAsync(ct).ConfigureAwait(false);
            return ForCaller(included)!;
        }
    }

    public async Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.MarkAgentDispatched, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            await Proxy(hostBrain, callId).MarkAgentDispatchedAsync(dispatched, error, ct).ConfigureAwait(false);
        }
    }

    public async Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Invite, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var invite = await Proxy(hostBrain, callId)
                .IssueInviteAsync(conversationId, code, expiresAtUtc, ct)
                .ConfigureAwait(false);
            return new CallInvite(invite.Code, invite.ExpiresAtUtc);
        }
    }

    public async Task<CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        var snapshot = await ReadAsHostAsync(hostBrain, callId, ct).ConfigureAwait(false);
        await _authority.RequireAsync(snapshot, hostBrain, callers?.Current, CallAct.Read, inviteCode: null, ct).ConfigureAwait(false);

        using (EnterHostModuleIfForeign(hostBrain))
        {
            return await Proxy(hostBrain, callId).ReadTranscriptAsync(0, 500, ct).ConfigureAwait(false);
        }
    }
}
