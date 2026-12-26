namespace IntoChat.Sdk.Tools;

public enum ToolApprovalScope
{
    Once = 0,
    Session = 1,
    Always = 2,
}

public sealed record ToolExecutionRequest(
    string BrainId,
    string ConversationKey,
    string ToolName,
    string? Command = null,
    string? Path = null,
    string? WorkspaceRoot = null,
    bool IsKillSwitchEngaged = false,
    bool IsWriteOperation = false,
    ReadOnlyMemory<byte> PreWriteSnapshotPayload = default,
    string PreWriteContentType = "application/octet-stream");

public sealed record ToolExecutionDecision(
    bool Allowed,
    string? DenialReason = null,
    bool HardGuardTriggered = false,
    ToolApprovalScope? GrantedScope = null,
    string? RollbackFastCdcCid = null);

public interface IToolExecutionGate
{
    ValueTask<ToolExecutionDecision> EvaluateAsync(
        ToolExecutionRequest request,
        Func<IReadOnlyList<string>, string, CancellationToken, ValueTask<(bool Approved, int SelectedOption)>>? promptAsync = null,
        CancellationToken ct = default);
}
