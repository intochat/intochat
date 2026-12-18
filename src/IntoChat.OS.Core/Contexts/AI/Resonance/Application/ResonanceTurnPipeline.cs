using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Agents;
using IntoChat.OS.Modules.AI.Agents.Tools;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Entities;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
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
    IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire[] PlannedCalls,
    string? GroundedReplyText,
    string? SingleToolName);

/// <summary>
/// Official <see cref="Microsoft.Agents.AI.AIContextProvider"/> implementing the 4-stage single-pass GI pipeline:
/// <list type="bullet">
///   <item>Stage 0: Confinement + zero-double-read CAS attachment seeding.</item>
///   <item>Stage 1: &lt;1ms System-1 reflex &amp; Venn Gate with early exit on System-1 hit (0 LLM tokens).</item>
///   <item>Stage 2: Parallel System-2 grounding preflight (official docs + woken ref previews, miss only).</item>
///   <item>Stage 3: Signal-only <see cref="AIContext"/> (no telemetry headers in prompts; full receipt in <see cref="GiTurnReceipt"/>).</item>
/// </list>
/// </summary>
internal sealed partial class ResonanceContextProvider : AIContextProvider
{
    private static readonly Regex ZettelBracketRegex = ZettelBracketPattern();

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
    private string? _fastPathModelId;

    private sealed record SystemOneStageResult(
        PendingSystemOneFastPath? PendingFastPath,
        string? ResonantBlock,
        string[] PreferredTools,
        List<string> WokenZettels,
        ResonanceWaveResult? Wave);

    public ResonanceContextProvider(string? resonantPlaybookInstructions)
    {
        _staticInstructions = string.IsNullOrWhiteSpace(resonantPlaybookInstructions) ? null : resonantPlaybookInstructions;
    }

    public ResonanceContextProvider(ResonanceTurnContext turn)
    {
        _turn = turn ?? throw new ArgumentNullException(nameof(turn));
        _resolvedQuery = turn.RecallQuery?.Trim() ?? string.Empty;
    }

    public string? ResonantPlaybookInstructions { get; private set; }
    public GiTurnReceipt? CurrentReceipt { get; private set; }
    public PendingSystemOneFastPath? PendingFastPath => _pendingFastPath;
    public string? FastPathModelId => _fastPathModelId;
    internal ResonanceTurnContext? TurnContext => _turn;

    public void AttachToolSurface(
        List<AIFunction> routableTools,
        List<AITool> activeTools,
        List<AITool>? additionalTools = null,
        bool requireApprovalForWrites = false)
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

    internal void MarkSystemOneExecuted(
        string winningRuleId,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> traces,
        string? replyText)
    {
        _usedSystemOneFastPath = true;
        _fastPathTraces = traces;
        _fastPathReplyText = replyText;
        _fastPathModelId = $"gi-system1:{winningRuleId}";
        _activeVennHeadId ??= winningRuleId;
        if (string.IsNullOrWhiteSpace(_selectedRoute) || string.Equals(_selectedRoute, "none", StringComparison.Ordinal))
        {
            _selectedRoute = winningRuleId;
        }
        if (string.Equals(_decisionGateMode, "Abstain", StringComparison.Ordinal))
        {
            _decisionGateMode = "VennCompiled";
        }
        _confidence = Math.Max(_confidence, 0.94);

        foreach (var trace in traces)
        {
            if (!string.IsNullOrWhiteSpace(trace.ToolName) && !_storedEntityIds.Contains(trace.ToolName, StringComparer.Ordinal))
            {
                _storedEntityIds.Add(trace.ToolName);
            }
        }

        var offloaded = 450 + (traces.Count * 220) + ((replyText?.Length ?? 0) / 4);
        _estimatedTokensOffloaded = Math.Max(650, offloaded);
    }

