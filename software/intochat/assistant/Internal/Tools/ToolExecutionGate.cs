using IntoChat.Sdk.Storage.Cas;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Tools.Agents;
using IntoChat.Sdk.Tools.Agents.Tools;
using IntoChat.Software.Assistant.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Assistant.Internal.Tools;

internal sealed class ToolExecutionGate(
    Func<string, string, IToolApprovalPolicy> resolvePolicy,
    IFastCdcInformationStore? cas = null,
    IOptions<AssistantOptions>? assistantOptions = null) : IToolExecutionGate
{
    private static readonly string[] HardGuardPatterns = ["rm -rf", "format ", "del /s", "drop database", "git reset --hard"];

    public async ValueTask<ToolExecutionDecision> EvaluateAsync(
        ToolExecutionRequest request,
        Func<IReadOnlyList<string>, string, CancellationToken, ValueTask<(bool Approved, int SelectedOption)>>? promptAsync = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.IsKillSwitchEngaged)
        {
            return new ToolExecutionDecision(false, DenialReason: "Stop Ino kill-switch is engaged.");
        }

        var enterprisePolicy = assistantOptions?.Value.GetEffectiveEnterprisePolicy();
        if (enterprisePolicy is { IsActive: true }
            && !enterprisePolicy.IsCommandAllowed(request.ToolName, request.Command))
        {
            return new ToolExecutionDecision(false, DenialReason: $"Tool or command '{request.ToolName}' is blocked by EnterprisePolicy.");
        }

        var hardGuard = IsHardGuarded(request.Command);
        var policy = resolvePolicy(request.BrainId, request.ConversationKey);

        if (!hardGuard)
        {
            var status = await policy.GetStatusAsync(request.ToolName);
            if (status.HasAlwaysAllow)
            {
                var cid = await SnapshotIfWriteAsync(request, ct);
                return new ToolExecutionDecision(true, GrantedScope: ToolApprovalScope.Always, RollbackFastCdcCid: cid);
            }

            if (status.HasSessionTrust)
            {
                var cid = await SnapshotIfWriteAsync(request, ct);
                return new ToolExecutionDecision(true, GrantedScope: ToolApprovalScope.Session, RollbackFastCdcCid: cid);
            }
        }

        if (promptAsync is null)
        {
            return new ToolExecutionDecision(
                false,
                DenialReason: hardGuard ? "HardGuard requires explicit single-use confirmation." : "Approval required.",
                HardGuardTriggered: hardGuard);
        }

        string[] options = hardGuard
            ? ["Allow once"]
            : ["Allow once", "Allow for session", "Always allow"];

        var (approved, selectedOption) = await promptAsync(options, $"Approve tool '{request.ToolName}'?", ct);
        if (!approved)
        {
            return new ToolExecutionDecision(false, DenialReason: "User denied tool execution.", HardGuardTriggered: hardGuard);
        }

        var scope = hardGuard
            ? ToolApprovalScope.Once
            : selectedOption switch
            {
                1 => ToolApprovalScope.Session,
                2 => ToolApprovalScope.Always,
                _ => ToolApprovalScope.Once,
            };

        if (scope == ToolApprovalScope.Session)
        {
            await policy.GrantSessionTrustAsync(TimeSpan.FromMinutes(30));
        }
        else if (scope == ToolApprovalScope.Always)
        {
            await policy.GrantAlwaysAllowAsync(request.ToolName);
        }

        var rollbackCid = await SnapshotIfWriteAsync(request, ct);
        return new ToolExecutionDecision(true, HardGuardTriggered: hardGuard, GrantedScope: scope, RollbackFastCdcCid: rollbackCid);
    }

    private static bool IsHardGuarded(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return false;
        }

        foreach (var pattern in HardGuardPatterns)
        {
            if (command.Contains(pattern, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<string?> SnapshotIfWriteAsync(ToolExecutionRequest request, CancellationToken ct)
    {
        if (!request.IsWriteOperation || request.PreWriteSnapshotPayload.IsEmpty || cas is null)
        {
            return null;
        }

        var receipt = await cas.PutAsync(request.PreWriteSnapshotPayload, request.PreWriteContentType, ct: ct);
        return receipt.Manifest.RootCid.ToString();
    }
}
