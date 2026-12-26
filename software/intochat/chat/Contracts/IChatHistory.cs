using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Models;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Software.Chat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Software.Chat.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
public interface IChatHistory : INeuron
{
    const string TypeName = ChatDefaults.HistoryNeuronType;
    const string DefaultKey = ChatDefaults.HistoryDefaultKey;

    [ReadOnly]
    Task<ChatHistorySnapshotDto> ReadHistoryAsync(bool includeArchived = false, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateAssistantThreadAsync(
        string title,
        string agentHandle = ChatDefaults.DefaultAgentId,
        ModelId? explicitModel = null,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSpecialistThreadAsync(
        string title,
        string specialistHandle,
        ModelId? explicitModel = null,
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

    Task TouchThreadAsync(string threadId, string? preview, DateTimeOffset updatedAt, CancellationToken ct = default);

    Task RenameThreadAsync(string threadId, string title, CancellationToken ct = default);

    Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default);

    Task SetFavouriteAsync(string threadId, bool favourite, CancellationToken ct = default);

    Task MoveToFolderAsync(string threadId, string? folder, CancellationToken ct = default);

    Task ArchiveAsync(string threadId, bool archived = true, CancellationToken ct = default);

    Task DeleteThreadAsync(string threadId, CancellationToken ct = default);
}
