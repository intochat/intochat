using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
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

internal sealed record PendingSystemOneFastPath(
    string WinningRuleId,
    PlannedRuleCapabilityWire[] PlannedCalls,
    string? GroundedReplyText,
    string? SingleToolName);

internal sealed class ResonanceContextProvider : AIContextProvider
{
    private readonly ResonanceTurnContext? _turn;
    private readonly string? _staticInstructions;
    private readonly EntityPerceptionService _localPerception = new();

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
    public string? FastPathModelId { get; private set; }
    internal ResonanceTurnContext? TurnContext => _turn;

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
        foreach (var t in traces.Where(static t => !string.IsNullOrWhiteSpace(t.ToolName))) { if (!_storedEntityIds.Contains(t.ToolName, StringComparer.Ordinal)) { _storedEntityIds.Add(t.ToolName); } }
        _estimatedTokensOffloaded = Math.Max(650, 450 + (traces.Count * 220) + ((replyText?.Length ?? 0) / 4));
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        if (_turn is null) { ResonantPlaybookInstructions = _staticInstructions; return new AIContext { Instructions = _staticInstructions }; }
        var query = !string.IsNullOrWhiteSpace(_turn.RecallQuery) ? _turn.RecallQuery.Trim() : ResonanceContextReceiptHelper.ExtractUserQuery(context.AIContext?.Messages);
        _resolvedQuery = query;
        _modality = _turn.CurrentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat";
        if (_turn.IsSharedRoom || string.IsNullOrWhiteSpace(query)) { _selectedRoute = _turn.IsSharedRoom ? "shared-room-confined" : "none"; ResonantPlaybookInstructions = null; return new AIContext(); }

        using var callerScope = _turn.Edge is not null && _turn.CapturedCaller is not null ? _turn.Edge.Enter(_turn.CapturedCaller) : null;
        var gateSw = Stopwatch.StartNew();
        var clock = _turn.ScopedServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var extraSeeds = await GiPreflightService.ResolveAttachmentCasSeedsAsync(_turn.Brain, _turn.CurrentSaid, _turn.PreHashedAttachmentCasRefs, _turn.ScopedServices?.GetService<FileAttachmentStore>(), _turn.ScopedServices?.GetService<IBrainCasStore>(), cancellationToken).ConfigureAwait(false);

