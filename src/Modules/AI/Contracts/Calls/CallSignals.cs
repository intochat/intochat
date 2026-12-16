using DigitalBrain;

namespace IntoChat.OS.Modules.AI.Calls;

public sealed record CallRoomStateChanged(
    string RoomId,
    string ConversationId,
    bool Active,
    bool VideoEnabled,
    string? InitiatorName = null) : Signal;
