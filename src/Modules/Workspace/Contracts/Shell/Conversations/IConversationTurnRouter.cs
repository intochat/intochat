using DigitalBrain;

namespace IntoChat.OS.Modules.Flutter.Conversations;

/// <summary>
/// Domain port for routing a posted user message to an agent turn without relying on a 2-second watchdog timer.
/// </summary>
public interface IConversationTurnRouter
{
    void DispatchTurn(
        IBrain brain,
        string conversationKey,
        string? leadAgentId,
        string? firstSeatedAgentId,
        UserMessagePosted signal,
        string defaultAgentId,
        bool isSharedRoomMention);
}
