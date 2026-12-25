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
    Task<ChatShelfDto> ReadShelfAsync(bool includeArchived = false, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<ChatThreadPageDto> ReadThreadAsync(string threadId, long sinceRevision = 0, CancellationToken ct = default);

    [Orleans.Concurrency.ReadOnly]
    Task<ChatThreadSummaryDto[]> ListThreadsAsync(bool includeArchived = false, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateSessionAsync(string title, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateDmAsync(string friendAccount, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateRoomAsync(
        string title,
        string[] friendAccounts,
        bool includeAssistant = true,
        string? threadKey = null,
        CancellationToken ct = default);

    Task<ChatThreadSummaryDto> ConfigureThreadAsync(
        string threadId,
        int posture,
        int kind,
        string? title = null,
        string? leadAgentId = null,
        CancellationToken ct = default);

    Task<ChatAck> InviteMembersAsync(
        string threadId,
        string[] accounts,
        string? explicitFriendBrain = null,
        CancellationToken ct = default);

    Task<ChatAck> RemoveMemberAsync(string threadId, string account, CancellationToken ct = default);

    Task<ChatAck> ManageThreadAsync(
        string threadId,
        int action,
        string? value = null,
        bool flag = false,
        long revision = 0,
        CancellationToken ct = default);

    Task<ChatMessageDto> SendMessageAsync(string threadId, string text, CancellationToken ct = default);

    Task<ChatAck> RegenerateReplyAsync(string threadId, string replyEntryId, CancellationToken ct = default);

    Task<ChatAck> StopTurnAsync(string threadId, CancellationToken ct = default);

    Task<ChatAck> ReactMessageAsync(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default);

    Task<ChatAck> EditMessageAsync(string threadId, string entryId, string text, CancellationToken ct = default);

    Task<ChatAck> DeleteMessageAsync(string threadId, string entryId, CancellationToken ct = default);

    Task SetPinnedAsync(string threadId, bool pinned, CancellationToken ct = default);

    Task ArchiveAsync(string threadId, CancellationToken ct = default);
}
