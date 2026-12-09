using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Components;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Conversations;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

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
    public CallRoomInvite[] Invites { get; init; } = [];
}

[Neuron(ICallRoom.Type)]
internal sealed class CallRoomNeuron : Neuron<CallRoomPersistedState>, ICallRoom
{
    private readonly IServiceProvider? _services;

    public CallRoomNeuron() : this(null) { }

    [ActivatorUtilitiesConstructor]
    public CallRoomNeuron(IServiceProvider? services = null)
    {
        _services = services;
    }

    public async Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
    {
        if (!State.Initialized) { return null; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireParticipantOrFriendAsync().ConfigureAwait(true);
        }
        return ToSnapshot(State, includeInvites: sameBrain);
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
            await RequireParticipantOrFriendAsync().ConfigureAwait(true);
            // Non-host peers may never configure an already-active room with the default assistant enabled or wipe live participants.
            includeIno = false;
            if (State.Initialized && State.Participants.Length > 0)
            {
                return ToSnapshot(State, includeInvites: false);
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
        };
        using var module = sameBrain ? null : OwnModule();
        await Store(next).ConfigureAwait(true);
        return ToSnapshot(next, includeInvites: sameBrain);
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
            await AuthorizeForeignJoinAsync(participantId, inviteCode).ConfigureAwait(true);
        }

        var wasEmpty = State.Participants.Count(static p => p.IsHuman) == 0;
        var room = Rehydrate(conversationId);
        if (sameBrain && includeIno.HasValue)
        {
            room.SetIncludeIno(includeIno.Value);
        }
        room.Join(new Participant(
            ParticipantId.From(participantId),
            string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim(),
            isHuman ? ParticipantKind.Human : ParticipantKind.Agent));

