using DigitalBrain;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

public sealed record CallRoomPersistedState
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
    public Task<CallRoomSnapshot?> GetSnapshotAsync(CancellationToken ct = default)
        => Task.FromResult(State.Initialized ? ToSnapshot(State) : null);

    public async Task<CallRoomSnapshot> ConfigureAsync(
        string conversationId,
        bool includeIno,
        CallMediaKind media = CallMediaKind.Audio,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        var next = State with
        {
            Initialized = true,
            RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
            ConversationId = conversationId.Trim(),
            IncludeIno = includeIno,
            Media = media,
        };
        await Store(next);
        return ToSnapshot(next);
    }

    public async Task<CallRoomJoinResult> JoinAsync(
        string conversationId,
        string participantId,
        string displayName,
        bool isHuman,
        bool? includeIno = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationId);
        ArgumentException.ThrowIfNullOrWhiteSpace(participantId);

        var wasEmpty = State.Participants.Count(static p => p.IsHuman) == 0;
        var list = State.Participants
            .Where(p => !string.Equals(p.Id, participantId, StringComparison.Ordinal))
            .Append(new CallRoomParticipant(participantId.Trim(), string.IsNullOrWhiteSpace(displayName) ? participantId.Trim() : displayName.Trim(), isHuman))
            .ToArray();

        var next = State with
        {
            Initialized = true,
            RoomId = string.IsNullOrWhiteSpace(State.RoomId) ? Id.Key : State.RoomId,
            ConversationId = string.IsNullOrWhiteSpace(State.ConversationId) ? conversationId.Trim() : State.ConversationId,
            IncludeIno = includeIno ?? State.IncludeIno,
            Participants = list,
        };
        await Store(next);
        return new CallRoomJoinResult(ToSnapshot(next), wasEmpty);
    }

    public async Task LeaveAsync(string participantId, CancellationToken ct = default)
    {
        if (!State.Initialized) { return; }
        var next = State with
        {
            Participants = State.Participants
                .Where(p => !string.Equals(p.Id, participantId, StringComparison.Ordinal))
                .ToArray(),
        };
        await Store(next);
    }

    public async Task MarkAgentDispatchedAsync(bool dispatched, string? error = null, CancellationToken ct = default)
    {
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
        string conversationId,
        string code,
        DateTimeOffset expiresAtUtc,
        CancellationToken ct = default)
    {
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
        await Store(next);
        return invite;
    }

    public Task<bool> IsInviteValidAsync(string code, DateTimeOffset nowUtc, CancellationToken ct = default)
    {
        if (!State.Initialized || string.IsNullOrWhiteSpace(code)) { return Task.FromResult(false); }
        var trimmed = code.Trim();
        var valid = State.Invites.Any(i => string.Equals(i.Code, trimmed, StringComparison.Ordinal) && i.ExpiresAtUtc > nowUtc);
        return Task.FromResult(valid);
    }

    public Task<bool> ShouldInoRespond(string? transcript, bool pushToAsk, int? fallbackHumanCount = null, CancellationToken ct = default)
    {
        if (!State.IncludeIno) { return Task.FromResult(false); }
        var persistedHumans = State.Participants.Count(static p => p.IsHuman);
        var humanCount = persistedHumans > 0 ? persistedHumans : (fallbackHumanCount ?? 0);
        if (pushToAsk || humanCount <= 1) { return Task.FromResult(true); }
        if (string.IsNullOrWhiteSpace(transcript)) { return Task.FromResult(false); }

        var lower = transcript.Trim().ToLowerInvariant();
        var addressed = lower.Contains("hey ino", StringComparison.Ordinal)
            || lower.StartsWith("ino,", StringComparison.Ordinal)
            || lower.StartsWith("ino ", StringComparison.Ordinal)
            || lower.Contains("@ino", StringComparison.Ordinal);
        return Task.FromResult(addressed);
    }

    public Task PublishTranscriptAsync(CallTranscriptSpoken spoken, CancellationToken ct = default)
        => Publish(spoken);

    private CallRoomSnapshot ToSnapshot(CallRoomPersistedState s) => new(
        RoomId: string.IsNullOrWhiteSpace(s.RoomId) ? Id.Key : s.RoomId,
        ConversationId: s.ConversationId,
        IncludeIno: s.IncludeIno,
        Media: s.Media,
        AgentDispatched: s.AgentDispatched,
        AgentDispatchError: s.AgentDispatchError,
        Participants: s.Participants,
        Invites: s.Invites);
}