    protected override async ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
    {
        if (_turn is null)
        {
            ResonantPlaybookInstructions = _staticInstructions;
            return new AIContext { Instructions = _staticInstructions };
        }

        // Stage 0: Confinement + zero-double-read CAS attachment seeding
        var query = !string.IsNullOrWhiteSpace(_turn.RecallQuery)
            ? _turn.RecallQuery.Trim()
            : ExtractUserQueryFromContext(context);
        _resolvedQuery = query;
        _modality = _turn.CurrentSaid?.Attachments is { Length: > 0 } ? "multimodal" : "chat";

        if (_turn.IsSharedRoom || string.IsNullOrWhiteSpace(query))
        {
            _selectedRoute = _turn.IsSharedRoom ? "shared-room-confined" : "none";
            ResonantPlaybookInstructions = null;
            return new AIContext();
        }

        using var callerScope = _turn.Edge is not null && _turn.CapturedCaller is not null
            ? _turn.Edge.Enter(_turn.CapturedCaller)
            : null;

        var gateSw = Stopwatch.StartNew();
        var clock = _turn.ScopedServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var storedEntities = new List<string>();

        var extraAttachmentSeeds = await GiPreflightService.ResolveAttachmentCasSeedsAsync(
            _turn.Brain,
            _turn.CurrentSaid,
            _turn.PreHashedAttachmentCasRefs,
            _turn.ScopedServices?.GetService<FileAttachmentStore>(),
            _turn.ScopedServices?.GetService<IBrainCasStore>(),
            cancellationToken);
        foreach (var seed in extraAttachmentSeeds)
        {
            storedEntities.Add(seed.NodeId);
        }

        // Stage 1: < 1 ms System-1 reflex & Venn Gate
        var isImageTurn = _turn.CurrentSaid?.Attachments is { Length: > 0 } atts
            && atts.Any(static a => a.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
        var hasEngineeringIntent = !isImageTurn && GiPreflightService.HasEngineeringIntent(query);
        var perception = await InspectPerceptionAsync(query, isImageTurn, hasEngineeringIntent, cancellationToken);
        _perceptionVector = perception.Vector;
        _perceptionRepresentation = perception.Representation;
        var sdks = hasEngineeringIntent ? (perception.DetectedSdks ?? []) : [];
        var fanOut = hasEngineeringIntent ? perception.EstimatedFileFanOut : 0;

        var matchedSkills = await EvaluateVennGateAsync(query, perception, hasEngineeringIntent, cancellationToken);
        var systemOne = await EvaluateSystemOneAsync(query, extraAttachmentSeeds, clock, cancellationToken);

        gateSw.Stop();
        _gateLatencyMs = gateSw.Elapsed.TotalMilliseconds;
        _pendingFastPath = systemOne.PendingFastPath;
        _wokenZettelIds = [.. systemOne.WokenZettels.Distinct(StringComparer.Ordinal)];
        foreach (var z in _wokenZettelIds)
        {
            if (z.StartsWith("skill:", StringComparison.OrdinalIgnoreCase))
            {
                var skillId = z["skill:".Length..].Trim();
                if (!string.IsNullOrWhiteSpace(skillId))
                {
                    matchedSkills.Add(skillId);
                }
            }
        }
        _activeSkillIds = [.. matchedSkills];

        foreach (var prefTool in systemOne.PreferredTools)
        {
            if (!string.IsNullOrWhiteSpace(prefTool))
            {
                storedEntities.Add($"tool:{prefTool}");
            }
        }

        if (string.Equals(_selectedRoute, "none", StringComparison.Ordinal) && systemOne.PreferredTools.Length > 0)
        {
            _selectedRoute = systemOne.PreferredTools[0];
        }

        // Stage 1 Early Exit: System-1 hit skips Stage 2 (docs + ref hydration) & Stage 3 (prompt assembly)
        if (_pendingFastPath is not null)
        {
            _storedEntityIds = [.. storedEntities.Distinct(StringComparer.Ordinal)];
            _estimatedTokensOffloaded = Math.Max(650, 450 + (_pendingFastPath.PlannedCalls.Length * 220));
            ResonantPlaybookInstructions = null;
            return new AIContext();
        }

        // Stage 2: Bounded System-2 grounding preflight (parallel docs + ref previews, miss only)
        var grounding = await GiPreflightService.RunSystemTwoGroundingAsync(
            _turn.Brain,
            query,
            hasEngineeringIntent,
            sdks,
            _activeVennHeadId,
            _selectedRoute,
            ResolveDocumentationEntity(),
            systemOne.Wave,
            _turn.ScopedServices?.GetService<IBrainVectorStore>(),
            cancellationToken);

        storedEntities.AddRange(grounding.StoredDocEntities);
        _storedEntityIds = [.. storedEntities.Distinct(StringComparer.Ordinal)];
        _estimatedTokensOffloaded = 0;

        PromotePreferredToolsToActiveSurface(systemOne.PreferredTools);

        // Stage 3: Signal-only AIContext (strip [GI Meter] and [Venn Decision Gate] from LLM prompt)
        var preflightLines = new List<string>(2);
        if (hasEngineeringIntent && (sdks.Length > 0 || fanOut > 2))
        {
            var planAction = !string.IsNullOrWhiteSpace(_selectedRoute)
                && string.Equals(_decisionGateDomain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase)
                ? _selectedRoute
                : (fanOut <= 2 ? "instant-edit" : "architect-plan-required");

            if (string.Equals(_decisionGateMode, "Abstain", StringComparison.Ordinal))
            {
                _decisionGateMode = "HeuristicFallback";
                _selectedRoute = planAction;
                _decisionGateDomain ??= "swe.architecture-gate";
                _confidence = 0.72;
            }

            preflightLines.Add($"[ArchitecturePlanGate: action={planAction}, fanOut={fanOut}, sdks={string.Join(",", sdks)}]");
        }

        if (!string.IsNullOrWhiteSpace(grounding.OfficialDocsLine))
        {
            preflightLines.Add(grounding.OfficialDocsLine);
        }

        var combinedInstructions = GiPreflightService.AppendBlock(systemOne.ResonantBlock, grounding.RefPreviewsBlock);
        if (preflightLines.Count > 0)
        {
            combinedInstructions = GiPreflightService.AppendBlock(combinedInstructions, string.Join('\n', preflightLines));
        }

        ResonantPlaybookInstructions = combinedInstructions;
        return new AIContext
        {
            Instructions = string.IsNullOrWhiteSpace(combinedInstructions) ? null : combinedInstructions,
        };
    }

    private async Task<HashSet<string>> EvaluateVennGateAsync(
        string query,
        EntityPerceptionVector perception,
        bool hasEngineeringIntent,
        CancellationToken cancellationToken)
    {
        var matchedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var gate = ResolveDecisionGate();
        if (gate is null)
        {
            return matchedSkills;
        }

        try
        {
            var batch = await gate.EvaluateBatchAsync(
                contextText: query,
                featureVector: perception.Vector,
                vectorRepresentation: perception.Representation,
                includeEngineeringDomains: hasEngineeringIntent,
                allowEscalation: false,
                ct: cancellationToken);

            _autoCompileVersion = Math.Max(_autoCompileVersion, batch.MaxCompiledVersion);
            foreach (var match in batch.Matches)
            {
                if (!string.IsNullOrWhiteSpace(match.Head.OwnerSkillId))
                {
                    matchedSkills.Add(match.Head.OwnerSkillId!);
                }
                else if (match.Head.Domain.Contains('/', StringComparison.Ordinal))
                {
                    matchedSkills.Add(match.Head.Domain);
                }
            }

            if (batch.BestMatch is { Head: var bestHead, Result: var bestResult }
                && !bestResult.Abstained
                && !string.IsNullOrWhiteSpace(bestResult.ChosenAction))
            {
                _decisionGateDomain = bestHead.Domain;
                _decisionGateMode = MapGateSource(bestResult.Source);
                _selectedRoute = bestResult.ChosenAction!;
                _confidence = bestResult.Confidence;
                _activeVennHeadId = !string.IsNullOrWhiteSpace(bestHead.OwnerSkillId)
                    ? bestHead.OwnerSkillId
                    : bestHead.HeadId;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"DecisionGate EvaluateBatchAsync skipped: {ex.Message}");
        }

        return matchedSkills;
    }

    private async Task<SystemOneStageResult> EvaluateSystemOneAsync(
        string query,
        List<(string NodeId, float Activation)> extraAttachmentSeeds,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        var wokenZettels = new List<string>();
        using var prepareCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        prepareCts.CancelAfter(ResonanceTurnPipeline.PrepareTurnBudget);

        try
        {
            if (_turn!.ResonanceField is { } resonanceField)
            {
                var pack = await resonanceField.PrepareTurn(
                    query,
                    _turn.ConversationKey,
                    _modality,
                    extraAttachmentSeeds.Count > 0 ? [.. extraAttachmentSeeds.Select(static s => s.NodeId)] : null,
                    prepareCts.Token);

                var preferredTools = pack.PreferredTools ?? [];
                if (pack.HitSystemOne)
                {
                    var plannedWire = (pack.PlannedCalls ?? [])
                        .Select(static c => new IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire(c.ToolName, c.ArgumentsJson))
                        .ToArray();
                    return BuildFastPathStageResult(pack.WinningRuleId, plannedWire, pack.GroundedReplyText, preferredTools, wokenZettels);
                }

                wokenZettels.AddRange(ExtractWokenZettelIds(pack.ExpertiseInstructionsBlock));
                return new SystemOneStageResult(null, pack.ExpertiseInstructionsBlock, preferredTools, wokenZettels, Wave: null);
            }

            if (_turn.ScopedServices?.GetService<BrainResonanceCoordinator>()?.HostFor(_turn.Brain) is { } mind)
            {
                var ctxRay = new ContextKnot($"ctx:{_turn.ReplyId}", clock.GetUtcNow().ToUnixTimeMilliseconds(), _modality, _turn.ConversationKey);
                var resolved = await ResonanceTurnPipeline.ResolveSystemOneAsync(
                    mind,
                    _turn.Brain,
                    query,
                    ctxRay,
                    extraAttachmentSeeds,
                    _turn.ScopedServices?.GetService<IMemoryEmbedder>(),
                    vectorStore: null,
                    prepareCts.Token,
                    hydrateRefPreviews: false);

                var decision = resolved.Decision;
                foreach (var knot in decision.Wave.ActiveKnots)
                {
                    if ((knot.KnotId.StartsWith("zettel:", StringComparison.Ordinal) || knot.KnotId.StartsWith("skill:", StringComparison.Ordinal))
                        && !wokenZettels.Contains(knot.KnotId, StringComparer.Ordinal))
                    {
                        wokenZettels.Add(knot.KnotId);
                    }
                }

                if (decision.HitFastPath)
                {
                    return BuildFastPathStageResult(
                        decision.WinningRuleId,
                        decision.PlannedCalls.ToArray(),
                        decision.GroundedReplyText,
                        resolved.PreferredTools,
                        wokenZettels);
                }

                wokenZettels.AddRange(ExtractWokenZettelIds(resolved.InstructionsBlock));
                return new SystemOneStageResult(null, resolved.InstructionsBlock, resolved.PreferredTools, wokenZettels, decision.Wave);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            Trace.TraceWarning($"System-1 evaluation degraded to System-2: {ex.Message}");
        }

        return new SystemOneStageResult(null, null, [], wokenZettels, Wave: null);
    }

    private static SystemOneStageResult BuildFastPathStageResult(
        string? winningRuleId,
        IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire[] plannedWire,
        string? groundedReplyText,
        string[] preferredTools,
        List<string> wokenZettels)
    {
        var singleTool = plannedWire.Length == 1 ? plannedWire[0].ToolOrContractName : null;
        var winningRule = winningRuleId ?? "system1-rule";
        if (!string.IsNullOrWhiteSpace(winningRuleId) && !wokenZettels.Contains(winningRuleId, StringComparer.Ordinal))
        {
            wokenZettels.Add(winningRuleId);
        }

        var pending = new PendingSystemOneFastPath(winningRule, plannedWire, groundedReplyText, singleTool);
        return new SystemOneStageResult(pending, null, preferredTools, wokenZettels, Wave: null);
    }

    protected override async ValueTask InvokedCoreAsync(InvokedContext context, CancellationToken cancellationToken = default)
    {
        var clock = _turn?.ScopedServices?.GetService<TimeProvider>() ?? TimeProvider.System;
        var turnId = _turn?.ReplyId ?? Guid.NewGuid().ToString("N");

        if (_turn is null || _turn.IsSharedRoom || string.IsNullOrWhiteSpace(_resolvedQuery))
        {
            CurrentReceipt = new GiTurnReceipt(
                TurnId: turnId,
                TimestampUtc: clock.GetUtcNow(),
                UsedSystemOneFastPath: false,
                ExecutionPath: "system-2-assisted",
                DecisionGateMode: _decisionGateMode,
                ActiveVennHeadId: _activeVennHeadId,
                SelectedRoute: _selectedRoute,
                Confidence: _confidence,
                GateLatencyMs: _gateLatencyMs,
                WokenZettelCount: _wokenZettelIds.Length,
                WokenZettelIds: _wokenZettelIds,
                StoredEntityIds: [.. _storedEntityIds],
                EstimatedTokensOffloaded: 0,
                ActiveSkillIds: _activeSkillIds,
                OutcomeStatus: context.InvokeException is null ? "Neutral" : "Negative",
                TriggeredRecompile: false,
                AutoCompileVersion: _autoCompileVersion);
            await base.InvokedCoreAsync(context, cancellationToken);
            return;
        }

        using var callerScope = _turn.Edge is not null && _turn.CapturedCaller is not null
            ? _turn.Edge.Enter(_turn.CapturedCaller)
            : null;

        var toolTraces = _usedSystemOneFastPath && _fastPathTraces is not null
            ? _fastPathTraces
            : ExtractToolTracesFromMessages(context.ResponseMessages);

        foreach (var t in toolTraces)
        {
            if (!string.IsNullOrWhiteSpace(t.ToolName) && !_storedEntityIds.Contains(t.ToolName, StringComparer.Ordinal))
            {
                _storedEntityIds.Add(t.ToolName);
            }
        }

        var fullReplyText = _usedSystemOneFastPath && _fastPathReplyText is not null
            ? _fastPathReplyText
            : ExtractReplyText(context.ResponseMessages);

        var outcomeStatus = "Pending";
        if (context.InvokeException is not null)
        {
            outcomeStatus = "Negative";
            var gate = ResolveDecisionGate();
            var feedbackDomain = ResolveFeedbackDomain(_decisionGateDomain, _activeVennHeadId);
            if (gate is not null
                && !string.IsNullOrWhiteSpace(feedbackDomain)
                && !string.IsNullOrWhiteSpace(_selectedRoute)
                && !string.Equals(_selectedRoute, "none", StringComparison.Ordinal))
            {
                try
                {
                    var outcomeRes = await gate.RecordOutcomeWithReceiptAsync(
                        new DecisionOutcome(
                            feedbackDomain,
                            _resolvedQuery,
                            _selectedRoute,
                            -1.0,
                            _perceptionVector,
                            _perceptionRepresentation),
                        cancellationToken);
                    _triggeredRecompile = outcomeRes.TriggeredRecompile;
                    _autoCompileVersion = Math.Max(_autoCompileVersion, outcomeRes.AutoCompileVersion);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Trace.TraceInformation($"DecisionGate failure outcome skipped: {ex.Message}");
                }
            }
        }
        else if (!_usedSystemOneFastPath)
        {
            try
            {
                await RecordSystemTwoEpisodeAsync(fullReplyText, toolTraces, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Trace.TraceInformation($"Graph B episode recording skipped: {ex.Message}");
            }

            var gate = ResolveDecisionGate();
            if (gate is not null)
            {
                try
                {
                    var heads = await gate.ReadHeadsAsync(cancellationToken);
                    _autoCompileVersion = Math.Max(
                        _autoCompileVersion,
                        DeriveAutoCompileVersion(_decisionGateDomain, _activeVennHeadId, heads));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Trace.TraceInformation($"DecisionGate post-turn telemetry read skipped: {ex.Message}");
                }
            }
        }

        CurrentReceipt = new GiTurnReceipt(
            TurnId: turnId,
            TimestampUtc: clock.GetUtcNow(),
            UsedSystemOneFastPath: _usedSystemOneFastPath,
            ExecutionPath: _usedSystemOneFastPath ? "system-1-fast-path" : "system-2-assisted",
            DecisionGateMode: _decisionGateMode,
            ActiveVennHeadId: _activeVennHeadId,
            SelectedRoute: _selectedRoute,
            Confidence: _confidence,
            GateLatencyMs: _gateLatencyMs,
            WokenZettelCount: _wokenZettelIds.Length,
            WokenZettelIds: _wokenZettelIds,
            StoredEntityIds: [.. _storedEntityIds.Distinct(StringComparer.Ordinal)],
            EstimatedTokensOffloaded: _usedSystemOneFastPath ? _estimatedTokensOffloaded : 0,
            ActiveSkillIds: _activeSkillIds,
            OutcomeStatus: outcomeStatus,
            TriggeredRecompile: _triggeredRecompile,
            AutoCompileVersion: _autoCompileVersion);

        await base.InvokedCoreAsync(context, cancellationToken);
    }

    private async Task RecordSystemTwoEpisodeAsync(
        string fullReplyText,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> toolTraces,
        CancellationToken ct)
    {
        if (_turn is null || string.IsNullOrWhiteSpace(_resolvedQuery))
        {
            return;
        }

        if (_turn.ResonanceField is not null)
        {
            var calls = toolTraces
                .Select(static t => new ResonanceEpisodeToolCall(t.ToolName, t.ArgumentsJson, t.ResultJson))
                .ToArray();
            await _turn.ResonanceField.RecordEpisode(
                _turn.ReplyId,
                _resolvedQuery,
                fullReplyText,
                calls,
                _modality,
                _turn.ConversationKey,
                ct);
            return;
        }

        var coordinator = _turn.ScopedServices?.GetService<BrainResonanceCoordinator>();
        if (coordinator?.HostFor(_turn.Brain) is not { } mind)
        {
            return;
        }

        var memoryEmbedder = _turn.ScopedServices?.GetService<IMemoryEmbedder>();
        var epVec = memoryEmbedder is not null
            ? await memoryEmbedder.EmbedAsync(_resolvedQuery, ct)
            : HybridMemoryEmbedder.LocalDeterministicEmbed(_resolvedQuery);

        await mind.RecordSystemTwoEpisodeAsync(
            _turn.Brain,
            _turn.ReplyId,
            _resolvedQuery,
            fullReplyText,
            toolTraces,
            epVec,
            modality: _modality,
            environmentAnchor: _turn.ConversationKey,
            ct: ct);
    }

    private async Task<EntityPerceptionVector> InspectPerceptionAsync(string query, bool isImageTurn, bool hasEngineeringIntent, CancellationToken ct)
    {
        if (!isImageTurn && !hasEngineeringIntent)
        {
            return new EntityPerceptionVector(
                "aligned-384",
                HybridMemoryEmbedder.LocalDeterministicEmbed(query),
                0.0,
                true,
                [],
                0);
        }

        var workspacePath = isImageTurn ? string.Empty : await ResolveOpenWorkspaceRepositoryAsync(ct);
        var grain = _turn?.EntityPerception ?? ResolveOptionalGrain<IEntityPerception>("ai.perception", IEntityPerception.DefaultKey);
        if (grain is not null)
        {
            try
            {
                return isImageTurn
                    ? await grain.InspectImageAsync(query, ct)
                    : await grain.InspectCodeTaskAsync(workspacePath, query, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Trace.TraceInformation($"IEntityPerception grain skipped: {ex.Message}");
            }
        }

        return isImageTurn
            ? await _localPerception.InspectImageAsync(query, ct)
            : await _localPerception.InspectCodeTaskAsync(workspacePath, query, ct);
    }

    private async Task<string> ResolveOpenWorkspaceRepositoryAsync(CancellationToken ct)
    {
        var codebaseView = ResolveOptionalGrain<IntoChat.OS.Modules.Apps.Session.ICodebaseSessionView>(
            "codebase.view",
            IntoChat.OS.Modules.Apps.Session.ICodebaseSessionView.DefaultKey);
        if (codebaseView is null)
        {
            return string.Empty;
        }

        try
        {
            return (await codebaseView.Repository(ct)) ?? string.Empty;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return string.Empty;
        }
    }

    private IDecisionGate? ResolveDecisionGate()
        => _turn?.DecisionGate ?? ResolveOptionalGrain<IDecisionGate>("ai.decision-gate", IDecisionGate.DefaultKey);

    private IDocumentationEntity? ResolveDocumentationEntity()
        => _turn?.DocumentationEntity ?? ResolveOptionalGrain<IDocumentationEntity>("ai.entity.docs", IDocumentationEntity.DefaultKey);

    private TContract? ResolveOptionalGrain<TContract>(string neuronType, string key) where TContract : class
    {
        if (_turn is null)
        {
            return null;
        }

        var proxies = _turn.ScopedServices?.GetService<INeuronProxies>();
        if (proxies is null)
        {
            return null;
        }

        try
        {
            return proxies.Get<TContract>(new NeuronId(_turn.Brain, neuronType, key));
        }
        catch (Exception ex) when (ex is InvalidOperationException or DigitalBrain.Invocation.BindingException)
        {
            return null;
        }
    }

    private void PromotePreferredToolsToActiveSurface(string[] preferredTools)
    {
        if (_activeTools is null || _routableTools is null || preferredTools.Length == 0)
        {
            return;
        }

        var existingNames = _activeTools.OfType<AIFunction>().Select(static t => t.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in preferredTools.Take(6))
        {
            if (string.IsNullOrWhiteSpace(name) || existingNames.Contains(name))
            {
                continue;
            }

            var match = _routableTools.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.Ordinal));
            if (match is null)
            {
                continue;
            }

            existingNames.Add(match.Name);
            var readOnly = (match as ContractTool)?.Schema.ReadOnly ?? false;
            var wrapped = ToolApproval.WithApprovalIfNeeded(match, readOnly, _requireApprovalForWrites);
            _activeTools.Add(wrapped);
            if (_additionalTools is not null && !_additionalTools.OfType<AIFunction>().Any(t => string.Equals(t.Name, match.Name, StringComparison.Ordinal)))
            {
                _additionalTools.Add(match);
            }
        }
    }

    private static string MapGateSource(string? source) => source switch
    {
        "venn-head" => "VennCompiled",
        "outcome-store" => "OutcomeStore",
        "jev-escalation" => "HeuristicFallback",
        _ => "Abstain",
    };

    private static string? ResolveFeedbackDomain(string? decisionGateDomain, string? activeVennHeadId)
        => !string.IsNullOrWhiteSpace(activeVennHeadId) && activeVennHeadId.Contains('/', StringComparison.Ordinal)
            ? activeVennHeadId
            : decisionGateDomain;

    private static int DeriveAutoCompileVersion(string? domain, string? activeVennHeadId, CompiledDecisionHeadDto[] heads)
    {
        var max = 0;
        foreach (var h in heads)
        {
            var matchesDomain = (!string.IsNullOrWhiteSpace(domain) && string.Equals(h.Domain, domain, StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(activeVennHeadId)
                    && (string.Equals(h.Domain, activeVennHeadId, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(h.OwnerSkillId, activeVennHeadId, StringComparison.OrdinalIgnoreCase)
                        || h.HeadId.Contains(activeVennHeadId, StringComparison.OrdinalIgnoreCase)));
            if (!matchesDomain)
            {
                continue;
            }

            var compiledIdx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (compiledIdx >= 0 && int.TryParse(h.HeadId[(compiledIdx + ":compiled:v".Length)..], out var cv) && cv > max)
            {
                max = cv;
            }
        }

        return max > 0 ? max : DeriveMaxHeadVersion(heads);
    }

    private static int DeriveMaxHeadVersion(CompiledDecisionHeadDto[] heads)
    {
        var max = 0;
        foreach (var h in heads)
        {
            var compiledIdx = h.HeadId.LastIndexOf(":compiled:v", StringComparison.OrdinalIgnoreCase);
            if (compiledIdx >= 0
                && int.TryParse(h.HeadId[(compiledIdx + ":compiled:v".Length)..], out var v)
                && v > max)
            {
                max = v;
            }
        }

        return max;
    }

    private static string ExtractUserQueryFromContext(InvokingContext context)
    {
        var messages = context.AIContext?.Messages;
        if (messages is null)
        {
            return string.Empty;
        }

        ChatMessage? lastUser = null;
        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.User)
            {
                lastUser = msg;
            }
        }

        return lastUser?.Text?.Trim() ?? string.Empty;
    }

    private static string[] ExtractWokenZettelIds(string? instructionsBlock)
    {
        if (string.IsNullOrWhiteSpace(instructionsBlock))
        {
            return [];
        }

        var list = new List<string>();
        foreach (Match match in ZettelBracketRegex.Matches(instructionsBlock))
        {
            var id = match.Groups[1].Value.Trim();
            if (!string.IsNullOrWhiteSpace(id) && !list.Contains(id, StringComparer.Ordinal))
            {
                list.Add(id);
            }
        }
        return [.. list];
    }

    private static List<(string ToolName, string ArgumentsJson, string ResultJson)> ExtractToolTracesFromMessages(
        IEnumerable<ChatMessage>? responseMessages)
    {
        var traces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>();
        if (responseMessages is null)
        {
            return traces;
        }

        var callsById = new Dictionary<string, FunctionCallContent>(StringComparer.Ordinal);
        foreach (var msg in responseMessages)
        {
            foreach (var content in msg.Contents)
            {
                if (content is FunctionCallContent call && !string.IsNullOrWhiteSpace(call.CallId))
                {
                    callsById[call.CallId] = call;
                }
                else if (content is FunctionResultContent result && !string.IsNullOrWhiteSpace(result.CallId) && callsById.TryGetValue(result.CallId, out var matchedCall))
                {
                    traces.Add((
                        matchedCall.Name,
                        ToolJson.Serialize(matchedCall.Arguments),
                        ToolJson.Serialize(result.Result)));
                }
            }
        }

        return traces;
    }

    private static string ExtractReplyText(IEnumerable<ChatMessage>? responseMessages)
    {
        if (responseMessages is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var msg in responseMessages)
        {
            if (msg.Role == ChatRole.Assistant && !string.IsNullOrEmpty(msg.Text))
            {
                sb.Append(msg.Text);
            }
        }
        return sb.ToString();
    }

    [GeneratedRegex(@"-\s*\([0-9.]+\)\s*\[([^\]]+)\]", RegexOptions.CultureInvariant)]
    private static partial Regex ZettelBracketPattern();
}

/// <summary>
/// Delegating <see cref="IChatClient"/> completing deterministic System-1 reflex turns inside
/// <see cref="ChatClientAgent"/>'s official pipeline without invoking the inner LLM, so both
/// <c>ProvideAIContextAsync</c> and <c>InvokedCoreAsync</c> execute identically on System-1 and System-2 turns.
/// </summary>
internal sealed class SystemOneFastPathChatClient(
    IChatClient innerClient,
    ResonanceContextProvider resonanceProvider,
    IServiceProvider? scopedServices,
    EdgeAuthority? edge,
    Caller? capturedCaller,
    string conversationKey,
    string replyId,
    AgentDefinition? seated,
    Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync = null) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        if (await TryExecuteFastPathAsync(cancellationToken) is { } completed)
        {
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, completed.ReplyText))
            {
                ModelId = completed.ModelId,
                Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 },
            };
        }

        return await base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (await TryExecuteFastPathAsync(cancellationToken) is { } completed)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, completed.ReplyText)
            {
                ModelId = completed.ModelId,
            };
            yield return new ChatResponseUpdate
            {
                Contents = [new UsageContent(new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 })],
            };
            yield break;
        }

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            yield return update;
        }
    }

    private async Task<(string ModelId, string ReplyText)?> TryExecuteFastPathAsync(CancellationToken cancellationToken)
    {
        if (resonanceProvider.ConsumePendingFastPath() is not { } fastPath)
        {
            return null;
        }

        var exec = await ResonanceTurnPipeline.TryExecuteReflexCallsCoreAsync(
            fastPath.PlannedCalls,
            fastPath.GroundedReplyText,
            scopedServices,
            edge,
            capturedCaller,
            conversationKey,
            replyId,
            seated,
            onEventAsync,
            cancellationToken);
        if (!exec.Succeeded)
        {
            return null;
        }

        resonanceProvider.MarkSystemOneExecuted(fastPath.WinningRuleId, exec.Traces, exec.ReplyText);
        if (onEventAsync is not null && !string.IsNullOrEmpty(exec.ReplyText))
        {
            await onEventAsync(new AgentTurnEvent.TextChunk(exec.ReplyText), cancellationToken);
        }

        return ($"gi-system1:{fastPath.WinningRuleId}", exec.ReplyText);
    }
}

