using System.Collections.Concurrent;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Prompts;
using IntoChat.OS.Modules.AI.Resonance.Infrastructure;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal sealed class BrainMindAggregate(
    BrainId brain,
    BrainMindRepository repository,
    SandboxedRuleExpressionEvaluator ruleEvaluator,
    ProcrustesCompassAligner aligner,
    TimeProvider clock,
    Action<ResonanceVizDelta>? onVizPublished = null)
{
    private const int MaxEpisodeWindow = 512;

    private readonly List<CognitiveEpisodeTrace> _episodes = [];
    private readonly List<(string[] TriggerConcepts, string[] InhibitedRules, string RawText)> _overrideTriggers = [];
    private readonly ConcurrentDictionary<string, string> _promotedClusterSignatures = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConsciousnessDagCommit> _commitsByCid = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ZettelKnotRecord> _zettelsById = new(StringComparer.Ordinal);

    private readonly SemaphoreSlim _hydrateGate = new(1, 1);
    private volatile bool _hydrated;
    private long _system1FastPathHits;
    private long _system2Escalations;
    private long _rejectedPoisonedRules;
    private double _lastFastPathLatencyMs;
    private int _totalEpisodesRecorded;
    private long _lastVizUnixMs;

    public BrainId Brain => brain;
    public string BrainKey { get; } = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
    public ResonanceArena Arena { get; } = new();
    public ResonanceVizDelta? LatestVizDelta { get; private set; }

    internal BrainMindRepository Repository => repository;
    internal SandboxedRuleExpressionEvaluator RuleEvaluator => ruleEvaluator;
    internal ProcrustesCompassAligner Aligner => aligner;
    internal TimeProvider Clock => clock;
    internal ConcurrentDictionary<string, ZettelKnotRecord> ZettelsById => _zettelsById;
    internal ConcurrentDictionary<string, ConsciousnessDagCommit> CommitsByCid => _commitsByCid;
    internal IReadOnlyList<(string[] TriggerConcepts, string[] InhibitedRules, string RawText)> OverrideTriggers => _overrideTriggers;
    internal IReadOnlyList<CognitiveEpisodeTrace> Episodes => _episodes;
    internal int TotalEpisodesRecorded => _totalEpisodesRecorded;

    public IReadOnlyList<ZettelKnotRecord> GetRegisteredZettels()
        => [.. _zettelsById.Values.OrderByDescending(static z => z.QualityScore)];

    public MindReadSummary BuildReadSummary()
        => new(
            Arena.PendingDeltaEdgeCount,
            [.. Arena.Rules.Keys.OrderBy(static k => k, StringComparer.Ordinal)],
            Arena.NodeCount,
            Arena.TotalEdgeCount);

    public async ValueTask EnsureHydratedAsync(CancellationToken ct = default)
    {
        if (_hydrated) { return; }
        await _hydrateGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_hydrated) { return; }
            await repository.HydrateAggregateAsync(brain, this, ct).ConfigureAwait(false);
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var seededZettels = new List<(ZettelKnotRecord Zettel, float[] Vec)>();
            if (IntoChatSelfModelConstitution.SeedInMemoryIfMissing(Arena, nowMs, (z, v) => { _zettelsById.TryAdd(z.KnotId, z); seededZettels.Add((z, v)); }) > 0)
            {
                foreach (var (zettel, vec) in seededZettels)
                {
                    await repository.PersistZettelObservationAsync(brain, Arena, zettel, zettel.Summary, vec, nowMs, ct).ConfigureAwait(false);
                }
            }

            _hydrated = true;
        }
        finally
        {
            _hydrateGate.Release();
        }
    }

    public ValueTask<string> ObserveKnotAsync(KnotObservation observation, CancellationToken ct = default)
        => BrainMindObservationService.ObserveKnotAsync(this, observation, ct);

    public ValueTask<int> InhibitKnotAsync(KnotInhibition inhibition, CancellationToken ct = default)
        => BrainMindObservationService.InhibitKnotAsync(this, inhibition, ct);

    public ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(SkillSnapshot snapshot, CancellationToken ct = default)
        => BrainMindObservationService.IngestReactiveSkillAsync(this, snapshot, ct);

    public ValueTask<ResonanceWaveResult> ResonateAsync(
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        bool learnHebbian = true,
        int topKSpotlight = 8,
        ContextKnot? contextRay = null,
        bool forceVizPublish = false,
        CancellationToken ct = default)
        => BrainMindRuleEvaluator.ResonateAsync(this, compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay, forceVizPublish, ct);

    public ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(
        string utterance,
        IReadOnlyList<float[]> compassEmbeddings,
        ContextKnot? contextRay = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        CancellationToken ct = default)
        => BrainMindRuleEvaluator.TryResolveSystemOneTurnAsync(this, utterance, compassEmbeddings, contextRay, extraSeeds, ct);

    public ValueTask RecordSystemTwoEpisodeAsync(
        string runId,
        string utterance,
        string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding,
        string modality,
        string environmentAnchor,
        CancellationToken ct = default)
        => BrainMindObservationService.RecordSystemTwoEpisodeAsync(this, runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct);

    public ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(
        int minClusterEpisodes,
        Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer,
        IReadOnlyList<RuleExpression>? externalCandidateRules,
        CancellationToken ct = default)
        => BrainMindConsolidationEngine.RunSleepConsolidationAsync(this, minClusterEpisodes, optionalTeacherSynthesizer, externalCandidateRules, ct);

    public ValueTask<int> ConsolidateToLongTermGraphAsync(float minPromotionCohesion, CancellationToken ct)
        => BrainMindConsolidationEngine.ConsolidateToLongTermGraphAsync(this, minPromotionCohesion, ct);

    public ValueTask<bool> RollbackCommitAsync(string commitCid, CancellationToken ct)
        => BrainMindConsolidationEngine.RollbackCommitAsync(this, commitCid, ct);

    public PromotedSkillMeshBundle ExportSkillBundle() => BrainMindScorecardProjector.ExportSkillBundle(this);

    public ValueTask<int> ImportSkillBundleAsync(PromotedSkillMeshBundle bundle, CancellationToken ct)
        => BrainMindConsolidationEngine.ImportSkillBundleAsync(this, bundle, ct);

    public JarvisReadinessScorecard BuildReadinessScorecard()
        => BrainMindScorecardProjector.BuildReadinessScorecard(
            this,
            Interlocked.Read(ref _system1FastPathHits),
            Interlocked.Read(ref _system2Escalations),
            Interlocked.Read(ref _rejectedPoisonedRules),
            _lastFastPathLatencyMs,
            _totalEpisodesRecorded);

    internal void MarkFastPathHit(double elapsedMs)
    {
        _lastFastPathLatencyMs = elapsedMs;
        Interlocked.Increment(ref _system1FastPathHits);
    }

    internal void MarkSystemTwoEscalation() => Interlocked.Increment(ref _system2Escalations);

    internal void MarkRejectedPoisonedRule() => Interlocked.Increment(ref _rejectedPoisonedRules);

    internal void RebuildPromotedSignaturesFromArena()
    {
        foreach (var ruleId in Arena.Rules.Keys)
        {
            var lastColon = ruleId.LastIndexOf(':');
            if (lastColon > 0 && lastColon + 1 < ruleId.Length) { _promotedClusterSignatures[ruleId[(lastColon + 1)..]] = ruleId; }
        }
    }

    internal void HydrateWorkingEdges(IReadOnlyList<GraphEdgeRecord> edges)
    {
        foreach (var e in edges)
        {
            if (string.Equals(e.RelationshipType, "INHIBITS", StringComparison.OrdinalIgnoreCase) || e.Weight < 0f)
            {
                Arena.InhibitNode(e.FromNodeId, e.ToNodeId, e.Weight < 0f ? e.Weight : -1.0f);
            }
            else
            {
                Arena.UpsertSynapse(e.FromNodeId, e.ToNodeId, e.Weight, bidirectional: false);
            }
        }

        _ = Arena.CompactCsr(materializeDecay: false);
    }

    internal void RestoreZettel(ZettelKnotRecord zettel) => _zettelsById[zettel.KnotId] = zettel;

    internal void RestoreCommit(ConsciousnessDagCommit commit) => _commitsByCid[commit.CommitCid] = commit;

    internal void RestoreOverride(string overrideId, string[] triggers, string[] inhibited, string rawText, long ts, bool wireEdges)
    {
        _overrideTriggers.Add((triggers, inhibited, rawText));
        if (!wireEdges) { return; }
        _ = Arena.EnsureKnot(overrideId, KnotKind.ContextRay, timestampUnixMs: ts, modality: "override", anchor: rawText);
        foreach (var trig in triggers)
        {
            _ = Arena.EnsureKnot(trig, KnotKind.Sensory);
            Arena.UpsertSynapse(trig, overrideId, 0.95f);
            foreach (var target in inhibited)
            {
                Arena.InhibitNode(trig, target, -1.0f);
                Arena.InhibitNode(overrideId, target, -1.0f);
            }
        }
    }

    internal void RecordEpisode(CognitiveEpisodeTrace trace)
    {
        _totalEpisodesRecorded++;
        if (_episodes.Count >= MaxEpisodeWindow) { _episodes.RemoveAt(0); }
        _episodes.Add(trace);
    }

    internal void TryPublishVizDelta(ResonanceWaveResult wave, bool force)
    {
        if (BrainMindScorecardProjector.TryBuildVizDelta(this, wave, Interlocked.Read(ref _system1FastPathHits), Interlocked.Read(ref _system2Escalations), ref _lastVizUnixMs, force) is not { } delta) { return; }
        LatestVizDelta = delta;
        onVizPublished?.Invoke(delta);
    }
}
