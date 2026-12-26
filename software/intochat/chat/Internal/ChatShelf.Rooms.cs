using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.AI;

namespace IntoChat.Chat.Internal;

internal sealed partial class ChatShelf
{
    public Task<ChatThreadSummaryDto> CreateFriendDmAsync(
        AccountId friend,
        BrainId friendBrain,
        CancellationToken ct = default)
    {
        if (!options.Value.EnableE2eeRooms)
        {
            throw new InvalidOperationException("E2EE rooms are disabled in ChatOptions.");
        }

        var participant = new RoomParticipant(friend, friendBrain, friend.Value);
        return CreateThreadCoreAsync(
            title: friend.Value,
            kind: ThreadKind.DirectFriendE2ee,
            posture: ThreadTrustPosture.CrossBrainShared,
            leadAgentHandle: ChatDefaults.DefaultAgentId,
            specialistHandles: [],
            participants: [participant],
            includeRoomOnlyIno: false,
            model: null,
            ct: ct);
    }

    public Task<ChatThreadSummaryDto> CreateSharedRoomAsync(
        string title,
        RoomParticipant[] members,
        bool includeRoomOnlyIno = true,
        CancellationToken ct = default)
    {
        if (!options.Value.EnableE2eeRooms)
        {
            throw new InvalidOperationException("E2EE rooms are disabled in ChatOptions.");
        }

        return CreateThreadCoreAsync(
            title: title,
            kind: ThreadKind.SharedGroupRoomE2ee,
            posture: ThreadTrustPosture.CrossBrainShared,
            leadAgentHandle: ChatDefaults.DefaultAgentId,
            specialistHandles: [],
            participants: members ?? [],
            includeRoomOnlyIno: includeRoomOnlyIno,
            model: null,
            ct: ct);
    }
}
