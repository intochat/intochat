using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Software.Calls.Domain;
using IntoChat.Sdk.AI.Voice;
using LiveKit.Rtc;
using Microsoft.Extensions.Logging;

namespace IntoChat.Software.Calls.Infrastructure;

internal sealed class LiveKitRoomParticipantTracker
{
    private static readonly TimeSpan HumanJoinTimeout = TimeSpan.FromSeconds(30);

    private readonly Room _room;
    private readonly CallId _roomId;
    private readonly BrainId _hostBrain;
    private readonly CallRecord _callRecord;
    private readonly TimeProvider _clock;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _sessionCts;
    private readonly TaskCompletionSource _disconnectedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _humanJoinedTcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, string> _observedHumans = new(StringComparer.Ordinal);
    private ICallEventSink? _eventSink;
    private bool _capabilitiesPublished;
    private string? _answerReason;

    public LiveKitRoomParticipantTracker(
        Room room, CallId roomId, BrainId hostBrain, CallRecord callRecord, TimeProvider clock, ILogger logger, CancellationTokenSource sessionCts)
    {
        _room = room;
        _roomId = roomId;
        _hostBrain = hostBrain;
        _callRecord = callRecord;
        _clock = clock;
        _logger = logger;
        _sessionCts = sessionCts;
        Session = new CallSession(hostBrain);
        SeedExistingParticipants();
    }

    public CallSession Session { get; }
    public IReadOnlyDictionary<string, string> ObservedHumans => _observedHumans;
    public Task DisconnectedTask => _disconnectedTcs.Task;

    public void AttachEvents(ICallEventSink eventSink)
    {
        _eventSink = eventSink;
        _room.Disconnected += OnDisconnected;
        _room.ParticipantConnected += OnParticipantConnected;
        _room.ParticipantDisconnected += OnParticipantDisconnected;
    }

    public void DetachEvents()
    {
        _room.Disconnected -= OnDisconnected;
        _room.ParticipantConnected -= OnParticipantConnected;
        _room.ParticipantDisconnected -= OnParticipantDisconnected;
    }

    public void MarkCapabilitiesPublished(string? answerReason)
    {
        _answerReason = answerReason;
        _capabilitiesPublished = true;
    }

    public void ObserveParticipant(string identity, string? name)
        => _observedHumans[identity] = string.IsNullOrWhiteSpace(name) ? identity : name;

    public async Task<bool> WaitForHumanOrDisconnectAsync(CancellationToken ct)
    {
        if (CountHumans(_room) > 0) { return true; }
        var winner = await Task.WhenAny(_humanJoinedTcs.Task, _disconnectedTcs.Task, Task.Delay(HumanJoinTimeout, _clock, ct)).ConfigureAwait(false);
        return winner != _disconnectedTcs.Task && _room.IsConnected && (CountHumans(_room) > 0 || winner == _humanJoinedTcs.Task);
    }

    public static bool IsAgentIdentity(string? identity)
        => !string.IsNullOrWhiteSpace(identity) && identity.Trim().StartsWith("agent-", StringComparison.OrdinalIgnoreCase);

    public static int CountHumans(Room room)
        => room.RemoteParticipants.Values.Count(static p => !IsAgentIdentity(p.Identity));

    public static Task<Caller> ResolveHostOwnerCallerAsync(
        BrainId hostBrain, CallerAuthority edge, object? identity, ILogger logger, CancellationToken ct)
    {
        _ = identity;
        _ = logger;
        _ = ct;
        return Task.FromResult(edge.Person(hostBrain.Value, hostBrain.Value, hostBrain));
    }

    public static CallRecordParticipantDto[] BuildRecordParticipants(
        CallRoomSnapshot? room, BrainId host, string hostAccount, IReadOnlyDictionary<string, string>? observedHumans = null)
    {
        var merged = MergeHumanParticipants(room, observedHumans);
        var list = new List<CallRecordParticipantDto>(merged.Count + 1);
        foreach (var p in merged.Values)
        {
            var registered = BrainId.IsValid(p.Id);
            var role = string.Equals(p.Id, host.Value, StringComparison.Ordinal)
                ? CallRecordParticipantDto.RoleHost
                : registered ? CallRecordParticipantDto.RoleParticipant : CallRecordParticipantDto.RoleGuest;
            list.Add(new CallRecordParticipantDto(
                registered ? p.Id : string.Empty,
                registered ? (string.Equals(p.Id, host.Value, StringComparison.Ordinal) ? hostAccount : p.Id) : null,
                p.DisplayName,
                role));
        }

        if (!list.Any(static p => string.Equals(p.Role, CallRecordParticipantDto.RoleHost, StringComparison.Ordinal)))
        {
            list.Insert(0, new CallRecordParticipantDto(host.Value, hostAccount, hostAccount, CallRecordParticipantDto.RoleHost));
        }

        return [.. list];
    }

    private static Dictionary<string, CallRoomParticipant> MergeHumanParticipants(
        CallRoomSnapshot? room, IReadOnlyDictionary<string, string>? observedHumans)
    {
        var merged = new Dictionary<string, CallRoomParticipant>(StringComparer.Ordinal);
        foreach (var p in (room?.Attendees ?? []).Concat(room?.Participants ?? []))
        {
            if (p.IsHuman && !string.IsNullOrWhiteSpace(p.Id)) { merged[p.Id] = p; }
        }

        if (observedHumans is not null)
        {
            foreach (var (id, display) in observedHumans)
            {
                if (!string.IsNullOrWhiteSpace(id) && !IsAgentIdentity(id) && !merged.ContainsKey(id))
                {
                    merged[id] = new CallRoomParticipant(id, string.IsNullOrWhiteSpace(display) ? id : display, true);
                }
            }
        }

        return merged;
    }

    private void SeedExistingParticipants()
    {
        foreach (var existing in _room.RemoteParticipants.Values)
        {
            if (!IsAgentIdentity(existing.Identity)) { ObserveParticipant(existing.Identity, existing.Name); }
        }

        var ownerPresent = _room.RemoteParticipants.Values.Any(p => string.Equals(p.Identity, _hostBrain.Value, StringComparison.Ordinal));
        Session.Seed(CountHumans(_room), ownerPresent);
    }

    private void OnDisconnected(object? _, LiveKit.Proto.DisconnectReason __)
    {
        _disconnectedTcs.TrySetResult();
        _sessionCts.Cancel();
    }

    private void OnParticipantConnected(object? _, LiveKit.Rtc.Participant participant)
    {
        if (IsAgentIdentity(participant.Identity)) { return; }
        ObserveParticipant(participant.Identity, participant.Name);
        Session.Joined(participant.Identity);
        _callRecord.RecordParticipant(participant.Identity);
        _humanJoinedTcs.TrySetResult();
        if (_capabilitiesPublished && _eventSink is not null)
        {
            _ = _eventSink.PublishCapabilitiesAsync(Session.Answers, true, _answerReason, CancellationToken.None);
        }
    }

    private void OnParticipantDisconnected(object? _, LiveKit.Rtc.Participant participant)
    {
        if (IsAgentIdentity(participant.Identity)) { return; }
        Session.Left(participant.Identity);
        if (CountHumans(_room) == 0)
        {
            _logger.LogInformation("Last human participant left LiveKit room {RoomId}; stopping assistant session.", _roomId.Value);
            _sessionCts.Cancel();
        }
    }
}
