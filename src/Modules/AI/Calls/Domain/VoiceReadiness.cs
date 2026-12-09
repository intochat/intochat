namespace IntoChat.OS.Modules.AI.Calls.Domain;

internal enum VoiceModePreference
{
    Auto,
    CloudWebRtc,
    LocalPipeline,
    PeerRoom,
}

internal sealed record VoiceReadiness(
    bool CloudWebRtcReady,
    bool LocalTalkReady,
    bool DictationReady,
    string? CloudUnavailableReason,
    string? LocalUnavailableReason,
    bool DictationReachable = true,
    string? DictationError = null);

internal sealed record CallLaunchPlan(
    string Kind,
    string? WebSocketUrl = null,
    string? RoomId = null,
    bool IncludeIno = true,
    string? UnavailableReason = null,
    bool VideoEnabled = false,
    string? HostBrain = null,
    string? ConversationBrain = null)
{
    public static CallLaunchPlan ForWebSocketTalk(string wsUrl)
        => new("websocket_talk", WebSocketUrl: wsUrl);

    public static CallLaunchPlan ForPeerRoom(
        string roomId,
        bool includeIno,
        bool videoEnabled = false,
        string? hostBrain = null,
        string? conversationBrain = null)
        => new(
            "peer_room",
            RoomId: roomId,
            IncludeIno: includeIno,
            VideoEnabled: videoEnabled,
            HostBrain: hostBrain,
            ConversationBrain: conversationBrain);

    public static CallLaunchPlan Unavailable(string reason)
        => new("unavailable", UnavailableReason: reason);
}
