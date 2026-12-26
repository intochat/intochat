using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Collections.Concurrent;
using IntoChat.Software.Calls.Application;
using IntoChat.Software.Calls.Domain;

namespace IntoChat.Software.Calls.Infrastructure;

public sealed class LiveKitOptions
{
    public const string SectionName = "LiveKit";
    public const string DefaultDevKey = "devkey";
    public const string DefaultDevSecret = "secret";

    public string ServerUrl { get; set; } = string.Empty;
    public string? InternalUrl { get; set; }
    public string ApiKey { get; set; } = DefaultDevKey;
    public string ApiSecret { get; set; } = DefaultDevSecret;
    public TimeSpan TokenTtl { get; set; } = TimeSpan.FromHours(1);

    public void EnsureSecureCredentials()
    {
        ServerUrl = ServerUrl?.Trim() ?? string.Empty;
        InternalUrl = string.IsNullOrWhiteSpace(InternalUrl) ? null : InternalUrl.Trim();
        ApiKey = ApiKey?.Trim() ?? string.Empty;
        ApiSecret = ApiSecret?.Trim() ?? string.Empty;

        if (Uri.TryCreate(ServerUrl, UriKind.Absolute, out var uri)
            && !uri.IsLoopback
            && !string.Equals(uri.Host, "livekit", StringComparison.OrdinalIgnoreCase)
            && (string.IsNullOrWhiteSpace(ApiKey)
                || string.IsNullOrWhiteSpace(ApiSecret)
                || string.Equals(ApiKey, DefaultDevKey, StringComparison.Ordinal)
                || string.Equals(ApiSecret, DefaultDevSecret, StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "Remote LiveKit servers cannot use empty or default 'devkey'/'secret' credentials. Configure LiveKit:ApiKey and a strong LiveKit:ApiSecret.");
        }
    }
}

internal sealed class InMemoryCallRoomRepository : ICallRoomRepository
{
    private readonly ConcurrentDictionary<string, CallRoom> _rooms = new(StringComparer.OrdinalIgnoreCase);

    public Task<CallRoomSnapshot?> FindAsync(CallId callId, CancellationToken ct)
        => Task.FromResult(_rooms.TryGetValue(callId.Value, out var room) ? Snapshot(room) : null);

    public Task<CallRoomSnapshot?> FindAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        => FindAsync(callId, ct);

    public Task<CallRoomSnapshot?> FindByInviteCodeAsync(string inviteCode, DateTimeOffset nowUtc, CancellationToken ct)
        => Task.FromResult(_rooms.Values.FirstOrDefault(room => room.IsInviteValid(inviteCode, nowUtc)) is { } room
            ? Snapshot(room)
            : null);

    public Task<CallRoomSnapshot> ConfigureAsync(
        BrainId hostBrain, CallId callId, string conversationId, bool includeIno, CallMedia media, CancellationToken ct)
    {
        var room = GetOrCreate(hostBrain, callId, conversationId);
        room.SetIncludeIno(includeIno);
        if (media == CallMedia.Video) { room.EnableVideo(); }
        return Task.FromResult(Snapshot(room)!);
    }

    public Task<(CallRoomSnapshot Room, bool WasEmpty)> JoinParticipantAsync(
        BrainId hostBrain, CallId callId, string conversationId, Participant participant,
        bool? includeIno, string? inviteCode, CancellationToken ct)
    {
        var room = GetOrCreate(hostBrain, callId, conversationId);
        if (includeIno.HasValue) { room.SetIncludeIno(includeIno.Value); }
        var wasEmpty = room.HumanCount == 0;
        room.Join(participant);
        return Task.FromResult((Snapshot(room)!, wasEmpty));
    }

    public Task LeaveParticipantAsync(BrainId hostBrain, CallId callId, ParticipantId participantId, CancellationToken ct)
    {
        if (_rooms.TryGetValue(callId.Value, out var room)) { room.Leave(participantId); }
        return Task.CompletedTask;
    }

    public Task<CallRoomSnapshot> IncludeInoAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
    {
        if (!_rooms.TryGetValue(callId.Value, out var room))
        {
            throw new InvalidOperationException($"Call room '{callId.Value}' was not found.");
        }

        room.SummonAssistant();
        return Task.FromResult(Snapshot(room)!);
    }

    public Task MarkAgentDispatchedAsync(BrainId hostBrain, CallId callId, bool dispatched, string? error, CancellationToken ct)
    {
        if (_rooms.TryGetValue(callId.Value, out var room)) { room.MarkAgentDispatched(dispatched, error); }
        return Task.CompletedTask;
    }

    public Task<CallInvite> IssueInviteAsync(
        BrainId hostBrain, CallId callId, string conversationId, string code, DateTimeOffset expiresAtUtc, CancellationToken ct)
        => Task.FromResult(GetOrCreate(hostBrain, callId, conversationId).IssueInvite(code, expiresAtUtc));

    public Task<CallTranscriptLine[]> ReadTranscriptAsync(BrainId hostBrain, CallId callId, CancellationToken ct)
        => Task.FromResult(Array.Empty<CallTranscriptLine>());

    private CallRoom GetOrCreate(BrainId hostBrain, CallId callId, string conversationId)
    {
        var room = _rooms.GetOrAdd(callId.Value, _ => new CallRoom(callId, conversationId, hostBrain: hostBrain.Value));
        if (string.IsNullOrWhiteSpace(room.HostBrain)) { room.SetHostBrain(hostBrain.Value); }
        return room;
    }

    private static CallRoomSnapshot? Snapshot(CallRoom room)
        => CallRoomState.Snapshot(CallRoomState.Persist(room), room.Id.Value, room.HostBrain ?? string.Empty);
}
