using System.Collections.Concurrent;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.AI.Resonance.Infrastructure;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance;

public sealed class BrainResonanceCoordinator
{
    public const float DefaultGateMinCohesion = 0.28f;
    public const float DefaultGateRunnerUpMargin = 0.12f;
    public const float DefaultGateMinVerificationScore = 0.90f;

    private readonly BrainMindRepository _repository;
    private readonly SandboxedRuleExpressionEvaluator _ruleEvaluator;
    private readonly ProcrustesCompassAligner _aligner;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, BrainMindAggregate> _minds = new(StringComparer.Ordinal);

    public BrainResonanceCoordinator(
        IBrainVectorStore? vectorStore = null,
        IBrainGraphStore? graphStore = null,
        TimeProvider? clock = null,
        IGraphBCsrStore? csrStore = null,
        IBrainCasStore? casStore = null,
        SandboxedRuleExpressionEvaluator? ruleEvaluator = null,
        ProcrustesCompassAligner? aligner = null)
    {
        _clock = clock ?? TimeProvider.System;
        _repository = new BrainMindRepository(vectorStore, graphStore, csrStore, casStore, _clock);
        _ruleEvaluator = ruleEvaluator ?? new SandboxedRuleExpressionEvaluator();
        _aligner = aligner ?? new ProcrustesCompassAligner();
    }

    public event Action<ResonanceVizDelta>? OnVizDeltaPublished;

    public ProcrustesCompassAligner Aligner => _aligner;
    internal IBrainVectorStore? VectorStore => _repository.VectorStore;
    internal IBrainGraphStore? GraphStore => _repository.GraphStore;
    internal TimeProvider Clock => _clock;
    public SandboxedRuleExpressionEvaluator RuleEvaluator => _ruleEvaluator;
    internal Func<BrainId, IBrainMindHost?>? HostResolver { get; set; }

    public IBrainMindHost HostFor(BrainId brain)
        => HostResolver?.Invoke(brain) ?? new BrainResonanceCoordinatorMindHost(this);

    internal BrainMindAggregate MindFor(BrainId brain)
    {
        var key = NormalizeBrainId(brain);
        return _minds.GetOrAdd(
            key,
            k => new BrainMindAggregate(new BrainId(k), _repository, _ruleEvaluator, _aligner, _clock, delta => OnVizDeltaPublished?.Invoke(delta)));
    }