internal sealed class NeuronCallRoomRepository(INeuronProxies brains) : ICallRoomRepository
{
    private ICallRoom Proxy(CallId callId)
        => brains.Get<ICallRoom>(ICallRoom.IdOf(callId.Value));

    public async Task<CallRoom> GetOrCreateAsync(CallId callId, string conversationId, CancellationToken ct)
    {
        var proxy = Proxy(callId);
        var snapshot = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false)
            ?? await proxy.ConfigureAsync(conversationId, includeIno: true, CallMediaKind.Audio, ct).ConfigureAwait(false);
        return FromSnapshot(snapshot);
    }

    public async Task<CallRoom?> FindAsync(CallId callId, CancellationToken ct)
    {
        var snapshot = await Proxy(callId).GetSnapshotAsync(ct).ConfigureAwait(false);
        return snapshot is null ? null : FromSnapshot(snapshot);
    }

    public async Task<CallRoom?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(inviteCode)) { return null; }
        var trimmed = inviteCode.Trim();
        var dot = trimmed.LastIndexOf('.');
        if (dot <= 0) { return null; }

        var roomId = trimmed[..dot];
        var proxy = Proxy(CallId.From(roomId));
        if (!await proxy.IsInviteValidAsync(trimmed, nowUtc, ct).ConfigureAwait(false)) { return null; }

        var snapshot = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
        return snapshot is null ? null : FromSnapshot(snapshot);
    }

    public async Task SaveAsync(CallRoom room, CancellationToken ct)
    {
        var proxy = Proxy(room.Id);
        await proxy.ConfigureAsync(
            room.ConversationId,
            room.IncludeIno,
            room.Media == CallMedia.Video ? CallMediaKind.Video : CallMediaKind.Audio,
            ct).ConfigureAwait(false);
        await proxy.MarkAgentDispatchedAsync(room.AgentDispatched, room.AgentDispatchError, ct).ConfigureAwait(false);

        var existing = await proxy.GetSnapshotAsync(ct).ConfigureAwait(false);
        var desiredIds = room.Participants.Select(static p => p.Id.Value).ToHashSet(StringComparer.Ordinal);
        if (existing is not null)
        {
            foreach (var old in existing.Participants)
            {
                if (!desiredIds.Contains(old.Id))
                {
                    await proxy.LeaveAsync(old.Id, ct).ConfigureAwait(false);
                }
            }
        }

        foreach (var p in room.Participants)
        {
            await proxy.JoinAsync(
                room.ConversationId,
                p.Id.Value,
                p.DisplayName,
                p.Kind == ParticipantKind.Human,
                room.IncludeIno,
                ct).ConfigureAwait(false);
        }

        foreach (var invite in room.Invites)
        {
            await proxy.IssueInviteAsync(room.ConversationId, invite.Code, invite.ExpiresAtUtc, ct).ConfigureAwait(false);
        }
    }

    private static CallRoom FromSnapshot(CallRoomSnapshot snapshot)
    {
        var room = new CallRoom(
            CallId.From(snapshot.RoomId),
            string.IsNullOrWhiteSpace(snapshot.ConversationId) ? "main" : snapshot.ConversationId,
            snapshot.Media == CallMediaKind.Video ? CallMedia.Video : CallMedia.Audio,
            snapshot.IncludeIno);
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
