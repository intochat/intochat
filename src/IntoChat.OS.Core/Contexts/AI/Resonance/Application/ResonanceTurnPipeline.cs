using System.Diagnostics;
using System.Security.Cryptography;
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
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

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
    bool IsSharedRoom = false);

internal sealed record PendingSystemOneFastPath(
    string WinningRuleId,
    IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire[] PlannedCalls,
    string? GroundedReplyText,
    string? SingleToolName);

/// <summary>
/// Official <see cref="Microsoft.Agents.AI.AIContextProvider"/> orchestrating the two-phase GI cognitive lifecycle:
/// <list type="bullet">
///   <item><see cref="ProvideAIContextAsync"/>: 0-token <see cref="IEntityPerception"/>, &lt;1ms <see cref="IDecisionGate"/> Venn evaluation, <see cref="IResonanceField.PrepareTurn"/> Graph B Zettel waking, and <see cref="IDocumentationEntity"/> preflight.</item>
///   <item><see cref="InvokedCoreAsync"/>: post-turn episode &amp; tool-trace recording into <see cref="IResonanceField.RecordEpisode"/>, <see cref="IDecisionGate"/> telemetry finalization, and immutable <see cref="GiTurnReceipt"/> construction.</item>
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
        var preflightLines = new List<string>();

        // 1. 0-token engineering-intent pre-gate + IEntityPerception (code-stack-768 / image-spectral-64)
        var isImageTurn = _turn.CurrentSaid?.Attachments is { Length: > 0 } atts
            && atts.Any(static a => a.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase));
        var hasEngineeringIntent = !isImageTurn && ResonanceTurnPipeline.HasEngineeringIntent(query);
        var perception = await InspectPerceptionAsync(query, isImageTurn, hasEngineeringIntent, cancellationToken);
        _perceptionVector = perception.Vector;
        _perceptionRepresentation = perception.Representation;
        var sdks = hasEngineeringIntent ? (perception.DetectedSdks ?? []) : [];
        var fanOut = hasEngineeringIntent ? perception.EstimatedFileFanOut : 0;

        // 2. < 1ms IDecisionGate batched SIMD Venn evaluation (single RPC, AllowEscalation = false)
        var gate = ResolveDecisionGate();
        var matchedSkills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (gate is not null)
        {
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
        }

        // Apply architecture-plan preflight when coding tasks involve detected SDKs or high file fan-out
        if (hasEngineeringIntent && (sdks.Length > 0 || fanOut > 2))
        {
            var planAction = !string.IsNullOrWhiteSpace(_selectedRoute) && string.Equals(_decisionGateDomain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase)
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

        // 3. IDocumentationEntity official docs preflight (coding turns only)
        if (hasEngineeringIntent && (sdks.Length > 0 || !string.IsNullOrWhiteSpace(_activeVennHeadId)))
        {
            var docQuery = sdks.Length > 0
                ? string.Join(' ', sdks)
                : (!string.IsNullOrWhiteSpace(_selectedRoute) && _selectedRoute != "none" ? _selectedRoute : string.Empty);
            if (!string.IsNullOrWhiteSpace(docQuery))
            {
                var docs = ResolveDocumentationEntity();
                if (docs is not null)
                {
                    try
                    {
                        var hits = await docs.SearchOfficialDocsAsync(docQuery, maxResults: 2, cancellationToken);
                        if (hits.Length > 0)
                        {
                            storedEntities.Add("entity.docs.official");
                            foreach (var h in hits)
                            {
                                if (!string.IsNullOrWhiteSpace(h.Url))
                                {
                                    storedEntities.Add(h.Url);
                                }
                            }
                            preflightLines.Add($"[OfficialDocsPreflight: {string.Join("; ", hits.Select(static h => $"{h.Title} ({h.Url})"))}]");
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Trace.TraceInformation($"IDocumentationEntity preflight skipped: {ex.Message}");
                    }
                }
            }
        }

        // 4. CAS attachment hashing + Graph B Zettel waking / System-1 reflex evaluation
        var attachmentStore = _turn.ScopedServices?.GetService<FileAttachmentStore>();
        var casStore = _turn.ScopedServices?.GetService<IBrainCasStore>();
        var extraAttachmentSeeds = await ResonanceTurnPipeline.HashAttachmentsIntoCasSeedsAsync(
            _turn.Brain,
            _turn.CurrentSaid,
            attachmentStore,
            casStore,
            cancellationToken);
        foreach (var seed in extraAttachmentSeeds)
        {
            storedEntities.Add(seed.NodeId);
        }

        string? resonantBlock = null;
        string[] preferredTools = [];
        var wokenZettels = new List<string>();

        if (_turn.ResonanceField is { } resonanceField)
        {
            using var prepareCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            prepareCts.CancelAfter(ResonanceTurnPipeline.PrepareTurnBudget);
            try
            {
                var pack = await resonanceField.PrepareTurn(
                    query,
                    _turn.ConversationKey,
                    _modality,
                    extraAttachmentSeeds.Count > 0 ? [.. extraAttachmentSeeds.Select(static s => s.NodeId)] : null,
                    prepareCts.Token);

                preferredTools = pack.PreferredTools ?? [];
                if (pack.HitSystemOne)
                {
                    var plannedWire = (pack.PlannedCalls ?? [])
                        .Select(static c => new IntoChat.OS.Sandbox.Wire.PlannedRuleCapabilityWire(c.ToolName, c.ArgumentsJson))
                        .ToArray();
                    var singleTool = plannedWire.Length == 1 ? plannedWire[0].ToolOrContractName : null;
                    var winningRule = pack.WinningRuleId ?? "system1-rule";
                    _pendingFastPath = new PendingSystemOneFastPath(winningRule, plannedWire, pack.GroundedReplyText, singleTool);
                    if (!string.IsNullOrWhiteSpace(pack.WinningRuleId))
                    {
                        wokenZettels.Add(pack.WinningRuleId);
                    }
                }
                else
                {
                    resonantBlock = pack.ExpertiseInstructionsBlock;
                    wokenZettels.AddRange(ExtractWokenZettelIds(resonantBlock));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Trace.TraceWarning($"ResonanceField.PrepareTurn degraded to System-2: {ex.Message}");
            }
        }
        else if (_turn.ScopedServices?.GetService<BrainResonanceCoordinator>()?.HostFor(_turn.Brain) is { } mind)
        {
            using var prepareCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            prepareCts.CancelAfter(ResonanceTurnPipeline.PrepareTurnBudget);
            try
            {
                var memoryEmbedder = _turn.ScopedServices?.GetService<IMemoryEmbedder>();
                var nowUnixMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
                var ctxRay = new ContextKnot($"ctx:{_turn.ReplyId}", nowUnixMs, _modality, _turn.ConversationKey);

                var resolved = await ResonanceTurnPipeline.ResolveSystemOneAsync(
                    mind,
                    _turn.Brain,
                    query,
                    ctxRay,
                    extraAttachmentSeeds,
                    memoryEmbedder,
                    _turn.ScopedServices?.GetService<IBrainVectorStore>(),
                    prepareCts.Token);

                preferredTools = resolved.PreferredTools;
                var decision = resolved.Decision;
                if (decision.HitFastPath)
                {
                    var plannedWire = decision.PlannedCalls.ToArray();
                    var singleTool = plannedWire.Length == 1 ? plannedWire[0].ToolOrContractName : null;
                    var winningRule = decision.WinningRuleId ?? "system1-rule";
                    _pendingFastPath = new PendingSystemOneFastPath(winningRule, plannedWire, decision.GroundedReplyText, singleTool);
                    if (!string.IsNullOrWhiteSpace(decision.WinningRuleId))
                    {
                        wokenZettels.Add(decision.WinningRuleId);
                    }
                }
                else
                {
                    resonantBlock = resolved.InstructionsBlock;
                    wokenZettels.AddRange(ExtractWokenZettelIds(resonantBlock));
                }

                foreach (var knot in decision.Wave.ActiveKnots)
                {
                    if ((knot.KnotId.StartsWith("zettel:", StringComparison.Ordinal) || knot.KnotId.StartsWith("skill:", StringComparison.Ordinal))
                        && !wokenZettels.Contains(knot.KnotId, StringComparer.Ordinal))
                    {
                        wokenZettels.Add(knot.KnotId);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                Trace.TraceWarning($"ResolveSystemOneAsync degraded to System-2: {ex.Message}");
            }
        }

        gateSw.Stop();
        _gateLatencyMs = gateSw.Elapsed.TotalMilliseconds;
        _wokenZettelIds = [.. wokenZettels.Distinct(StringComparer.Ordinal)];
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
        foreach (var prefTool in preferredTools)
        {
            if (!string.IsNullOrWhiteSpace(prefTool))
            {
                storedEntities.Add($"tool:{prefTool}");
            }
        }
        _storedEntityIds = [.. storedEntities.Distinct(StringComparer.Ordinal)];

        if (string.Equals(_selectedRoute, "none", StringComparison.Ordinal) && preferredTools.Length > 0)
        {
            _selectedRoute = preferredTools[0];
        }

        PromotePreferredToolsToActiveSurface(preferredTools);

        _estimatedTokensOffloaded = _pendingFastPath is not null
            ? Math.Max(650, 450 + (_pendingFastPath.PlannedCalls.Length * 220))
            : 0;

        var preflightBlock = preflightLines.Count > 0 ? string.Join('\n', preflightLines) : null;
        var combinedInstructions = ResonanceTurnPipeline.AppendPreflightBlock(resonantBlock, preflightBlock);
        if (!string.IsNullOrWhiteSpace(_activeVennHeadId) && !string.Equals(_selectedRoute, "none", StringComparison.Ordinal))
        {
            var gateHeader = $"[Venn Decision Gate: head={_activeVennHeadId}, route={_selectedRoute}, mode={_decisionGateMode}, confidence={_confidence:0.00}, latency={_gateLatencyMs:0.00}ms]";
            combinedInstructions = ResonanceTurnPipeline.AppendPreflightBlock(combinedInstructions, gateHeader);
        }

        ResonantPlaybookInstructions = combinedInstructions;
        return new AIContext
        {
            Instructions = string.IsNullOrWhiteSpace(combinedInstructions) ? null : combinedInstructions,
        };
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

            // Refresh latest compiled head version from DecisionGate (read-only); keep _activeSkillIds scoped to matched/woken skills only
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

    private async Task EvaluateMountedHeadsDataDrivenAsync(
        IDecisionGate gate,
        string query,
        EntityPerceptionVector perception,
        CompiledDecisionHeadDto[] heads,
        CancellationToken ct)
    {
        // Group mounted & personal heads by domain, prioritizing personal recompiled heads over static overlays.
        var candidateHeads = new List<CompiledDecisionHeadDto>(heads.Length);
        var seenDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var h in heads.OrderByDescending(static x => x.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase)))
        {
            if (string.IsNullOrWhiteSpace(h.Domain) || !seenDomains.Add(h.Domain))
            {
                continue;
            }

            var sameRep = string.IsNullOrWhiteSpace(h.Representation)
                || string.Equals(h.Representation, perception.Representation, StringComparison.Ordinal)
                || string.Equals(h.Representation, "aligned-384", StringComparison.Ordinal);
            if (sameRep)
            {
                candidateHeads.Add(h);
            }
        }

        DecisionGateResult? bestResult = null;
        CompiledDecisionHeadDto? bestHead = null;

        foreach (var h in candidateHeads)
        {
            try
            {
                var usePerceptionVector = string.Equals(h.Representation, perception.Representation, StringComparison.Ordinal)
                    && (h.Dimensions <= 0 || h.Dimensions == perception.Vector.Length);
                var stimulus = new DecisionStimulus(
                    Domain: h.Domain,
                    ContextText: query,
                    CandidateActions: h.Actions ?? [],
                    FeatureVector: usePerceptionVector ? perception.Vector : null,
                    VectorRepresentation: usePerceptionVector ? perception.Representation : null);

                var res = await gate.EvaluateAsync(stimulus, ct);
                if (!res.Abstained
                    && !string.IsNullOrWhiteSpace(res.ChosenAction)
                    && (bestResult is null
                        || (h.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase)
                            && !(bestHead?.HeadId.Contains(":compiled:v", StringComparison.OrdinalIgnoreCase) ?? false))
                        || res.Confidence > bestResult.Confidence))
                {
                    bestResult = res;
                    bestHead = h;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Trace.TraceInformation($"DecisionGate EvaluateAsync skipped for domain '{h.Domain}': {ex.Message}");
            }
        }

        if (bestResult is not null && bestHead is not null && !string.IsNullOrWhiteSpace(bestResult.ChosenAction))
        {
            _decisionGateDomain = bestHead.Domain;
            _decisionGateMode = MapGateSource(bestResult.Source);
            _selectedRoute = bestResult.ChosenAction!;
            _confidence = bestResult.Confidence;
            _activeVennHeadId = !string.IsNullOrWhiteSpace(bestHead.OwnerSkillId)
                ? bestHead.OwnerSkillId
                : bestHead.HeadId;
            _autoCompileVersion = Math.Max(_autoCompileVersion, DeriveAutoCompileVersion(bestHead.Domain, _activeVennHeadId, heads));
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

    private static string[] DeriveActiveSkillIds(CompiledDecisionHeadDto[] heads)
    {
        var skills = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var h in heads)
        {
            if (!string.IsNullOrWhiteSpace(h.OwnerSkillId))
            {
                skills.Add(h.OwnerSkillId!);
            }
            else if (h.Domain.Contains('/', StringComparison.Ordinal))
            {
                skills.Add(h.Domain);
            }
        }

        return [.. skills];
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
        if (resonanceProvider.ConsumePendingFastPath() is { } fastPath)
        {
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
            if (exec.Succeeded)
            {
                resonanceProvider.MarkSystemOneExecuted(fastPath.WinningRuleId, exec.Traces, exec.ReplyText);
                if (onEventAsync is not null && !string.IsNullOrEmpty(exec.ReplyText))
                {
                    await onEventAsync(new AgentTurnEvent.TextChunk(exec.ReplyText), cancellationToken);
                }

                return new ChatResponse(new ChatMessage(ChatRole.Assistant, exec.ReplyText))
                {
                    ModelId = $"gi-system1:{fastPath.WinningRuleId}",
                    Usage = new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 },
                };
            }
        }

        return await base.GetResponseAsync(messages, options, cancellationToken);
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (resonanceProvider.ConsumePendingFastPath() is { } fastPath)
        {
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
            if (exec.Succeeded)
            {
                resonanceProvider.MarkSystemOneExecuted(fastPath.WinningRuleId, exec.Traces, exec.ReplyText);
                if (onEventAsync is not null && !string.IsNullOrEmpty(exec.ReplyText))
                {
                    await onEventAsync(new AgentTurnEvent.TextChunk(exec.ReplyText), cancellationToken);
                }

                yield return new ChatResponseUpdate(ChatRole.Assistant, exec.ReplyText)
                {
                    ModelId = $"gi-system1:{fastPath.WinningRuleId}",
                };
                yield return new ChatResponseUpdate
                {
                    Contents = [new UsageContent(new UsageDetails { InputTokenCount = 0, OutputTokenCount = 0, TotalTokenCount = 0 })],
                };
                yield break;
            }
        }

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            yield return update;
        }
    }
}

/// <summary>
/// Application Service orchestrating Graph B System-1 reflex resolution, multimodal CAS attachment seeding,
/// and ambient <see cref="ResonanceContextProvider"/> scope handoff for <see cref="AgentTurnEngineNeuron"/>.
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
    /// The one pre-turn System-1 evaluation: local compasses, the bounded remote-compass fallback when the wave is weak,
    /// the GI meter line, woken [Ref Previews], and preferred tool hints. Used by
    /// <see cref="ResonanceFieldNeuron.PrepareTurn"/> and <see cref="ResonanceContextProvider"/>.
    /// </summary>
    public static async Task<SystemOneResolution> ResolveSystemOneAsync(
        IBrainMindHost mind,
        BrainId brain,
        string utterance,
        ContextKnot contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        IMemoryEmbedder? memoryEmbedder,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        float[][] localCompasses = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];
        var decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, localCompasses, contextRay, extraSeeds, ct);

        if (decision.HitFastPath)
        {
            return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
        }

        var sc = await mind.GetReadinessScorecard(brain);
        if (memoryEmbedder is not null
            && ShouldFallbackToRemoteCompasses(decision, sc.PromotedRuleCount))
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

        var meterLine = $"[GI Meter: Knots={sc.KnotCount} Edges={sc.EdgeCount} Rules={sc.PromotedRuleCount} Offload={sc.System1OffloadPercent:F1}% Gate={decision.ElapsedMilliseconds:F1}ms. Use woken topology directly.]";
        var refPreviews = await HydrateWokenRefPreviewsCoreAsync(brain, utterance, decision.Wave, vectorStore, ct);
        var combinedContext = string.IsNullOrWhiteSpace(decision.ResonantTopologyBlock)
            ? meterLine
            : meterLine + "\n" + decision.ResonantTopologyBlock;
        if (!string.IsNullOrWhiteSpace(refPreviews))
        {
            combinedContext += "\n" + refPreviews;
        }

        var preferredTools = decision.PreferredToolHints
            ?? ExtractResonantToolHints(decision.ResonantTopologyBlock)
            ?? [];
        return new SystemOneResolution(decision, combinedContext, preferredTools);
    }

    internal static string? AppendPreflightBlock(string? baseBlock, string? preflightBlock)
    {
        if (string.IsNullOrWhiteSpace(preflightBlock))
        {
            return baseBlock;
        }

        return string.IsNullOrWhiteSpace(baseBlock) ? preflightBlock : $"{baseBlock}\n{preflightBlock}";
    }

    internal static async Task<(string? Block, string? PlanAction)> RunCodingPreflightAndGateAsync(
        BrainId brain,
        string userQuery,
        IServiceProvider? scopedServices,
        DigitalBrain.Access.EdgeAuthority? edge,
        DigitalBrain.Access.Caller? capturedCaller,
        CancellationToken ct = default)
    {
        _ = brain;
        if (string.IsNullOrWhiteSpace(userQuery))
        {
            return (null, null);
        }

        var perceptionSvc = new IntoChat.OS.Modules.AI.Perception.EntityPerceptionService();
        var percept = await perceptionSvc.InspectCodeTaskAsync(string.Empty, userQuery, ct);
        var sdks = percept.DetectedSdks ?? [];
        var fanOut = percept.EstimatedFileFanOut;
        if (sdks.Length == 0 && fanOut <= 2)
        {
            return (null, null);
        }

        var lines = new List<string>();
        string? planAction = fanOut <= 2 || userQuery.Contains("OwnedPaths", StringComparison.OrdinalIgnoreCase)
            ? "instant-edit"
            : "architect-plan-required";

        var proxies = scopedServices?.GetService<DigitalBrain.Neurons.INeuronProxies>();
        if (proxies is not null)
        {
            using (edge is not null && capturedCaller is not null ? edge.Enter(capturedCaller) : null)
            {
                try
                {
                    var gate = proxies.Get<IDecisionGate>(new NeuronId(brain, "ai.decision-gate", IDecisionGate.DefaultKey));
                    var gateRes = await gate.EvaluateAsync(
                        new DecisionStimulus(
                            Domain: "swe.architecture-gate",
                            ContextText: userQuery,
                            CandidateActions: ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"],
                            FeatureVector: percept.Vector,
                            VectorRepresentation: percept.Representation),
                        ct);
                    if (!gateRes.Abstained && !string.IsNullOrWhiteSpace(gateRes.ChosenAction))
                    {
                        planAction = gateRes.ChosenAction!;
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Trace.TraceInformation($"Coding preflight DecisionGate skipped: {ex.Message}");
                }

                if (sdks.Length > 0)
                {
                    try
                    {
                        var docs = proxies.Get<IDocumentationEntity>(new NeuronId(brain, "ai.entity.docs", IDocumentationEntity.DefaultKey));
                        var hits = await docs.SearchOfficialDocsAsync(string.Join(' ', sdks), maxResults: 2, ct);
                        if (hits.Length > 0)
                        {
                            lines.Add($"[OfficialDocsPreflight: {string.Join("; ", hits.Select(static h => $"{h.Title} ({h.Url})"))}]");
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        Trace.TraceInformation($"Coding preflight OfficialDocs skipped: {ex.Message}");
                    }
                }
            }
        }

        lines.Add($"[ArchitecturePlanGate: action={planAction}, fanOut={fanOut}, sdks={string.Join(",", sdks)}]");
        return (string.Join('\n', lines), planAction);
    }

    internal static string[]? ExtractResonantToolHints(string? resonantPlaybookInstructions)
    {
        if (string.IsNullOrWhiteSpace(resonantPlaybookInstructions))
        {
            return null;
        }

        foreach (var rawLine in resonantPlaybookInstructions.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (rawLine.StartsWith("Tools: ", StringComparison.Ordinal))
            {
                var parsed = rawLine["Tools: ".Length..]
                    .Split("->", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(static t => t.Length > 0)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                return parsed.Length > 0 ? parsed : null;
            }
        }

        return null;
    }

    internal static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, ResonanceArena arena)
        => ShouldFallbackToRemoteCompasses(localDecision, arena.Rules.Count);

    internal static bool ShouldFallbackToRemoteCompasses(SystemOneGateDecision localDecision, int promotedRuleCount)
    {
        if (promotedRuleCount <= 0)
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(localDecision.WinningRuleId))
        {
            return true;
        }

        var strongStructuralHits = localDecision.Wave.ActiveKnots.Count(static k =>
            k.Activation >= 0.55f
            && (k.KnotId.StartsWith("ref:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("zettel:", StringComparison.Ordinal)
                || k.KnotId.StartsWith("skill:", StringComparison.Ordinal)));

        if (strongStructuralHits >= 2 && !string.IsNullOrWhiteSpace(localDecision.ResonantTopologyBlock))
        {
            return false;
        }

        return localDecision.Wave.ActiveKnots.Any(static k => k.Activation >= 0.35f);
    }

    private static readonly string[] EngineeringIntentTokens =
    [
        "code", "class", "method", "function", "interface", "struct", "record", "enum", "namespace",
        "bug", "fix", "error", "exception", "stacktrace", "compile", "build", "test", "unit test",
        "refactor", "architect", "ddd", "cqrs", "orleans", "grain", "neuron", "aspire", "dotnet",
        "csharp", "c#", "dart", "flutter", "typescript", "python", "rust", "sql", "sqlite",
        "git", "branch", "commit", "merge", "pr", "pull request", "diff", "repo", "repository",
        "file", "folder", "path", "csproj", "slnx", "json", "yaml", "docker", "api", "endpoint",
        "grpc", "http", "websocket", "mcp", "sdk", "package", "nuget", "aot", "simd", "latency",
        "benchmark", "profiler", "memory leak", "deadlock", "async", "await", "roslyn", "analyzer",
        ".cs", ".dart", ".ts", ".js", ".py", ".md", ".csproj", "src/", "tests/"
    ];

    internal static bool HasEngineeringIntent(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        if (query.Contains("```", StringComparison.Ordinal)
            || query.Contains('\\', StringComparison.Ordinal)
            || query.Contains("::", StringComparison.Ordinal)
            || query.Contains("=>", StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var token in EngineeringIntentTokens)
        {
            if (query.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static async Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        if (vectorStore is null || wave.ActiveKnots.Count == 0)
        {
            return null;
        }

        var wokenRefs = wave.ActiveKnots
            .Where(static k => k.Activation >= 0.50f && k.KnotId.StartsWith("ref:", StringComparison.Ordinal))
            .Take(4)
            .Select(static k => k.KnotId)
            .ToHashSet(StringComparer.Ordinal);
        if (wokenRefs.Count == 0)
        {
            return null;
        }

        try
        {
            var localVec = HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            var hits = await vectorStore.SearchTopKAsync(brain, "gi_ingest_files", localVec, recallQuery, filter: null, topK: 8, ct);
            var matched = hits
                .Where(h => wokenRefs.Contains(h.EntryId) && !string.IsNullOrWhiteSpace(h.Text))
                .Take(3)
                .ToArray();
            if (matched.Length == 0)
            {
                return null;
            }

            var sb = new StringBuilder();
            sb.AppendLine("[Ref Previews]");
            foreach (var hit in matched)
            {
                var snippet = hit.Text.Length <= 360 ? hit.Text.Trim() : hit.Text[..360].Trim() + "…";
                sb.Append("--- ").Append(hit.Title).AppendLine(" ---");
                sb.AppendLine(snippet);
            }

            return sb.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    internal static async Task<List<(string NodeId, float Activation)>> HashAttachmentsIntoCasSeedsAsync(
        BrainId brain,
        Said? currentSaid,
        FileAttachmentStore? attachmentStore,
        IBrainCasStore? casStore,
        CancellationToken ct)
    {
        var seeds = new List<(string, float)>();
        if (currentSaid?.Attachments is not { Length: > 0 } attachments || attachmentStore is null)
        {
            return seeds;
        }

        foreach (var att in attachments)
        {
            var stored = await attachmentStore.TryReadAsync(brain, att.Id, ct);
            if (stored is null || stored.Bytes.Length == 0)
            {
                continue;
            }

            var shaHex = casStore is not null
                ? await casStore.PutContentAsync(brain, stored.Bytes, ct)
                : Convert.ToHexStringLower(SHA256.HashData(stored.Bytes));
            seeds.Add(($"cas:file:{shaHex[..16]}", 0.95f));
        }

        return seeds;
    }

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
