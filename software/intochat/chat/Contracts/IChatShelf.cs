using IntoChat.AI.Models;
using IntoChat.Capabilities.Identity;
using IntoChat.Sdk.AI;
using Orleans.Concurrency;

namespace IntoChat.Chat;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IChatShelf : INeuron
{
    const string TypeName = ChatDefaults.ShelfNeuronType;
    const string DefaultKey = ChatDefaults.ShelfDefaultKey;

    [ReadOnly]
    Task<ChatShelfSnapshotDto> ReadShelfAsync(bool includeArchived = false, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateAssistantThreadAsync(
        string title,
        string agentHandle = ChatDefaults.DefaultAgentId,
        ModelId? model = null,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSpecialistThreadAsync(
        string title,
        string specialistHandle,
        ModelId? model = null,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSquadRoomAsync(
        string title,
        string leadAgentHandle,
        string[] specialistHandles,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateFriendDmAsync(
        AccountId friend,
        BrainId friendBrain,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSharedRoomAsync(
        string title,
        RoomParticipant[] members,
        bool includeRoomOnlyIno = true,
        CancellationToken ct = default);

    Task<ChatMessageDto> SendMessageAsync(string threadId, SendMessageRequest request, CancellationToken ct = default);

    Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default);

    Task SetFavouriteAsync(string threadId, bool favourite, CancellationToken ct = default);

    Task MoveToFolderAsync(string threadId, string? folder, CancellationToken ct = default);

    Task ArchiveAsync(string threadId, bool archived = true, CancellationToken ct = default);
}
