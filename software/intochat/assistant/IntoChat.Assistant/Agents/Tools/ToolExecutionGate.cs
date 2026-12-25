using System.Collections.Concurrent;
using IntoChat.Access;
using IntoChat.Brains;
using IntoChat.Capabilities.Cas;
using IntoChat.Tools;

namespace IntoChat.AI.Agents.Tools;

public sealed class ToolExecutionGate : IToolExecutionGate
{
    private readonly TimeProvider _timeProvider;
    private readonly IFastCdcInformationStore? _fastCdcStore;
    private readonly INeuronProxies? _proxies;
    private readonly ICallerAmbient? _callers;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _localSessionTrust = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _localAlwaysAllowed = new(StringComparer.OrdinalIgnoreCase);

    public ToolExecutionGate(
        TimeProvider? timeProvider = null,
        IFastCdcInformationStore? fastCdcStore = null,
        INeuronProxies? proxies = null,
        ICallerAmbient? callers = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _fastCdcStore = fastCdcStore;
        _proxies = proxies;
        _callers = callers;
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
            var status = await GetApprovalStatusAsync(request.ConversationKey, request.ToolName).ConfigureAwait(false);
            if (status.HasAlwaysAllow)
            {
                grantedScope = ToolApprovalScope.Always;
            }
            else if (status.HasSessionTrust)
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
                await GrantAlwaysAllowAsync(request.ConversationKey, request.ToolName).ConfigureAwait(false);
                grantedScope = ToolApprovalScope.Always;
            }
            else if (selectedOption == (int)ToolApprovalScope.Session)
            {
                await GrantSessionTrustAsync(request.ConversationKey).ConfigureAwait(false);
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

    private async ValueTask<ToolApprovalStatus> GetApprovalStatusAsync(string conversationKey, string toolName)
    {
        if (string.IsNullOrWhiteSpace(conversationKey))
        {
            return new ToolApprovalStatus(false, false);
        }

        if (_proxies is not null)
        {
            var policy = ResolvePolicy(conversationKey);
            return await policy.GetStatusAsync(toolName).ConfigureAwait(false);
        }

        var key = conversationKey.Trim();
        var hasSession = _localSessionTrust.TryGetValue(key, out var expiresAt) && expiresAt > _timeProvider.GetUtcNow();
        var hasAlways = !string.IsNullOrWhiteSpace(toolName) &&
            _localAlwaysAllowed.ContainsKey($"{key}::{toolName.Trim()}");
        return new ToolApprovalStatus(hasSession, hasAlways, hasSession ? expiresAt : null);
    }

    private async ValueTask GrantSessionTrustAsync(string conversationKey)
    {
        if (string.IsNullOrWhiteSpace(conversationKey))
        {
            return;
        }

        if (_proxies is not null)
        {
            var policy = ResolvePolicy(conversationKey);
            await policy.GrantSessionTrustAsync(ToolApproval.SessionTrustTtl).ConfigureAwait(false);
            return;
        }

        _localSessionTrust[conversationKey.Trim()] = _timeProvider.GetUtcNow().Add(ToolApproval.SessionTrustTtl);
    }

    private async ValueTask GrantAlwaysAllowAsync(string conversationKey, string toolName)
    {
        if (string.IsNullOrWhiteSpace(conversationKey) || string.IsNullOrWhiteSpace(toolName))
        {
            return;
        }

        if (_proxies is not null)
        {
            var policy = ResolvePolicy(conversationKey);
            await policy.GrantAlwaysAllowAsync(toolName).ConfigureAwait(false);
            return;
        }

        _localAlwaysAllowed[$"{conversationKey.Trim()}::{toolName.Trim()}"] = 1;
    }

    private IToolApprovalPolicy ResolvePolicy(string conversationKey)
    {
        var key = IToolApprovalPolicy.Key(conversationKey);
        if (NeuronAddress.ScopeOf(key) is { } scope)
        {
            return _proxies!.Get<IToolApprovalPolicy>(new BrainId(scope), key);
        }

        var brain = _callers?.Current?.Brain is { IsEmpty: false } current ? current : new BrainId("local");
        return _proxies!.Get<IToolApprovalPolicy>(brain, key);
    }
}
