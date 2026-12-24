using System.ComponentModel;
using IntoChat.Contracts;

namespace IntoChat.Chat.Contracts;

[NeuronAlias(TypeName), DefaultNeuronType(TypeName), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain shelf managing chat sessions, E2EE rooms, pinning, archiving, and message dispatch.")]
public interface IChatShelf : IGrainWithStringKey
{
    const string TypeName = "chat.shelf";
    const string DefaultKey = "default";

    [Orleans.Concurrency.ReadOnly]
    Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default);

    Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default);

    Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default);

    Task ArchiveAsync(string threadId, CancellationToken ct = default);
}