        var isImageTurn = _turn.CurrentSaid?.Attachments is { Length: > 0 } atts && atts.Any(static a => a.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
        var hasEngIntent = !isImageTurn && GiPreflightService.HasEngineeringIntent(query);
        var perception = await ResonanceContextTelemetryHelper.InspectPerceptionAsync(_turn, _localPerception, query, isImageTurn, hasEngIntent, cancellationToken).ConfigureAwait(false);
        _perceptionVector = perception.Vector;
        _perceptionRepresentation = perception.Representation;

        var venn = await ResonanceContextTelemetryHelper.EvaluateVennGateAsync(_turn, query, perception, hasEngIntent, cancellationToken).ConfigureAwait(false);
        _autoCompileVersion = Math.Max(_autoCompileVersion, venn.MaxCompiledVersion);
        if (venn.ChosenAction is not null)
        {
            _decisionGateDomain = venn.Domain;
            _decisionGateMode = venn.Mode!;
            _selectedRoute = venn.ChosenAction;
            _confidence = venn.Confidence;
            _activeVennHeadId = venn.ActiveHeadId;
        }

        var systemOne = await ResonanceContextTelemetryHelper.EvaluateSystemOneAsync(_turn, query, _modality, extraSeeds, clock, cancellationToken).ConfigureAwait(false);
        gateSw.Stop();

        _gateLatencyMs = gateSw.Elapsed.TotalMilliseconds;
        _pendingFastPath = systemOne.PendingFastPath;
        var storedEntities = ApplyStageOneOutputs(extraSeeds, venn.MatchedSkills, systemOne);
        if (_pendingFastPath is not null)
        {
            _storedEntityIds = [.. storedEntities.Distinct(StringComparer.Ordinal)];
            _estimatedTokensOffloaded = Math.Max(650, 450 + (_pendingFastPath.PlannedCalls.Length * 220));
            ResonantPlaybookInstructions = null;
            return new AIContext();
        }

        return await BuildSystemTwoContextAsync(query, hasEngIntent, hasEngIntent ? (perception.DetectedSdks ?? []) : [], hasEngIntent ? perception.EstimatedFileFanOut : 0, systemOne, storedEntities, cancellationToken).ConfigureAwait(false);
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
        var toolTraces = _usedSystemOneFastPath && _fastPathTraces is not null ? _fastPathTraces : ResonanceContextReceiptHelper.ExtractToolTraces(context.ResponseMessages);
        foreach (var t in toolTraces.Where(static t => !string.IsNullOrWhiteSpace(t.ToolName))) { if (!_storedEntityIds.Contains(t.ToolName, StringComparer.Ordinal)) { _storedEntityIds.Add(t.ToolName); } }

        var fullReplyText = _usedSystemOneFastPath && _fastPathReplyText is not null ? _fastPathReplyText : ResonanceContextReceiptHelper.ExtractReplyText(context.ResponseMessages);
        string outcomeStatus;
        if (context.InvokeException is not null)
        {
            var failure = await ResonanceContextTelemetryHelper.RecordFailureOutcomeAsync(_turn, _resolvedQuery, _decisionGateDomain, _activeVennHeadId, _selectedRoute, _perceptionVector, _perceptionRepresentation, cancellationToken).ConfigureAwait(false);
            _triggeredRecompile = failure.TriggeredRecompile;
            _autoCompileVersion = Math.Max(_autoCompileVersion, failure.AutoCompileVersion);
            outcomeStatus = "Negative";
        }
        else
        {
            if (!_usedSystemOneFastPath)
            {
                var ver = await ResonanceContextTelemetryHelper.RecordSuccessOutcomeAsync(_turn, _resolvedQuery, fullReplyText, _modality, _decisionGateDomain, _activeVennHeadId, toolTraces, cancellationToken).ConfigureAwait(false);
                _autoCompileVersion = Math.Max(_autoCompileVersion, ver);
            }

            outcomeStatus = "Pending";
        }

        CurrentReceipt = BuildReceipt(turnId, clock, _usedSystemOneFastPath, _usedSystemOneFastPath ? _estimatedTokensOffloaded : 0, outcomeStatus);
        await base.InvokedCoreAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private List<string> ApplyStageOneOutputs(List<(string NodeId, float Activation)> extraSeeds, HashSet<string> matchedSkills, SystemOneStageResult systemOne)
    {
        var stored = new List<string>();
        foreach (var seed in extraSeeds) { stored.Add(seed.NodeId); }
        _wokenZettelIds = [.. systemOne.WokenZettels.Distinct(StringComparer.Ordinal)];
        foreach (var z in _wokenZettelIds) { if (z.StartsWith("skill:", StringComparison.OrdinalIgnoreCase) && z["skill:".Length..].Trim() is { Length: > 0 } id) { matchedSkills.Add(id); } }
        _activeSkillIds = [.. matchedSkills];
        foreach (var pref in systemOne.PreferredTools.Where(static p => !string.IsNullOrWhiteSpace(p))) { stored.Add($"tool:{pref}"); }
        if (string.Equals(_selectedRoute, "none", StringComparison.Ordinal) && systemOne.PreferredTools.Length > 0) { _selectedRoute = systemOne.PreferredTools[0]; }
        return stored;
    }

    private async Task<AIContext> BuildSystemTwoContextAsync(
        string query, bool hasEngIntent, string[] sdks, int fanOut, SystemOneStageResult systemOne, List<string> storedEntities, CancellationToken ct)
    {
        var docEntity = ResonanceContextTelemetryHelper.ResolveDocumentationEntity(_turn);
        var grounding = await GiPreflightService.RunSystemTwoGroundingAsync(_turn!.Brain, query, hasEngIntent, sdks, _activeVennHeadId, _selectedRoute, docEntity, systemOne.Wave, _turn.ScopedServices?.GetService<IBrainVectorStore>(), ct).ConfigureAwait(false);
        storedEntities.AddRange(grounding.StoredDocEntities);
        _storedEntityIds = [.. storedEntities.Distinct(StringComparer.Ordinal)];
        _estimatedTokensOffloaded = 0;

        ResonanceContextReceiptHelper.PromotePreferredTools(systemOne.PreferredTools, _routableTools, _activeTools, _additionalTools, _requireApprovalForWrites);
        var preflightLines = BuildPreflightLines(hasEngIntent, sdks, fanOut, grounding.OfficialDocsLine);
        var combined = GiPreflightService.AppendBlock(systemOne.ResonantBlock, grounding.RefPreviewsBlock);
        if (preflightLines.Count > 0) { combined = GiPreflightService.AppendBlock(combined, string.Join('\n', preflightLines)); }
        ResonantPlaybookInstructions = combined;
        return new AIContext { Instructions = string.IsNullOrWhiteSpace(combined) ? null : combined };
    }

    private List<string> BuildPreflightLines(bool hasEngIntent, string[] sdks, int fanOut, string? officialDocsLine)
    {
        var lines = new List<string>(2);
        if (hasEngIntent && (sdks.Length > 0 || fanOut > 2))
        {
            var planAction = !string.IsNullOrWhiteSpace(_selectedRoute) && string.Equals(_decisionGateDomain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase)
                ? _selectedRoute : (fanOut <= 2 ? "instant-edit" : "architect-plan-required");
            if (string.Equals(_decisionGateMode, "Abstain", StringComparison.Ordinal)) { _decisionGateMode = "HeuristicFallback"; _selectedRoute = planAction; _decisionGateDomain ??= "swe.architecture-gate"; _confidence = 0.72; }
            lines.Add($"[ArchitecturePlanGate: action={planAction}, fanOut={fanOut}, sdks={string.Join(",", sdks)}]");
        }
        if (!string.IsNullOrWhiteSpace(officialDocsLine)) { lines.Add(officialDocsLine); }
        return lines;
    }

    private GiTurnReceipt BuildReceipt(string turnId, TimeProvider clock, bool usedFastPath, int offloaded, string outcomeStatus) => new(turnId, clock.GetUtcNow(), usedFastPath, usedFastPath ? "system-1-fast-path" : "system-2-assisted", _decisionGateMode, _activeVennHeadId, _selectedRoute, _confidence, _gateLatencyMs, _wokenZettelIds.Length, _wokenZettelIds, [.. _storedEntityIds.Distinct(StringComparer.Ordinal)], offloaded, _activeSkillIds, outcomeStatus, _triggeredRecompile, _autoCompileVersion);
}
