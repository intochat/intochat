using IntoChat.Access;
using IntoChat.Sdk.AI;
using IntoChat.Software.Chat.Contracts;
using Orleans.Concurrency;

namespace IntoChat.Chat;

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
    Task AnswerCardAsync(string cardId, bool approved, IReadOnlyDictionary<string, string>? editedFields = null, CancellationToken ct = default);

    [Shared]
    Task ReactAsync(string entryId, string emoji, bool remove = false, CancellationToken ct = default);

    [Shared]
    Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default);

    [Shared]
    Task DeleteMessageAsync(string entryId, CancellationToken ct = default);
}