    public ResonanceArena ArenaFor(BrainId brain) => MindFor(brain).Arena;
    public MindReadSummary GetReadSummary(BrainId brain) => MindFor(brain).BuildReadSummary();
    public ResonanceVizDelta? GetLatestVizDelta(BrainId brain) => MindFor(brain).LatestVizDelta;
    public IReadOnlyList<ZettelKnotRecord> GetRegisteredZettels(BrainId brain) => MindFor(brain).GetRegisteredZettels();
    public ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default) => MindFor(brain).EnsureHydratedAsync(ct);
    public ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default) => MindFor(brain).ObserveKnotAsync(observation, ct);
    public ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default) => MindFor(brain).InhibitKnotAsync(inhibition, ct);

    public Task<GiSourceIngestionOutcome> IngestSourceAsync(
        BrainId brain, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null,
        SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
        => KnotSourceIngestionPipeline.IngestDirectoryAsync(
            new BrainResonanceCoordinatorMindHost(this), brain, rootPath, focusTopic, maxFiles, teacherClient, sovereignHome,
            _repository.VectorStore, _repository.GraphStore, _clock, logger: null, onProgress, ct);

    public ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId brain, SkillSnapshot snapshot, CancellationToken ct = default)
        => MindFor(brain).IngestReactiveSkillAsync(snapshot, ct);

    public ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(
        BrainId brain, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true,
        int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
        => MindFor(brain).ResonateAsync(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay, forceVizPublish, ct);

    public ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(
        BrainId brain, string utterance, IReadOnlyList<float[]> compassEmbeddings,
        ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
        => MindFor(brain).TryResolveSystemOneTurnAsync(utterance, compassEmbeddings, contextRay, extraSeeds, ct);

    public ValueTask RecordSystemTwoEpisodeAsync(
        BrainId brain, string runId, string utterance, string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
        => MindFor(brain).RecordSystemTwoEpisodeAsync(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct);

    public async ValueTask RecordToolFailureRecoveryAsync(
        BrainId brain, string runId, string failureClass, string failedToolOrBinary,
        string? replacementToolOrBinary = null, string? utterance = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(failureClass);
        ArgumentException.ThrowIfNullOrWhiteSpace(failedToolOrBinary);
        var failedKnot = $"tool:{failedToolOrBinary.Trim()}";
        var errorKnot = $"error:{failureClass.Trim()}";
        _ = await InhibitKnotAsync(brain, new KnotInhibition(errorKnot, [failedKnot], -0.85f, $"Failure {failureClass} for {failedToolOrBinary} ({runId})"), ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(replacementToolOrBinary)) { return; }

        var summary = string.IsNullOrWhiteSpace(utterance)
            ? $"Substitute {failedToolOrBinary} -> {replacementToolOrBinary} after {failureClass}"
            : $"Substitute {failedToolOrBinary} -> {replacementToolOrBinary} after {failureClass} for: {utterance.Trim()}";
        _ = await ObserveKnotAsync(
            brain,
            new KnotObservation($"tool:{replacementToolOrBinary.Trim()}", KnotModality.ToolBinding, null, "resonance/error-recovery", [failedKnot, errorKnot, "knot:substitution"], OutcomeScore: 0.94f, Summary: summary),
            ct).ConfigureAwait(false);
    }

    public ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(
        BrainId brain, int minClusterEpisodes = 2,
        Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null,
        IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
        => MindFor(brain).RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer, externalCandidateRules, ct);

    public ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId brain, float minPromotionCohesion = 0.35f, CancellationToken ct = default)
        => MindFor(brain).ConsolidateToLongTermGraphAsync(minPromotionCohesion, ct);

    public ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default)
        => MindFor(brain).RollbackCommitAsync(commitCid, ct);

    public PromotedSkillMeshBundle ExportPromotedSkillBundle(BrainId brain) => MindFor(brain).ExportSkillBundle();
    public ValueTask<int> ImportPromotedSkillBundleAsync(BrainId targetBrain, PromotedSkillMeshBundle bundle, CancellationToken ct = default)
        => MindFor(targetBrain).ImportSkillBundleAsync(bundle, ct);
    public JarvisReadinessScorecard GetReadinessScorecard(BrainId brain) => MindFor(brain).BuildReadinessScorecard();

    public static Dictionary<string, string> ExtractFlatJsonResultFields(string? resultJson)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(resultJson)) { return map; }
        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            FlattenJsonElement(doc.RootElement, string.Empty, map, depth: 0);
        }
        catch (JsonException)
        {
            return map;
        }

        return map;
    }

    public static string ResolveStepDataflowPlaceholders(string template, IReadOnlyList<Dictionary<string, string>> completedStepOutputs, bool escapeForJson)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains("{STEP_", StringComparison.Ordinal)) { return template; }
        var resolved = template;
        for (var prev = 0; prev < completedStepOutputs.Count; prev++)
        {
            foreach (var (propName, val) in completedStepOutputs[prev])
            {
                var token = $"{{STEP_{prev}_$.{propName}}}";
                if (!resolved.Contains(token, StringComparison.Ordinal)) { continue; }
                var repl = escapeForJson ? val.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) : val;
                resolved = resolved.Replace(token, repl, StringComparison.Ordinal);
            }
        }

        return resolved;
    }

    private static void FlattenJsonElement(JsonElement el, string prefix, Dictionary<string, string> map, int depth)
    {
        if (depth > 4) { return; }
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var prop in el.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}.{prop.Name}";
                    FlattenJsonElement(prop.Value, key, map, depth + 1);
                }
                break;
            case JsonValueKind.String when !string.IsNullOrEmpty(prefix):
                map[prefix] = el.GetString() ?? string.Empty;
                break;
            case JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False when !string.IsNullOrEmpty(prefix):
                map[prefix] = el.GetRawText();
                break;
        }
    }

    private static string NormalizeBrainId(BrainId brain) => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
