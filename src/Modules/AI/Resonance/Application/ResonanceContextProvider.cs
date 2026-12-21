using DigitalBrain;
using DigitalBrain.Access;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.Flutter.Conversations;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal sealed record ResonanceTurnContext(
    BrainId Brain,
    string ReplyId,
    string ConversationKey,
    string RecallQuery,
    Said? CurrentSaid = null,
    AgentDefinition? Seated = null,
    IServiceProvider? ScopedServices = null,
    EdgeAuthority? Edge = null,
    Caller? CapturedCaller = null,
    IResonanceField? ResonanceField = null,
    IDecisionGate? DecisionGate = null,
    IEntityPerception? EntityPerception = null,
    IDocumentationEntity? DocumentationEntity = null,
    bool IsSharedRoom = false,
    IReadOnlyList<string>? PreHashedAttachmentCasRefs = null);

public sealed record PendingSystemOneFastPath(
    string WinningRuleId,
    PlannedRuleCapabilityWire[] PlannedCalls,
    string? GroundedReplyText,
    string? SingleToolName);

internal sealed class ResonanceContextProvider : AIContextProvider
{
    private readonly ResonanceTurnContext? _turn;
    private readonly string? _staticInstructions;
    private readonly EntityPerceptionService _localPerception = new();
    private readonly PreflightMemoization _preflightMemoization = new();

    private List<AIFunction>? _routableTools;
    private List<AITool>? _activeTools;
    private List<AITool>? _additionalTools;
    private bool _requireApprovalForWrites;
    private string _resolvedQuery = string.Empty;
    private string _modality = "chat";
    private string _decisionGateMode = "Abstain";
    private string? _decisionGateDomain;
    private string? _activeVennHeadId;
    private string _selectedRoute = "none";
    private double _confidence;
    private double _gateLatencyMs;
    private string[] _wokenZettelIds = [];
    private List<string> _storedEntityIds = [];
    private string[] _activeSkillIds = [];
    private int _estimatedTokensOffloaded;
    private int _autoCompileVersion;
    private bool _triggeredRecompile;
    private float[]? _perceptionVector;
    private string? _perceptionRepresentation;
    private PendingSystemOneFastPath? _pendingFastPath;
    private bool _usedSystemOneFastPath;
    private List<(string ToolName, string ArgumentsJson, string ResultJson)>? _fastPathTraces;
    private string? _fastPathReplyText;

    public ResonanceContextProvider(string? resonantPlaybookInstructions)
        => _staticInstructions = string.IsNullOrWhiteSpace(resonantPlaybookInstructions) ? null : resonantPlaybookInstructions;