        var next = ToPersistedState(room);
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
        return new CallRoomJoinResult(ToSnapshot(next, includeInvites: sameBrain), wasEmpty);
    }

    public async Task LeaveAsync(string participantId, CancellationToken ct = default)
    {
        if (!State.Initialized) { return; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await AuthorizeForeignLeaveAsync(participantId).ConfigureAwait(true);
        }

        var room = Rehydrate();
        room.Leave(ParticipantId.From(participantId));
        var resetDispatch = room.HumanCount == 0;
        if (resetDispatch)
        {
            room.MarkAgentDispatched(false, null);
        }

        var hadHumans = State.Participants.Any(static p => p.IsHuman);
        using var module = sameBrain ? null : OwnModule();
        await Store(ToPersistedState(room)).ConfigureAwait(true);
        if (hadHumans && resetDispatch)
        {
            await Publish(new CallRoomStateChanged(
                room.Id.Value,
                room.ConversationId,
                Active: false,
                VideoEnabled: room.Media == CallMedia.Video)).ConfigureAwait(true);
        }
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
            await RequireParticipantOrFriendAsync().ConfigureAwait(true);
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
        if (!State.Initialized && !State.IncludeIno) { return Task.FromResult(false); }
        if (!State.IncludeIno) { return Task.FromResult(false); }
        var persistedHumans = State.Participants.Count(static p => p.IsHuman);
        var humanCount = persistedHumans > 0 ? persistedHumans : (fallbackHumanCount ?? 0);
        if (pushToAsk || humanCount <= 1) { return Task.FromResult(true); }
        if (string.IsNullOrWhiteSpace(transcript)) { return Task.FromResult(false); }

        var defaultAgent = (_services?.GetService<ConversationDefaults>() ?? ConversationDefaults.Generic).DefaultAgentId;
        return Task.FromResult(CallRoom.MatchesWakeAddress(transcript, defaultAgent));
    }

    public async Task<CallTranscriptLine[]> ReadTranscriptAsync(int skip = 0, int take = 500, CancellationToken ct = default)
    {
        if (!State.Initialized) { return []; }
        var sameBrain = IsHostBrainCaller();
        if (!sameBrain)
        {
            await RequireParticipantOrFriendAsync().ConfigureAwait(true);
        }

        // The transcript lives in a neighbour neuron of this same brain; a guest reads it through the
        // room's own authorization, as this brain's call-room module.
        using var module = sameBrain ? null : OwnModule();
        return await Brain.Get<ICallTranscript>(ICallTranscript.DefaultKey).Read(skip, take, ct).ConfigureAwait(true);
    }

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

    private bool IsCallerParticipant(Caller caller)
    {
        var account = caller.For?.Account;
        return State.Participants.Any(p =>
            string.Equals(p.Id, caller.Brain.Value, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal)));
    }

    private async Task<bool> IsFriendAsync(Caller caller)
    {
        if (_services?.GetService<IFriendCheck>() is not { } roster) { return false; }
        var account = caller.For?.Account;
        var edge = _services.GetService<EdgeAuthority>();
        using var module = edge?.Enter(edge.Module(ICallRoom.Type, Id.Brain));
        if (!string.IsNullOrWhiteSpace(account) && await roster.IsFriend(Id.Brain, account).ConfigureAwait(true))
        {
            return true;
        }
        return !string.Equals(caller.Brain.Value, account, StringComparison.Ordinal)
            && await roster.IsFriend(Id.Brain, caller.Brain.Value).ConfigureAwait(true);
    }

    private async Task RequireParticipantOrFriendAsync()
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException($"Call room '{Id.Key}' requires a caller.");
        if (IsCallerParticipant(caller) || await IsFriendAsync(caller).ConfigureAwait(true))
        {
            return;
        }
        throw new UnauthorizedAccessException($"Call room '{Id.Key}' admits only its host, friends, or invited participants.");
    }

    private async Task AuthorizeForeignJoinAsync(string participantId, string? inviteCode)
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException($"Call room '{Id.Key}' requires a caller.");
        if (IsInviteValidCore(inviteCode, Context.Time.GetUtcNow()))
        {
            return;
        }

        if (!State.Initialized && !await IsFriendAsync(caller).ConfigureAwait(true))
        {
            throw new UnauthorizedAccessException($"Call room '{Id.Key}' can only be created by its host brain '{Id.Brain.Value}' or its confirmed friends.");
        }

        var account = caller.For?.Account;
        var matchesSelf = string.Equals(participantId.Trim(), caller.Brain.Value, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(participantId.Trim(), account, StringComparison.Ordinal));
        if (matchesSelf && (IsCallerParticipant(caller) || await IsFriendAsync(caller).ConfigureAwait(true)))
        {
            return;
        }

        throw new UnauthorizedAccessException($"Call room '{Id.Key}' admits only its host, friends, or valid invite holders.");
    }

    private async Task AuthorizeForeignLeaveAsync(string participantId)
    {
        var caller = Context.Caller ?? throw new UnauthorizedAccessException($"Call room '{Id.Key}' requires a caller.");
        var account = caller.For?.Account;
        var matchesSelf = string.Equals(participantId.Trim(), caller.Brain.Value, StringComparison.Ordinal)
            || (!string.IsNullOrEmpty(account) && string.Equals(participantId.Trim(), account, StringComparison.Ordinal));
        if (matchesSelf && (IsCallerParticipant(caller) || await IsFriendAsync(caller).ConfigureAwait(true)))
        {
            return;
        }

        throw new UnauthorizedAccessException($"Caller in brain '{caller.Brain.Value}' may not remove participant '{participantId}' from call room '{Id.Key}'.");
    }

    private CallRoom Rehydrate(string? fallbackConversationId = null)
    {
        var roomId = CallId.From(string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId);
        var convId = !string.IsNullOrWhiteSpace(State.ConversationId)
            ? State.ConversationId
            : (!string.IsNullOrWhiteSpace(fallbackConversationId) ? fallbackConversationId.Trim() : "main");
        var room = new CallRoom(
            roomId,
            convId,
            State.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
            State.IncludeIno,
            Id.Brain.Value);
        room.MarkAgentDispatched(State.AgentDispatched, State.AgentDispatchError);
        foreach (var p in State.Participants)
        {
            room.Join(new Participant(
                ParticipantId.From(p.Id),
                p.DisplayName,
                p.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
        }
        foreach (var inv in State.Invites)
        {
            room.IssueInvite(inv.Code, inv.ExpiresAtUtc);
        }
        return room;
    }

    private CallRoomPersistedState ToPersistedState(CallRoom room) => new()
    {
        Initialized = true,
        RoomId = room.Id.Value,
        ConversationId = room.ConversationId,
        IncludeIno = room.IncludeIno,
        Media = room.Media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio,
        AgentDispatched = room.AgentDispatched,
        AgentDispatchError = room.AgentDispatchError,
        Participants = room.Participants
            .Select(static p => new CallRoomParticipant(p.Id.Value, p.DisplayName, p.Kind == ParticipantKind.Human))
            .ToArray(),
        Invites = room.Invites
            .Select(static i => new CallRoomInvite(i.Code, i.ExpiresAtUtc))
            .ToArray(),
    };

    private CallRoomSnapshot ToSnapshot(CallRoomPersistedState s, bool includeInvites) => new(
        RoomId: string.IsNullOrWhiteSpace(s.RoomId) ? Id.Key : s.RoomId,
        ConversationId: s.ConversationId,
        IncludeIno: s.IncludeIno,
        Media: s.Media,
        AgentDispatched: s.AgentDispatched,
        AgentDispatchError: s.AgentDispatchError,
        Participants: s.Participants,
        Invites: includeInvites ? s.Invites : []);
}

internal sealed class NeuronCallRoomRepository(
    INeuronProxies brains,
    ICallerAmbient? callers = null,
    EdgeAuthority? edge = null,
    IFriendCheck? friendCheck = null) : ICallRoomRepository
{
    private BrainId ResolveDefaultBrain(BrainId? explicitBrain = null)
        => explicitBrain ?? callers?.Current?.Brain ?? new BrainId(IntoChatOSNames.DefaultOwnerBrainId);

    private ICallRoom Proxy(BrainId hostBrain, CallId callId)
        => brains.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, callId.Value));

    private IDisposable? EnterHostModuleIfForeign(BrainId hostBrain)
        => edge is not null && callers?.Current is { } c && c.Brain != hostBrain
            ? edge.Enter(edge.Module(ICallRoom.Type, hostBrain))
            : null;

    private async Task AuthorizeForeignFriendOrParticipantAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        if (callers?.Current is not { } caller || caller.Brain == hostBrain) { return; }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            var snap = await Proxy(hostBrain, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
            var account = caller.For?.Account;
            if (snap is not null && snap.Participants.Any(p =>
                    string.Equals(p.Id, caller.Brain.Value, StringComparison.Ordinal)
                    || (!string.IsNullOrEmpty(account) && string.Equals(p.Id, account, StringComparison.Ordinal))))
            {
                return;
            }
            if (friendCheck is not null)
            {
                if (!string.IsNullOrWhiteSpace(account) && await friendCheck.IsFriend(hostBrain, account, ct).ConfigureAwait(false))
                {
                    return;
                }
                if (await friendCheck.IsFriend(hostBrain, caller.Brain.Value, ct).ConfigureAwait(false))
                {
                    return;
                }
            }
        }

        throw new UnauthorizedAccessException($"Call room '{callId.Value}' admits only its host, confirmed friends, or valid invite holders.");
    }

    public async Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct)
    {
        var hostBrain = ResolveDefaultBrain();
        var proxy = Proxy(hostBrain, callId);
        var snapshot = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false)
            ?? await proxy.ConfigureAsync(conversationId, includeIno: true, CallMediaKind.Audio, ct).ConfigureAwait(false);
        return FromSnapshot(snapshot, hostBrain);
    }

    public Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct)
        => FindAsync(ResolveDefaultBrain(), callId, ct);

    public async Task<CallRoom?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        await AuthorizeForeignFriendOrParticipantAsync(hostBrain, callId, ct).ConfigureAwait(false);
        using (EnterHostModuleIfForeign(hostBrain))
        {
            var snapshot = await Proxy(hostBrain, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
            return snapshot is null ? null : FromSnapshot(snapshot, hostBrain);
        }
    }

    public async Task<CallRoom?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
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
            var snapshot = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
            return snapshot is null ? new CallRoom(roomId, "main", hostBrain: hostBrain.Value) : FromSnapshot(snapshot, hostBrain);
        }
    }

    public async Task<CallRoom> ConfigureAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        bool includeIno,
        CallMedia media,
        CancellationToken ct)
    {
        var isForeign = callers?.Current is { } caller && caller.Brain != hostBrain;
        if (isForeign)
        {
            await AuthorizeForeignFriendOrParticipantAsync(hostBrain, callId, ct).ConfigureAwait(false);
            includeIno = false;
        }

        using (EnterHostModuleIfForeign(hostBrain))
        {
            if (isForeign)
            {
                var existing = await Proxy(hostBrain, callId).GetSnapshotAsync(ct).ConfigureAwait(false);
                if (existing is not null && existing.Participants.Length > 0)
                {
                    return FromSnapshot(existing, hostBrain);
                }
            }
            var snapshot = await Proxy(hostBrain, callId)
                .ConfigureAsync(conversationId, includeIno, media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio, ct)
                .ConfigureAwait(false);
            return FromSnapshot(snapshot, hostBrain);
        }
    }

    public async Task<(CallRoom Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain,
        CallId callId,
        string conversationId,
        Participant participant,
        bool? includeIno,
        string? inviteCode,
        CancellationToken ct)
    {
        var isForeign = callers?.Current is { } caller && caller.Brain != hostBrain;
        if (isForeign)
        {
            bool validInvite;
            using (EnterHostModuleIfForeign(hostBrain))
            {
                validInvite = !string.IsNullOrWhiteSpace(inviteCode)
                    && await Proxy(hostBrain, callId).IsInviteValidAsync(inviteCode.Trim(), DateTimeOffset.UtcNow, ct).ConfigureAwait(false);
            }
            if (!validInvite)
            {
                await AuthorizeForeignFriendOrParticipantAsync(hostBrain, callId, ct).ConfigureAwait(false);
            }
            includeIno = null;
        }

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
            return (FromSnapshot(result.Snapshot, hostBrain), result.WasEmpty);
        }
    }

    public async Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        if (callers?.Current is { } caller && caller.Brain != hostBrain)
        {
            var account = caller.For?.Account;
            var isSelf = string.Equals(participantId.Value, caller.Brain.Value, StringComparison.Ordinal)
                || (!string.IsNullOrEmpty(account) && string.Equals(participantId.Value, account, StringComparison.Ordinal));
            if (!isSelf)
            {
                throw new UnauthorizedAccessException($"Caller in brain '{caller.Brain.Value}' may not remove participant '{participantId.Value}'.");
            }
        }
        using (EnterHostModuleIfForeign(hostBrain))
        {
            await Proxy(hostBrain, callId).LeaveAsync(participantId.Value, ct).ConfigureAwait(false);
        }
    }

    public async Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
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
        await AuthorizeForeignFriendOrParticipantAsync(hostBrain, callId, ct).ConfigureAwait(false);
        using (EnterHostModuleIfForeign(hostBrain))
        {
            var invite = await Proxy(hostBrain, callId)
                .IssueInviteAsync(conversationId, code, expiresAtUtc, ct)
                .ConfigureAwait(false);
            return new CallInvite(invite.Code, invite.ExpiresAtUtc);
        }
    }

    public Task SaveAsync(CallRoom room, CancellationToken ct)
    {
        throw new NotSupportedException("Use atomic ConfigureAsync, JoinParticipantAsync, LeaveParticipantAsync, MarkAgentDispatchedAsync, or IssueInviteAsync on ICallRoomRepository.");
    }

    private static CallRoom FromSnapshot(CallRoomSnapshot snapshot, BrainId hostBrain)
    {
        var room = new CallRoom(
            CallId.From(snapshot.RoomId),
            string.IsNullOrWhiteSpace(snapshot.ConversationId) ? "main" : snapshot.ConversationId,
            snapshot.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
            snapshot.IncludeIno,
            hostBrain.Value);
        room.MarkAgentDispatched(snapshot.AgentDispatched, snapshot.AgentDispatchError);
        foreach (var p in snapshot.Participants)
        {
            room.Join(new Participant(
                ParticipantId.From(p.Id),
                p.DisplayName,
                p.IsHuman ? ParticipantKind.Human : ParticipantKind.Agent));
        }
        foreach (var inv in snapshot.Invites)
        {
            room.IssueInvite(inv.Code, inv.ExpiresAtUtc);
        }
        return room;
    }
}
