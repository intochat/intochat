namespace IntoChat.OS.Modules.AI.Calls.Presentation;

internal sealed record JoinCallRequest(
    string RoomId,
    string ConversationId,
    string? DisplayName = null,
    bool? IncludeIno = null,
    string? HostBrain = null,
    string? ConversationHost = null,
    string? ModelId = null,
    string? Voice = null);

internal sealed record LeaveCallRequest(
    string RoomId,
    string? HostBrain = null,
    string? ConversationHost = null,
    string? ConversationId = null);

internal sealed record SummonInoRequest(string RoomId, string? HostBrain = null);

internal sealed record SyncCallsRequest(string[] HostBrains);

internal sealed record CreateInviteRequest(
    string ConversationId,
    int? TtlMinutes = null,
    string? HostBrain = null,
    string? ConversationHost = null);

internal sealed record JoinByInviteRequest(string InviteCode, string? DisplayName = null);

internal sealed record StartCallRequest(
    string ConversationId,
    string? Mode = null,
    bool IncludeIno = true,
    string? RoomId = null,
    bool VideoEnabled = false,
    string? HostBrain = null);
