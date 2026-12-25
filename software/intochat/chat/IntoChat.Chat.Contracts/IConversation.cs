using System.ComponentModel;
using IntoChat.Access;
using IntoChat.Contracts;

namespace IntoChat.Chat.Contracts;

[Signal("chat.conversation.delta")]
public sealed record ConversationDelta(
    string ThreadId,
    string ReplyId,
    string Chunk,
    long Revision) : Signal;

[Shareable, NeuronAlias(TypeName), DefaultNeuronType(TypeName)]
[Description("Per-thread conversation neuron supporting 1:1 @Ino sessions and cross-brain shared rooms.")]
public interface IConversation : IGrainWithStringKey
{
    const string TypeName = "chat.conversation";

    [Shared, Orleans.Concurrency.ReadOnly]
    Task<ChatThreadPageDto> ReadPageAsync(long sinceRevision = 0, CancellationToken ct = default);

    [Shared]
    Task<ChatMessageDto> AppendUserMessageAsync(string authorId, string text, CancellationToken ct = default);

    [Shared]
    Task<string> BeginReplyAsync(string agentHandle, string? inReplyToEntryId = null, CancellationToken ct = default);

    [Shared]
    Task StreamDeltaAsync(string replyId, string chunk, CancellationToken ct = default);

    [Shared]
    Task CompleteReplyAsync(string replyId, CancellationToken ct = default);

    [Shared]
    Task StopActiveTurnAsync(CancellationToken ct = default);

    [Shared]
    Task ReactAsync(string entryId, string emoji, CancellationToken ct = default);

    [Shared]
    Task RemoveReactionAsync(string entryId, string emoji, CancellationToken ct = default);

    [Shared]
    Task EditMessageAsync(string entryId, string newText, CancellationToken ct = default);

    [Shared]
    Task DeleteMessageAsync(string entryId, CancellationToken ct = default);
}
