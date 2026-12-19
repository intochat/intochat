using DigitalBrain.Contracts;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Modules.Identity.Contracts;

namespace IntoChat.OS.Modules.Apps;

[NeuronAlias(ChatWorkspaceDefaults.TypeName), DefaultNeuronType(ChatWorkspaceDefaults.TypeName), DefaultNeuronKey(ChatWorkspaceDefaults.DefaultKey)]
public interface IChatWorkspace
{
    [ReadOnlyCall, Interleaves]
    Task<ChatShelfDto> GetShelf(bool includeArchived = false, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<ChatThreadPageDto> GetThread(string threadId, long sinceRevision = 0, CancellationToken ct = default);

    [ReadOnlyCall, Interleaves]
    Task<ChatPresenceMemberDto[]> GetPresence(string threadId, CancellationToken ct = default);

    Task<ChatSendResultDto> SendMessage(
        string threadId,
        string text,
        ModelId? model = null,
        AttachmentRef[]? attachments = null,
        string? clientMessageId = null,
        string? replyToEntryId = null,
        CancellationToken ct = default);

    Task EditMessage(string threadId, string entryId, string text, CancellationToken ct = default);

    Task DeleteMessage(string threadId, string entryId, CancellationToken ct = default);

    Task ReactMessage(string threadId, string entryId, string emoji, bool remove = false, CancellationToken ct = default);

    Task StopRun(string threadId, CancellationToken ct = default);

    Task<string> RegenerateReply(string threadId, string replyEntryId, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateInoSession(string? title = null, ModelId? model = null, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateDm(AccountId friendAccount, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> CreateRoom(string title, AccountId[] friendAccounts, bool includeAssistant = true, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> AddMembers(string threadId, AccountId[] accounts, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> RemoveMember(string threadId, AccountId account, CancellationToken ct = default);

    Task<ChatThreadSummaryDto> OpenThread(string threadId, CancellationToken ct = default);

    Task RenameThread(string threadId, string title, CancellationToken ct = default);

    Task ArchiveThread(string threadId, CancellationToken ct = default);

    Task RestoreThread(string threadId, CancellationToken ct = default);

    Task<int> ClearTodaySessions(CancellationToken ct = default);

    Task SetFavourite(string threadId, bool favourite, CancellationToken ct = default);

    Task SetPinned(string threadId, bool pinned, CancellationToken ct = default);

    Task SetFolder(string threadId, string? folder, CancellationToken ct = default);

    Task MarkRead(string threadId, long revision, CancellationToken ct = default);

    Task LeaveThread(string threadId, CancellationToken ct = default);

    Task SelectModel(string threadId, ModelId model, bool makeDefault = false, CancellationToken ct = default);

    [Interleaves]
    Task SetTyping(string threadId, bool isTyping, CancellationToken ct = default);

    [Interleaves]
    Task HeartbeatPresence(string threadId, CancellationToken ct = default);
}
