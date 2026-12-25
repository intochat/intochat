using IntoChat.Capabilities.Cas;
using IntoChat.Tools;

namespace IntoChat.Modules.AI.Agents.Tools;

public sealed class ToolExecutionGate : IToolExecutionGate
{
    private readonly TimeProvider _timeProvider;
    private readonly IFastCdcInformationStore? _fastCdcStore;

    public ToolExecutionGate(
        TimeProvider? timeProvider = null,
        IFastCdcInformationStore? fastCdcStore = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fastCdcStore = fastCdcStore;
    }

    public async ValueTask<ToolExecutionDecision> EvaluateAsync(
        ToolExecutionRequest request,
        Func<IReadOnlyList<string>, string, CancellationToken, ValueTask<(bool Approved, int SelectedOption)>>? promptAsync = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IsKillSwitchEngaged)
        {
            return new ToolExecutionDecision(
                Allowed: false,
                DenialReason: "Execution denied: owner Stop Ino kill-switch is engaged.");
        }

        var hardGuardReason = ToolApprovalGuards.EvaluateHardGuard(
            request.ToolName,
            request.Command,
            request.Path,
            request.WorkspaceRoot);

        var hardGuardTriggered = hardGuardReason is not null;
        ToolApprovalScope? grantedScope = null;

        if (!hardGuardTriggered)
        {
            if (ToolApproval.HasAlwaysAllow(request.ConversationKey, request.ToolName))
            {
                grantedScope = ToolApprovalScope.Always;
            }
            else if (ToolApproval.HasSessionTrust(request.ConversationKey, _timeProvider))
            {
                grantedScope = ToolApprovalScope.Session;
            }
        }

        if (grantedScope is null)
        {
            if (promptAsync is null)
            {
                return new ToolExecutionDecision(
                    Allowed: false,
                    DenialReason: hardGuardReason ?? $"Approval required for tool '{request.ToolName}'.",
                    HardGuardTriggered: hardGuardTriggered);
            }

            IReadOnlyList<string> options = hardGuardTriggered
                ? [ToolApproval.ThreeApprovalOptions[0]]
                : ToolApproval.ThreeApprovalOptions;

            var promptReason = hardGuardReason ?? $"Approve execution of '{request.ToolName}'?";
            var (approved, selectedOption) = await promptAsync(options, promptReason, ct).ConfigureAwait(false);
            if (!approved)
            {
                return new ToolExecutionDecision(
                    Allowed: false,
                    DenialReason: hardGuardReason ?? $"Tool '{request.ToolName}' was denied by the owner.",
                    HardGuardTriggered: hardGuardTriggered);
            }

            if (hardGuardTriggered)
            {
                grantedScope = ToolApprovalScope.Once;
            }
            else if (selectedOption == (int)ToolApprovalScope.Always)
            {
                ToolApproval.GrantAlwaysAllow(request.ConversationKey, request.ToolName);
                grantedScope = ToolApprovalScope.Always;
            }
            else if (selectedOption == (int)ToolApprovalScope.Session)
            {
                ToolApproval.GrantSessionTrust(request.ConversationKey, _timeProvider);
                grantedScope = ToolApprovalScope.Session;
            }
            else
            {
                grantedScope = ToolApprovalScope.Once;
            }
        }

        string? rollbackCid = null;
        if (request.IsWriteOperation && _fastCdcStore is not null && !request.PreWriteSnapshotPayload.IsEmpty)
        {
            var putResult = await _fastCdcStore
                .PutAsync(request.PreWriteSnapshotPayload, request.PreWriteContentType, ct)
                .ConfigureAwait(false);
            rollbackCid = putResult.Manifest.RootCid.Value;
        }

        return new ToolExecutionDecision(
            Allowed: true,
            DenialReason: null,
            HardGuardTriggered: hardGuardTriggered,
            GrantedScope: grantedScope,
            RollbackFastCdcCid: rollbackCid);
    }
}
