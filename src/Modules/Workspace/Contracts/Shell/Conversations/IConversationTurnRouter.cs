using DigitalBrain;

namespace IntoChat.Modules.Flutter.Conversations;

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