/// <summary>
/// Application Service orchestrating Graph B System-1 reflex resolution and ambient
/// <see cref="ResonanceContextProvider"/> scope handoff for <see cref="AgentTurnEngineNeuron"/>.
/// </summary>
internal static class ResonanceTurnPipeline
{
    private static readonly AsyncLocal<ResonanceContextProvider?> AmbientProvider = new();

    public static ResonanceContextProvider? CurrentProvider => AmbientProvider.Value;

    public static IDisposable EnterProvider(ResonanceContextProvider provider)
    {
        var prior = AmbientProvider.Value;
        AmbientProvider.Value = provider;
        return new ProviderScope(prior);
    }

    private sealed class ProviderScope(ResonanceContextProvider? prior) : IDisposable
    {
        public void Dispose() => AmbientProvider.Value = prior;
    }

    public sealed record SystemOneResolution(
        SystemOneGateDecision Decision,
        string InstructionsBlock,
        string[] PreferredTools);

    public sealed record ReflexExecutionOutcome(
        bool Succeeded,
        string ReplyText,
        List<(string ToolName, string ArgumentsJson, string ResultJson)> Traces);

    internal static readonly TimeSpan PrepareTurnBudget = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan RemoteCompassEmbedBudget = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Pre-turn System-1 evaluation: local compasses, bounded remote-compass fallback when the wave is weak,
    /// signal-only woken topology (no <c>[GI Meter]</c> telemetry in prompt), optional woken <c>[Ref Previews]</c>,
    /// and preferred tool hints.
    /// </summary>
    public static async Task<SystemOneResolution> ResolveSystemOneAsync(
        IBrainMindHost mind,
        BrainId brain,
        string utterance,
        ContextKnot contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        IMemoryEmbedder? memoryEmbedder,
        IBrainVectorStore? vectorStore,
        CancellationToken ct,
        bool hydrateRefPreviews = true)
    {
        float[][] localCompasses = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];
        var decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, localCompasses, contextRay, extraSeeds, ct);

        if (decision.HitFastPath)
        {
            return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
        }

        var sc = await mind.GetReadinessScorecard(brain);
        if (memoryEmbedder is not null
            && GiPreflightService.ShouldFallbackToRemoteCompasses(decision, sc.PromotedRuleCount))
        {
            float[][] remoteCompasses = [];
            using var embedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            embedCts.CancelAfter(RemoteCompassEmbedBudget);
            try
            {
                remoteCompasses = (await memoryEmbedder.EmbedParallelCompassesAsync(utterance, embedCts.Token))
                    .Select(static c => c.Vector)
                    .ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Trace.TraceInformation($"EmbedParallelCompassesAsync fell back to local deterministic embedder: {ex.Message}");
            }

            if (remoteCompasses.Length > 0)
            {
                decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, remoteCompasses, contextRay, extraSeeds, ct);
                if (decision.HitFastPath)
                {
                    return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
                }
            }
        }

        var refPreviews = hydrateRefPreviews
            ? await GiPreflightService.HydrateWokenRefPreviewsCoreAsync(brain, utterance, decision.Wave, vectorStore, ct)
            : null;
        var combinedContext = GiPreflightService.AppendBlock(decision.ResonantTopologyBlock, refPreviews) ?? string.Empty;

        var preferredTools = decision.PreferredToolHints
            ?? GiPreflightService.ExtractResonantToolHints(decision.ResonantTopologyBlock)
            ?? [];
        return new SystemOneResolution(decision, combinedContext, preferredTools);
    }

    internal static string? AppendPreflightBlock(string? baseBlock, string? preflightBlock)
        => GiPreflightService.AppendBlock(baseBlock, preflightBlock);

    internal static string[]? ExtractResonantToolHints(string? resonantPlaybookInstructions)
        => GiPreflightService.ExtractResonantToolHints(resonantPlaybookInstructions);

    internal static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, ResonanceArena arena)
        => GiPreflightService.ShouldFallbackToRemoteCompasses(localDecision, arena.Rules.Count);

    internal static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, int promotedRuleCount)
        => GiPreflightService.ShouldFallbackToRemoteCompasses(localDecision, promotedRuleCount);

    internal static bool HasEngineeringIntent(string? query)
        => GiPreflightService.HasEngineeringIntent(query);

    internal static Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
        => GiPreflightService.HydrateWokenRefPreviewsCoreAsync(brain, recallQuery, wave, vectorStore, ct);

    internal static Task<List<(string NodeId, float Activation)>> HashAttachmentsIntoCasSeedsAsync(
        BrainId brain,
        Said? currentSaid,
        FileAttachmentStore? attachmentStore,
        IBrainCasStore? casStore,
        CancellationToken ct)
        => GiPreflightService.ResolveAttachmentCasSeedsAsync(brain, currentSaid, preHashedCasRefs: null, attachmentStore, casStore, ct);

    internal static async Task<ReflexExecutionOutcome> TryExecuteReflexCallsCoreAsync(
        IReadOnlyList<IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire> plannedCalls,
        string? groundedReplyText,
        IServiceProvider? scopedServices,
        EdgeAuthority? edge,
        Caller? capturedCaller,
        string conversationKey,
        string replyId,
        AgentDefinition? seated,
        Func<AgentTurnEvent, CancellationToken, Task>? onEventAsync,
        CancellationToken ct)
    {
        var completedStepOutputs = new List<Dictionary<string, string>>(plannedCalls.Count);
        var traces = new List<(string ToolName, string ArgumentsJson, string ResultJson)>(plannedCalls.Count);

        if (plannedCalls.Count > 0)
        {
            var surface = scopedServices?.GetService<NeuronSurface>();
            using var callerScope = edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null;
            if (surface is null || !surface.CanObserve || AgentTools.AgentCaller(edge, conversationKey) is not { } agentCaller)
            {
                return new ReflexExecutionOutcome(false, string.Empty, traces);
            }

            var callableSurface = await surface.ForCallerAsync(agentCaller, ct);
            var composed = await callableSurface.Contracts(ct);
            if (composed.Count == 0)
            {
                return new ReflexExecutionOutcome(false, string.Empty, traces);
            }

            var restricted = callableSurface.Restrict(composed);
            Type[] contractTypes = [.. composed.Select(callableSurface.FindContract).Distinct()];
            var memoryScopeKey = seated?.MemoryScopeKey ?? "memory/bots/ino";
            Dictionary<string, ContractTool> availableTools;
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            {
                availableTools = AgentTools.For(edge, restricted, contractTypes, conversationKey, memoryScopeKey)
                    .ToDictionary(static t => t.Name, StringComparer.Ordinal);
            }

            if (plannedCalls.Any(p => !availableTools.ContainsKey(p.ToolOrContractName)))
            {
                return new ReflexExecutionOutcome(false, string.Empty, traces);
            }

            var idx = 0;
            foreach (var planned in plannedCalls)
            {
                idx++;
                var callId = $"gi-s1-{replyId}-{idx}";
                var tool = availableTools[planned.ToolOrContractName];
                var resolvedArgsJson = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(
                    planned.ArgumentsJson,
                    completedStepOutputs,
                    escapeForJson: true);
                var argsDict = ParseFlatAIFunctionArgs(resolvedArgsJson);
                if (onEventAsync is not null)
                {
                    await onEventAsync(new AgentTurnEvent.ToolStarted(callId, tool.Name, resolvedArgsJson), ct);
                }

                try
                {
                    object? toolRes;
                    using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
                    {
                        toolRes = await tool.InvokeAsync(argsDict, ct);
                    }

                    var serialized = ToolJson.Serialize(toolRes);
                    completedStepOutputs.Add(BrainResonanceCoordinator.ExtractFlatJsonResultFields(serialized));
                    traces.Add((tool.Name, resolvedArgsJson, serialized));
                    if (onEventAsync is not null)
                    {
                        await onEventAsync(new AgentTurnEvent.ToolCompleted(callId, tool.Name, serialized), ct);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    if (onEventAsync is not null)
                    {
                        await onEventAsync(new AgentTurnEvent.ToolFailed(callId, tool.Name, "tool_failed", ex.Message), ct);
                    }
                    return new ReflexExecutionOutcome(false, string.Empty, traces);
                }
            }
        }

        var rawReply = string.IsNullOrWhiteSpace(groundedReplyText) ? "Done." : groundedReplyText;
        var replyText = BrainResonanceCoordinator.ResolveStepDataflowPlaceholders(rawReply, completedStepOutputs, escapeForJson: false);
        return new ReflexExecutionOutcome(true, replyText, traces);
    }

    private static AIFunctionArguments ParseFlatAIFunctionArgs(string argsJson)
    {
        var args = new AIFunctionArguments();
        if (string.IsNullOrWhiteSpace(argsJson))
        {
            return args;
        }

        try
        {
            using var doc = JsonDocument.Parse(argsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return args;
            }

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                args[prop.Name] = prop.Value.ValueKind switch
                {
                    JsonValueKind.String => prop.Value.GetString(),
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.Number when prop.Value.TryGetInt64(out var l) => l,
                    JsonValueKind.Number when prop.Value.TryGetDouble(out var d) => d,
                    _ => prop.Value.Clone(),
                };
            }
        }
        catch (JsonException)
        {
        }

        return args;
    }
}