    public ResonanceContextProvider(ResonanceTurnContext turn)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _resolvedQuery = turn.RecallQuery?.Trim() ?? string.Empty;
    }

    public string? ResonantPlaybookInstructions { get; private set; }
    public GiTurnReceipt? CurrentReceipt { get; private set; }
    public PendingSystemOneFastPath? PendingFastPath => _pendingFastPath;
    public CapabilityInstallProposal? PendingCapabilityProposal { get; private set; }
    public string? FastPathModelId { get; private set; }
    public int PreflightExecutionCount => _preflightMemoization.ExecutionCount;
    internal ResonanceTurnContext? TurnContext => _turn;

    internal void InvalidatePreflight() => _preflightMemoization.Invalidate();

    public void AttachToolSurface(List<AIFunction> routableTools, List<AITool> activeTools, List<AITool>? additionalTools = null, bool requireApprovalForWrites = false)
    {
        _routableTools = routableTools;
        _activeTools = activeTools;
        _additionalTools = additionalTools;
        _requireApprovalForWrites = requireApprovalForWrites;
    }

    internal PendingSystemOneFastPath? ConsumePendingFastPath()
    {
        var pending = _pendingFastPath;
        _pendingFastPath = null;
        return pending;
    }

    internal void MarkSystemOneExecuted(string winningRuleId, List<(string ToolName, string ArgumentsJson, string ResultJson)> traces, string? replyText)
    {
        _usedSystemOneFastPath = true;
        _fastPathTraces = traces;
        _fastPathReplyText = replyText;
        FastPathModelId = $"gi-system1:{winningRuleId}";
        _activeVennHeadId ??= winningRuleId;
        if (string.IsNullOrWhiteSpace(_selectedRoute) || string.Equals(_selectedRoute, "none", StringComparison.Ordinal)) { _selectedRoute = winningRuleId; }
        if (string.Equals(_decisionGateMode, "Abstain", StringComparison.Ordinal)) { _decisionGateMode = "VennCompiled"; }
        _confidence = Math.Max(_confidence, 0.94);
        foreach (var t in traces.Where(static t => !string.IsNullOrWhiteSpace(t.ToolName)))
        {
            if (!_storedEntityIds.Contains(t.ToolName, StringComparer.Ordinal)) { _storedEntityIds.Add(t.ToolName); }
        }

        _estimatedTokensOffloaded = Math.Max(650, 450 + (traces.Count * 220) + ((replyText?.Length ?? 0) / 4));
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        if (_turn is null)
        {
            ResonantPlaybookInstructions = _staticInstructions;
            return new AIContext { Instructions = _staticInstructions };
        }

        var query = !string.IsNullOrWhiteSpace(_turn.RecallQuery)
            ? _turn.RecallQuery.Trim()
            : ResonanceContextReceiptHelper.ExtractUserQuery(context.AIContext?.Messages);
        var key = new PreflightMemoizationKey(_turn.ConversationKey, query);
        if (_preflightMemoization.TryGetMemoizedTurn(key, out var cached))
        {
            ApplyPreparedTurn(cached);
            return new AIContext { Instructions = ResonantPlaybookInstructions };
        }

        var modality = _turn.CurrentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat";
        using var callerScope = _turn.Edge is not null && _turn.CapturedCaller is not null ? _turn.Edge.Enter(_turn.CapturedCaller) : null;
        var prepared = await CognitiveTurnPreflight.PrepareWithMemoizationAsync(
            _preflightMemoization, _turn, _localPerception, query, modality, cancellationToken).ConfigureAwait(false);
        ApplyPreparedTurn(prepared);
        return new AIContext { Instructions = ResonantPlaybookInstructions };
    }

    protected override async ValueTask InvokedCoreAsync(InvokedContext context, CancellationToken cancellationToken = default)
    {
        var clock = _turn?.ScopedServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var turnId = _turn?.ReplyId ?? Guid.NewGuid().ToString("N");
        if (_turn is null || _turn.IsSharedRoom || string.IsNullOrWhiteSpace(_resolvedQuery))
        {
            CurrentReceipt = BuildReceipt(turnId, clock, false, 0, context.InvokeException is null ? "Neutral" : "Negative");
            await base.InvokedCoreAsync(context, cancellationToken).ConfigureAwait(false);
            return;
        }

        using var callerScope = _turn.Edge is not null && _turn.CapturedCaller is not null ? _turn.Edge.Enter(_turn.CapturedCaller) : null;
        var outcomeStatus = await RecordTurnTelemetryAsync(context, cancellationToken).ConfigureAwait(false);
        CurrentReceipt = BuildReceipt(turnId, clock, _usedSystemOneFastPath, _usedSystemOneFastPath ? _estimatedTokensOffloaded : 0, outcomeStatus);
        await base.InvokedCoreAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> RecordTurnTelemetryAsync(InvokedContext context, CancellationToken cancellationToken)
    {
        var toolTraces = _usedSystemOneFastPath && _fastPathTraces is not null ? _fastPathTraces : ResonanceContextReceiptHelper.ExtractToolTraces(context.ResponseMessages);
        foreach (var t in toolTraces.Where(static t => !string.IsNullOrWhiteSpace(t.ToolName)))
        {
            if (!_storedEntityIds.Contains(t.ToolName, StringComparer.Ordinal)) { _storedEntityIds.Add(t.ToolName); }
        }

        var fullReplyText = _usedSystemOneFastPath && _fastPathReplyText is not null ? _fastPathReplyText : ResonanceContextReceiptHelper.ExtractReplyText(context.ResponseMessages);
        if (context.InvokeException is not null)
        {
            var failure = await ResonanceContextTelemetryHelper.RecordFailureOutcomeAsync(_turn!, _resolvedQuery, _decisionGateDomain, _activeVennHeadId, _selectedRoute, _perceptionVector, _perceptionRepresentation, cancellationToken).ConfigureAwait(false);
            _triggeredRecompile = failure.TriggeredRecompile;
            _autoCompileVersion = Math.Max(_autoCompileVersion, failure.AutoCompileVersion);
            return "Negative";
        }

        if (!_usedSystemOneFastPath)
        {
            var ver = await ResonanceContextTelemetryHelper.RecordSuccessOutcomeAsync(_turn!, _resolvedQuery, fullReplyText, _modality, _decisionGateDomain, _activeVennHeadId, toolTraces, cancellationToken).ConfigureAwait(false);
            _autoCompileVersion = Math.Max(_autoCompileVersion, ver);
        }

        return "Pending";
    }

    private void ApplyPreparedTurn(PreparedCognitiveTurn prepared)
    {
        _resolvedQuery = prepared.Query;
        _modality = prepared.Modality;
        _decisionGateMode = prepared.DecisionGateMode;
        _decisionGateDomain = prepared.DecisionGateDomain;
        _activeVennHeadId = prepared.ActiveVennHeadId;
        _selectedRoute = prepared.SelectedRoute;
        _confidence = prepared.Confidence;
        _gateLatencyMs = prepared.GateLatencyMs;
        _autoCompileVersion = Math.Max(_autoCompileVersion, prepared.AutoCompileVersion);
        _wokenZettelIds = prepared.WokenZettelIds;
        _activeSkillIds = prepared.ActiveSkillIds;
        _storedEntityIds = [.. prepared.StoredEntityIds];
        _perceptionVector = prepared.PerceptionVector;
        _perceptionRepresentation = prepared.PerceptionRepresentation;
        _pendingFastPath = prepared.PendingFastPath;
        _estimatedTokensOffloaded = prepared.EstimatedTokensOffloaded;
        PendingCapabilityProposal = prepared.CapabilityProposal;
        ResonantPlaybookInstructions = prepared.ResonantPlaybookInstructions;

        if (prepared.PendingFastPath is null && prepared.PreferredTools.Length > 0)
        {
            ResonanceContextReceiptHelper.PromotePreferredTools(prepared.PreferredTools, _routableTools, _activeTools, _additionalTools, _requireApprovalForWrites);
        }
    }

    private GiTurnReceipt BuildReceipt(string turnId, TimeProvider clock, bool usedFastPath, int offloaded, string outcomeStatus)
        => new(turnId, clock.GetUtcNow(), usedFastPath, usedFastPath ? "system-1-fast-path" : "system-2-assisted",
            _decisionGateMode, _activeVennHeadId, _selectedRoute, _confidence, _gateLatencyMs,
            _wokenZettelIds.Length, _wokenZettelIds, [.. _storedEntityIds.Distinct(StringComparer.Ordinal)],
            offloaded, _activeSkillIds, outcomeStatus, _triggeredRecompile, _autoCompileVersion);
}
