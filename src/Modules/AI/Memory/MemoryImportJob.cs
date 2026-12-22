using IntoChat.OS.Modules.AI;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class MemoryImportJob
{
    public MemoryImportJob(
        OrchestrationId workId, string attachmentId, string fileName, string importerId,
        string conversationKey, string ownerScriptId, int total, long cursor = 0, int done = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(attachmentId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(importerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(conversationKey);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerScriptId);

        WorkId = workId;
        AttachmentId = attachmentId;
        FileName = fileName;
        ImporterId = importerId;
        ConversationKey = conversationKey;
        OwnerScriptId = ownerScriptId;
        Total = Math.Max(0, total);
        Cursor = Math.Max(0, cursor);
        Done = Math.Max(0, done);
    }

    public OrchestrationId WorkId { get; }
    public string AttachmentId { get; }
    public string FileName { get; }
    public string ImporterId { get; }
    public string ConversationKey { get; }
    public string OwnerScriptId { get; }
    public int Total { get; }
    public long Cursor { get; private set; }
    public int Done { get; private set; }
    public bool IsCancelled { get; private set; }
    public bool IsCompleted { get; private set; }
    public bool IsFailed { get; private set; }
    public string? FailureReason { get; private set; }
    public bool IsTerminal => IsCancelled || IsCompleted || IsFailed;

    public void Advance(int rowCount, long nextCursor)
    {
        if (IsTerminal || rowCount <= 0) { return; }
        Done += rowCount;
        Cursor = nextCursor;
    }

    public void Cancel() { if (!IsTerminal) { IsCancelled = true; } }
    public void Complete() { if (!IsTerminal) { IsCompleted = true; } }

    public void Fail(string reason)
    {
        if (IsTerminal) { return; }
        IsFailed = true;
        FailureReason = reason;
    }

    public bool ShouldReportProgress(int pageSize)
        => !IsTerminal && Total > pageSize && Math.Max(1, Done / Math.Max(1, pageSize)) % 4 == 0;
}
