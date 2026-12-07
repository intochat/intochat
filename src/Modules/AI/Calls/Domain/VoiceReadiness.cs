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
    string? LocalUnavailableReason);

internal sealed record CallLaunchPlan(
    string Kind,
    string? WebSocketUrl = null,
    string? RoomId = null,
    bool IncludeIno = true,
    string? UnavailableReason = null,
    bool VideoEnabled = false)
{
    public static CallLaunchPlan ForWebSocketTalk(string wsUrl)
        => new("websocket_talk", WebSocketUrl: wsUrl);

    public static CallLaunchPlan ForPeerRoom(string roomId, bool includeIno, bool videoEnabled = false)
        => new("peer_room", RoomId: roomId, IncludeIno: includeIno, VideoEnabled: videoEnabled);

    public static CallLaunchPlan Unavailable(string reason)
        => new("unavailable", UnavailableReason: reason);
}
