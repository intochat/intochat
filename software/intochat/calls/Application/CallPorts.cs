using CallTranscriptLine = IntoChat.Software.Calls.Contracts.CallTranscriptLine;
using IntoChat.Software.Calls.Contracts;
using IntoChat.Software.Calls.Infrastructure.Voice;
using IntoChat.Software.Calls.Domain;

namespace IntoChat.Software.Calls.Application;

internal sealed record AgentDispatchResult(bool Dispatched, string? Error = null);

internal sealed record CallVoicePreferences(
    string? ModelId = null,
    string? Voice = null,
    bool CaptionsOnly = false);

internal sealed record CallAgentDispatchOptions(
    string? ModelId = null,
    string? Voice = null,
    bool VideoEnabled = false);

internal interface IInoCallAgentHost
{
    Task<AgentDispatchResult> EnsureJoinedAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CallVoicePreferences? voicePreferences,
        CancellationToken ct = default);

    Task LeaveAsync(CallId roomId, CancellationToken ct = default);

    Task<AgentDispatchResult> SummonAsync(
        BrainId hostBrain,
        CallId roomId,
        string conversationId,
        bool videoEnabled,
        CancellationToken ct = default);
}

internal sealed record RoomJoinToken(
    string ServerUrl,
    string Token,
    string RoomName,
    string ParticipantIdentity,
    bool AgentDispatched = false,
    string? AgentDispatchError = null,
    string? HostBrain = null,
    string? ConversationBrain = null,
    bool CanSummonIno = false);

internal sealed record CallInviteTicket(
    string RoomId,
    string InviteCode,
    string JoinPath,
    DateTimeOffset ExpiresAtUtc);

internal sealed record CallRoomStatus(
    string RoomId,
    string ConversationId,
    int HumanCount,
    bool IsActive,
    IReadOnlyList<string> ParticipantNames,
    bool IncludeIno = true,
    bool AgentDispatched = false,
    string? AgentDispatchError = null,
    bool VideoEnabled = false,
    string? HostBrain = null);

internal enum CallTransportKind
{
    MeshDirect,
    CloudRtc,
    LocalLiveKit,
}

internal interface ICallTransport
{
    CallTransportKind Kind => CallTransportKind.LocalLiveKit;
    bool IsConfigured => true;
    Task<RoomJoinToken> ConnectAsync(CallId roomId, Participant participant, CancellationToken ct);
    Task<AgentDispatchResult> DispatchAgentAsync(CallId roomId, string brainId, string conversationId, CancellationToken ct);

    Task<AgentDispatchResult> DispatchAgentAsync(
        CallId roomId,
        string brainId,
        string conversationId,
        CallAgentDispatchOptions? options,
        CancellationToken ct)
        => DispatchAgentAsync(roomId, brainId, conversationId, ct);
}

internal interface ICallTransportResolver
{
    bool IsConfigured { get; }
    ICallTransport Resolve(CallTransportKind? preferred = null);
}

internal interface IMediaRoomPort : ICallTransport
{
    Task<RoomJoinToken> IssueJoinTokenAsync(CallId roomId, Participant participant, CancellationToken ct);

    Task<RoomJoinToken> ICallTransport.ConnectAsync(CallId roomId, Participant participant, CancellationToken ct)
        => IssueJoinTokenAsync(roomId, participant, ct);
}
