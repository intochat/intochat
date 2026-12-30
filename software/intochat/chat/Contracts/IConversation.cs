using IntoChat.Access;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Identity.Friends;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;
using IntoChat.Software.Chat.Contracts;
using Orleans;
using Orleans.Concurrency;

namespace IntoChat.Software.Chat.Contracts;

public interface IConversationObserver : IGrainObserver
{
    [OneWay]
    Task OnStreamEvent(AgentTurnStreamEvent ev);

    [OneWay]
    Task OnConversationChanged(long revision);
}

[Shareable, NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
public interface IConversation : INeuron, IAgentTurnSink
{
    new const string TypeName = ChatDefaults.ThreadNeuronType;

    Task InitializeAsync(InitializeConversationCommand command, CancellationToken ct = default);

    [Shared, ReadOnly]
    Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default);

    [Shared]
    Task<ChatMessageDto> PostUserMessageAsync(PostMessageCommand command, CancellationToken ct = default);

    [Shared]
    Task StopActiveTurnAsync(CancellationToken ct = default);

    [Shared]
    Task RetryTurnAsync(string? failedEntryId = null, CancellationToken ct = default);

    [Shared]
    Task AnswerCardAsync(string cardId, bool approved, IReadOnlyDictionary<string, string>? editedFields = null, CancellationToken ct = default);

    [Shared]
    Task ReactAsync(string entryId, string emoji, bool remove = false, CancellationToken ct = default);

    [Shared]
    Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default);

    [Shared]
    Task DeleteMessageAsync(string entryId, CancellationToken ct = default);

    [Shared]
    Task SetExplicitModelAsync(ModelId? explicitModel, CancellationToken ct = default);

    [Shared]
    Task RenameAsync(string title, CancellationToken ct = default);

    [Shared, AlwaysInterleave]
    Task SubscribeAsync(IConversationObserver observer);

    [Shared, AlwaysInterleave]
    Task UnsubscribeAsync(IConversationObserver observer);
}
