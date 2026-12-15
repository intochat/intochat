using System.Collections.Concurrent;
using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Infrastructure;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

/// <summary>
/// DDD Aggregate Root owning a single brain's associative <see cref="ResonanceArena"/> (<c>Graph B</c>),
/// learned <see cref="RuleExpression"/> skills, standing <c>-1.0f</c> inhibitory overrides, atomic <see cref="ZettelKnotRecord"/>s,
/// and episodic trace journal (<c>doc2 §2–4</c>, <c>doc3 §3.1</c>).
/// Hosted per-brain by <c>[Neuron("ai.resonance")]</c> (<c>ResonanceFieldNeuron</c>), serialized cleanly via a single async
/// turn gate so async repository I/O and synchronous CSR mutations never require scattered <c>lock(ctx.Arena)</c> blocks.
/// </summary>
internal sealed class BrainMindAggregate(
    BrainId brain,
    BrainMindRepository repository,
    SandboxedRuleExpressionEvaluator ruleEvaluator,
    ProcrustesCompassAligner aligner,
    TimeProvider clock,
    Action<ResonanceVizDelta>? onVizPublished = null)
{
    private const int MaxEpisodeWindow = 512;
    private static readonly TimeSpan VizMinInterval = TimeSpan.FromMilliseconds(150);

    private readonly SemaphoreSlim _turnGate = new(1, 1);
    private readonly List<CognitiveEpisodeTrace> _episodes = [];
    private readonly List<(string[] TriggerConcepts, string[] InhibitedRules, string RawText)> _overrideTriggers = [];
    private readonly ConcurrentDictionary<string, string> _promotedClusterSignatures = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ConsciousnessDagCommit> _commitsByCid = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, ZettelKnotRecord> _zettelsById = new(StringComparer.Ordinal);

    private int _hydrated;
    private long _system1FastPathHits;
    private long _system2Escalations;
    private long _rejectedPoisonedRules;
    private double _lastFastPathLatencyMs;
    private int _totalEpisodesRecorded;
    private long _lastVizUnixMs;
    private ResonanceVizDelta? _latestVizDelta;

    public string BrainKey { get; } = string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
    public ResonanceArena Arena { get; } = new();
    public ResonanceVizDelta? LatestVizDelta => _latestVizDelta;

    public IReadOnlyList<ZettelKnotRecord> GetRegisteredZettels()
        => [.. _zettelsById.Values.OrderByDescending(static z => z.QualityScore)];

    public async ValueTask EnsureHydratedAsync(CancellationToken ct = default)
    {
        if (Volatile.Read(ref _hydrated) == 1)
        {
            return;
        }

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_hydrated == 1)
            {
                return;
            }

            await repository.HydrateAggregateAsync(brain, this, ct).ConfigureAwait(false);
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var seededZettels = new List<(ZettelKnotRecord Zettel, float[] Vec)>();
            if (IntoChatSelfModelConstitution.SeedInMemoryIfMissing(
                    Arena,
                    nowMs,
                    (zettel, vec) =>
                    {
                        _zettelsById.TryAdd(zettel.KnotId, zettel);
                        seededZettels.Add((zettel, vec));
                    }) > 0)
            {
                foreach (var (zettel, vec) in seededZettels)
                {
                    await repository.PersistZettelObservationAsync(brain, Arena, zettel, zettel.Summary, vec, nowMs, ct).ConfigureAwait(false);
                }
            }

            Volatile.Write(ref _hydrated, 1);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<string> ObserveKnotAsync(KnotObservation observation, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentException.ThrowIfNullOrWhiteSpace(observation.PrimaryKnotId);
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var primaryId = observation.PrimaryKnotId.Trim();
            var tiedKnots = observation.TiedKnotIds
                .Where(static k => !string.IsNullOrWhiteSpace(k))
                .Select(static k => k.Trim())
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            _ = Arena.EnsureKnot(
                primaryId,
                observation.Modality == KnotModality.ToolBinding ? KnotKind.Rule : KnotKind.Sensory,
                hierarchyLevel: observation.Modality == KnotModality.StablePattern ? 1 : 0,
                timestampUnixMs: nowMs,
                modality: observation.Modality.ToString(),
                anchor: observation.EnvironmentAnchor);

            var allRayTargets = new List<string>(tiedKnots.Length + 2) { primaryId };
            allRayTargets.AddRange(tiedKnots);

            if (!string.IsNullOrWhiteSpace(observation.ContentCasSha256))
            {
                var shaPrefix = observation.ContentCasSha256.Length > 16
                    ? observation.ContentCasSha256[..16]
                    : observation.ContentCasSha256;
                var casId = $"cas:{shaPrefix}";
                _ = Arena.EnsureKnot(casId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: observation.ContentCasSha256);
                Arena.UpsertSynapse(primaryId, casId, 0.92f, bidirectional: true);
                allRayTargets.Add(casId);
            }

            var tieWeight = Math.Clamp(0.68f * observation.OutcomeScore, 0.20f, 0.96f);
            foreach (var tied in tiedKnots)
            {
                Arena.UpsertSynapse(tied, primaryId, tieWeight, bidirectional: true);
            }

            var ctxRay = new ContextKnot($"ctx:obs:{nowMs}:{primaryId.GetHashCode():x8}", nowMs, observation.Modality.ToString(), observation.EnvironmentAnchor);
            _ = Arena.BindContextRay(ctxRay, allRayTargets, rayWeight: 0.72f);

            var summaryBody = string.IsNullOrWhiteSpace(observation.Summary)
                ? $"[{primaryId}] ({observation.EnvironmentAnchor}) -> {string.Join(", ", tiedKnots)}"
                : observation.Summary.Trim();

            var zettel = new ZettelKnotRecord(
                primaryId,
                summaryBody,
                observation.Modality,
                observation.ContentCasSha256,
                observation.EnvironmentAnchor,
                tiedKnots,
                observation.OutcomeScore);
            _zettelsById[primaryId] = zettel;

            var vec = observation.Embedding is { Length: > 0 }
                ? (observation.Embedding.Length == aligner.TargetDimensions ? observation.Embedding : aligner.Project(null, observation.Embedding))
                : HybridMemoryEmbedder.LocalDeterministicEmbed(summaryBody);

            await repository.PersistZettelObservationAsync(brain, Arena, zettel, summaryBody, vec, nowMs, ct).ConfigureAwait(false);
            return primaryId;
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<int> InhibitKnotAsync(KnotInhibition inhibition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inhibition);
        ArgumentException.ThrowIfNullOrWhiteSpace(inhibition.TriggerKnotId);
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var triggerId = inhibition.TriggerKnotId.Trim();
            _ = Arena.EnsureKnot(triggerId, KnotKind.ContextRay, timestampUnixMs: nowMs, modality: "inhibition", anchor: inhibition.Reason ?? "inhibited");

            var count = 0;
            foreach (var retired in inhibition.RetiredKnotIds.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal))
            {
                Arena.InhibitNode(triggerId, retired.Trim(), inhibition.Weight);
                count++;
            }

            if (count > 0)
            {
                await repository.PersistInhibitionAsync(brain, Arena, triggerId, inhibition.RetiredKnotIds, inhibition.Weight, nowMs, ct).ConfigureAwait(false);
            }

            return count;
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(
        SkillSnapshot snapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var observation = ReactiveSkillGraphBridge.ProjectToObservation(snapshot, BrainKey);
        _ = await ObserveKnotAsync(observation, ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var skillId = ReactiveSkillGraphBridge.NormalizeSkillId(snapshot.SkillId);
            var skillKnotId = $"skill:{skillId}";

            if (!string.IsNullOrWhiteSpace(snapshot.FeatureText))
            {
                var featureKnot = $"feature:{skillId}";
                _ = Arena.EnsureKnot(featureKnot, KnotKind.Abstraction, hierarchyLevel: 2, modality: "gherkin_bdd", anchor: $"{skillId}.feature");
                Arena.UpsertSynapse(skillKnotId, featureKnot, 0.94f, bidirectional: true);
            }

            await repository.SaveCsrSnapshotAsync(brain, Arena, ct).ConfigureAwait(false);
            return _zettelsById[skillKnotId];
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<ResonanceWaveResult> ResonateAsync(
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        bool learnHebbian = true,
        int topKSpotlight = 8,
        ContextKnot? contextRay = null,
        bool forceVizPublish = false,
        CancellationToken ct = default)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ResonateCoreAsync(
                compassEmbeddings,
                lexicalQuery,
                extraSeeds,
                learnHebbian,
                topKSpotlight,
                contextRay,
                forceVizPublish,
                ct).ConfigureAwait(false);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(
        string utterance,
        IReadOnlyList<float[]> compassEmbeddings,
        ContextKnot? contextRay = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var conceptSeeds = ConceptTokenizer.ExtractSalientSeeds(Arena, _overrideTriggers, utterance);
            var utteranceConceptSet = conceptSeeds.Select(static s => s.KnotId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (extraSeeds is not null)
            {
                conceptSeeds.AddRange(extraSeeds);
            }

            var wave = await ResonateCoreAsync(
                compassEmbeddings,
                lexicalQuery: utterance,
                extraSeeds: conceptSeeds,
                learnHebbian: false,
                topKSpotlight: 10,
                contextRay: contextRay,
                forceVizPublish: true,
                ct: ct).ConfigureAwait(false);

            var candidates = EvaluateRuleCandidates(wave, utteranceConceptSet, conceptSeeds);
            if (candidates.Count == 0)
            {
                var (topoBlock, topoTools) = KnotTopologyProjector.ProjectSettledWave(Arena, _zettelsById, wave);
                sw.Stop();
                return new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], sw.Elapsed.TotalMilliseconds, wave, topoBlock, topoTools);
            }

            var ordered = candidates.OrderByDescending(static c => c.Activation * (0.5f + c.Cohesion)).ToArray();
            var frontierDict = wave.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);
            var topFallback = ordered[0];

            // Evaluate every resonant candidate passing G(W) cohesion in rank order (< 0.05 ms each in-memory):
            // ensures dense 15-50+ rule Graph B arenas never fail to reach a domain-specific rule when generic rules abstain!
            for (var idx = 0; idx < Math.Min(16, ordered.Length); idx++)
            {
                var (candidateRule, candAct, candCohesion, candInhib) = ordered[idx];
                if (candCohesion < BrainResonanceCoordinator.DefaultGateMinCohesion)
                {
                    continue;
                }

                var eval = await ruleEvaluator.EvaluateRuleInJailAsync(candidateRule, utterance, frontierDict, timeoutMs: 75, ct: ct).ConfigureAwait(false);
                if (!eval.Succeeded || eval.Abstained)
                {
                    continue;
                }

                // Check margin against next remaining candidate (if any) that could also match
                var nextAct = idx + 1 < ordered.Length ? ordered[idx + 1].Activation : 0f;
                var margin = idx + 1 < ordered.Length ? candAct - nextAct : candAct;
                if (idx + 1 < ordered.Length && margin < BrainResonanceCoordinator.DefaultGateRunnerUpMargin * 0.25f)
                {
                    // Verify whether the close runner-up ALSO matches without abstaining; if runner-up abstains, winner is unambiguous!
                    var runnerEval = await ruleEvaluator.EvaluateRuleInJailAsync(ordered[idx + 1].Rule, utterance, frontierDict, timeoutMs: 50, ct: ct).ConfigureAwait(false);
                    if (runnerEval.Succeeded && !runnerEval.Abstained && margin < BrainResonanceCoordinator.DefaultGateRunnerUpMargin)
                    {
                        break;
                    }
                }

                sw.Stop();
                var elapsedMs = sw.Elapsed.TotalMilliseconds;
                _lastFastPathLatencyMs = elapsedMs;
                Interlocked.Increment(ref _system1FastPathHits);
                _ = Arena.Propagate([(candidateRule.RuleId, 0.95f)], learnHebbian: true, computeFractalDimension: false);
                TryPublishVizDelta(wave, force: true);

                return new SystemOneGateDecision(
                    HitFastPath: true,
                    WinningPatternId: wave.Patterns.FirstOrDefault()?.PatternId,
                    WinningRuleId: candidateRule.RuleId,
                    PatternCohesion: candCohesion,
                    RunnerUpMargin: Math.Max(margin, candAct - nextAct),
                    NetInhibition: candInhib,
                    GroundedReplyText: eval.ResponseText ?? TrimJsonQuotes(eval.ResultValueJson),
                    PlannedCalls: eval.PlannedCalls,
                    ElapsedMilliseconds: elapsedMs,
                    Wave: wave);
            }

            var (fallbackBlock, fallbackTools) = KnotTopologyProjector.ProjectSettledWave(Arena, _zettelsById, wave);
            sw.Stop();
            return new SystemOneGateDecision(
                false,
                null,
                topFallback.Rule.RuleId,
                topFallback.Cohesion,
                ordered.Length > 1 ? topFallback.Activation - ordered[1].Activation : topFallback.Activation,
                topFallback.Inhibition,
                null,
                [],
                sw.Elapsed.TotalMilliseconds,
                wave,
                fallbackBlock,
                fallbackTools);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask RecordSystemTwoEpisodeAsync(
        string runId,
        string utterance,
        string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding,
        string modality,
        string environmentAnchor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(utterance))
        {
            return;
        }

        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            Interlocked.Increment(ref _system2Escalations);
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
            var alignedVec = canonicalEmbedding.Length == aligner.TargetDimensions
                ? canonicalEmbedding
                : aligner.Project(modelId: null, canonicalEmbedding);

            var contentCid = await repository.ComputeOrStoreCasAnchorAsync(brain, utterance, ct).ConfigureAwait(false);
            var concepts = ConceptTokenizer.ExtractKnotAndToolIds(utterance, toolCalls);
            concepts.Add(contentCid);

            await repository.PersistSensoryEpisodeAnchorsAsync(brain, runId, contentCid, utterance, replyText, concepts, toolCalls, alignedVec, nowMs, ct).ConfigureAwait(false);

            var contextRay = new ContextKnot($"ctx:{runId}:{nowMs}", nowMs, modality, environmentAnchor);
            _ = Arena.BindContextRay(contextRay, concepts, rayWeight: 0.70f);
            _ = Arena.Propagate(concepts.Select(static c => (c, 0.90f)).ToArray(), learnHebbian: true);

            var trace = new CognitiveEpisodeTrace(
                EpisodeId: runId,
                Utterance: utterance.Trim(),
                ReplyText: replyText?.Trim() ?? string.Empty,
                ToolCalls: toolCalls,
                ActiveKnotIds: [.. concepts],
                CanonicalEmbedding: alignedVec,
                TimestampUnixMs: nowMs);
            RecordEpisode(trace);

            await repository.PersistSettledEpisodeJournalAsync(brain, Arena, trace, ct).ConfigureAwait(false);

            // Continuous micro-consolidation: promote high-cohesion StablePatterns every 8 episodes without waiting for nightly sleep
            if (_totalEpisodesRecorded % 8 == 0)
            {
                _ = await ConsolidateToLongTermGraphCoreAsync(minPromotionCohesion: 0.35f, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(
        int minClusterEpisodes,
        Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer,
        IReadOnlyList<RuleExpression>? externalCandidateRules,
        CancellationToken ct = default)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var prunedEdges = Arena.CompactCsr(materializeDecay: true);
            await repository.CompactSlabIfSupportedAsync(brain, ct).ConfigureAwait(false);

            var episodes = _episodes.ToArray();
            var promotedRules = new List<RuleExpression>();
            var rejectedRules = 0;

            if (externalCandidateRules is not null)
            {
                foreach (var candidate in externalCandidateRules)
                {
                    var verified = await CounterfactualSkillInducer.VerifyCandidateCounterfactuallyAsync(
                        ruleEvaluator, candidate, episodes, positiveCluster: [], requirePositiveMatches: false, ct, Arena).ConfigureAwait(false);
                    if (verified.Passed)
                    {
                        var promoted = candidate with { CompiledSha256 = verified.CompiledSha256, VerificationScore = 1.0f };
                        Arena.RegisterRuleNode(promoted, Arena.ConsolidatedPatterns.FirstOrDefault()?.KnotIds ?? ["knot:root"]);
                        promotedRules.Add(promoted);
                    }
                    else
                    {
                        Interlocked.Increment(ref _rejectedPoisonedRules);
                        rejectedRules++;
                    }
                }
            }

            var groups = CounterfactualSkillInducer.GroupIntoCandidateClusters(episodes, minClusterEpisodes);
            var evaluatedCandidates = 0;
            foreach (var cluster in groups)
            {
                if (evaluatedCandidates >= 6)
                {
                    break;
                }

                var clusterSig = CounterfactualSkillInducer.ComputeClusterSignature(cluster);
                if (_promotedClusterSignatures.ContainsKey(clusterSig))
                {
                    continue;
                }

                var foils = episodes.Where(e => !cluster.Any(c => string.Equals(c.EpisodeId, e.EpisodeId, StringComparison.Ordinal))).Take(32).ToArray();
                var candidate = CounterfactualSkillInducer.SynthesizeRule(cluster, clusterSig, foils);
                if (candidate is null && optionalTeacherSynthesizer is not null)
                {
                    var teacherCSharp = await optionalTeacherSynthesizer(cluster, ct).ConfigureAwait(false);
                    if (!string.IsNullOrWhiteSpace(teacherCSharp))
                    {
                        candidate = new RuleExpression(
                            $"rule:L1:{clusterSig}",
                            teacherCSharp,
                            Seed: cluster.Count,
                            ContextBindings: new Dictionary<string, string>(StringComparer.Ordinal),
                            Score: 0.92f,
                            HierarchyLevel: 1);
                    }
                }

                if (candidate is null)
                {
                    _promotedClusterSignatures[clusterSig] = string.Empty;
                    continue;
                }

                evaluatedCandidates++;
                var verification = await CounterfactualSkillInducer.VerifyCandidateCounterfactuallyAsync(
                    ruleEvaluator, candidate, foils, cluster, requirePositiveMatches: true, ct, Arena).ConfigureAwait(false);
                if (!verification.Passed)
                {
                    _promotedClusterSignatures[clusterSig] = string.Empty;
                    Interlocked.Increment(ref _rejectedPoisonedRules);
                    rejectedRules++;
                    continue;
                }

                var finalRule = candidate with
                {
                    CompiledSha256 = verification.CompiledSha256,
                    VerificationScore = verification.Score,
                    HierarchyLevel = Math.Max(1, candidate.HierarchyLevel),
                };

                var anchorConcepts = finalRule.ContextBindings.TryGetValue("anchors", out var anchorCsv) && !string.IsNullOrWhiteSpace(anchorCsv)
                    ? anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(static a => $"knot:{a.ToLowerInvariant()}")
                        .ToArray()
                    : [];
                var clusterConcepts = cluster
                    .SelectMany(static c => c.ActiveKnotIds)
                    .Where(static id => !id.StartsWith("cas:", StringComparison.Ordinal))
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                var governedNodes = anchorConcepts
                    .Concat(clusterConcepts)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();

                Arena.RegisterRuleNode(finalRule, governedNodes);
                _promotedClusterSignatures[clusterSig] = finalRule.RuleId;
                promotedRules.Add(finalRule);
            }

            var promotedAbstractions = await ConsolidateToLongTermGraphCoreAsync(minPromotionCohesion: 0.35f, ct).ConfigureAwait(false);
            var parentCid = Arena.LastMerkleCommitCid;
            var csrBytes = Arena.ExportCsrBinary(parentCid);
            var commit = await repository.CommitMerkleSnapshotAsync(
                brain,
                BrainKey,
                csrBytes,
                parentCid,
                Arena.CurrentTick,
                Arena.NodeCount,
                Arena.TotalEdgeCount,
                promotedRules.Count,
                ct).ConfigureAwait(false);

            _commitsByCid[commit.CommitCid] = commit;
            Arena.LastMerkleCommitCid = commit.CommitCid;
            await repository.SaveCsrSnapshotAsync(brain, Arena, ct).ConfigureAwait(false);

            return new SleepConsolidationReport(
                PrunedSynapses: prunedEdges,
                PromotedAbstractions: promotedAbstractions,
                PromotedExecutableRules: promotedRules.Count,
                RejectedCandidateRules: rejectedRules,
                CommitCid: commit.CommitCid);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<int> ConsolidateToLongTermGraphAsync(float minPromotionCohesion, CancellationToken ct)
    {
        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await ConsolidateToLongTermGraphCoreAsync(minPromotionCohesion, ct).ConfigureAwait(false);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<bool> RollbackCommitAsync(string commitCid, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(commitCid) || !_commitsByCid.TryGetValue(commitCid, out var commit))
        {
            return false;
        }

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var rawCsr = await repository.TryAssembleMerkleCommitBytesAsync(commit, ct).ConfigureAwait(false);
            if (rawCsr is null)
            {
                return false;
            }

            Arena.HydrateFromCsrBinary(rawCsr);
            Arena.LastMerkleCommitCid = commitCid;
            await repository.SaveCsrSnapshotAsync(brain, Arena, ct).ConfigureAwait(false);
            return true;
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public PromotedSkillMeshBundle ExportSkillBundle()
    {
        var rules = Arena.Rules.Values
            .Where(static r => r.VerificationScore >= BrainResonanceCoordinator.DefaultGateMinVerificationScore)
            .Select(r => new PortableRuleDescriptor(
                r,
                [.. Arena.GetGovernedNodesForRule(r.RuleId).Where(static n => !n.StartsWith("cas:", StringComparison.Ordinal) && !n.StartsWith("ctx:", StringComparison.Ordinal))]))
            .ToArray();
        return new PromotedSkillMeshBundle(BrainKey, clock.GetUtcNow().ToUnixTimeMilliseconds(), rules);
    }

    public async ValueTask<int> ImportSkillBundleAsync(PromotedSkillMeshBundle bundle, CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(false);
        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var imported = 0;
            foreach (var item in bundle.Rules)
            {
                var (valid, sha, _) = await ruleEvaluator.ValidateAndCompileAsync(item.Rule, ct).ConfigureAwait(false);
                if (!valid)
                {
                    Interlocked.Increment(ref _rejectedPoisonedRules);
                    continue;
                }

                Arena.RegisterRuleNode(item.Rule with { CompiledSha256 = sha }, item.KnotAnchors);
                imported++;
            }

            if (imported > 0)
            {
                await repository.SaveCsrSnapshotAsync(brain, Arena, ct).ConfigureAwait(false);
            }

            return imported;
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public JarvisReadinessScorecard BuildReadinessScorecard()
    {
        var s1 = Interlocked.Read(ref _system1FastPathHits);
        var s2 = Interlocked.Read(ref _system2Escalations);
        var totalTurns = s1 + s2;
        var offloadPct = totalTurns == 0 ? 0.0 : 100.0 * s1 / totalTurns;

        var nodeCount = Arena.NodeCount;
        var edgeCount = Arena.TotalEdgeCount;
        var patternCount = Arena.ConsolidatedPatterns.Count;
        var ruleCount = Arena.Rules.Count;
        var fractalDim = nodeCount <= 512 ? Arena.ComputeBoxCountingFractalDimension() : Arena.EstimateSampledFractalDimension();
        var csrBytes = (nodeCount * 36) + (edgeCount * 16) + (ruleCount * 256);
        var epCount = Math.Max(1, _totalEpisodesRecorded);

        return new JarvisReadinessScorecard(
            BrainId: BrainKey,
            CurrentTick: Arena.CurrentTick,
            KnotCount: nodeCount,
            EdgeCount: edgeCount,
            ConsolidatedPatternCount: patternCount,
            PromotedRuleCount: ruleCount,
            RejectedPoisonedRuleCount: (int)Interlocked.Read(ref _rejectedPoisonedRules),
            System1FastPathHits: s1,
            System2TeacherEscalations: s2,
            System1OffloadPercent: offloadPct,
            FractalDimension: fractalDim,
            LastFastPathLatencyMs: _lastFastPathLatencyMs,
            HeadMerkleCommitCid: Arena.LastMerkleCommitCid,
            BytesPerEpisodeCompressionRatio: (double)csrBytes / epCount);
    }

    internal void RebuildPromotedSignaturesFromArena()
    {
        foreach (var ruleId in Arena.Rules.Keys)
        {
            var lastColon = ruleId.LastIndexOf(':');
            if (lastColon > 0 && lastColon + 1 < ruleId.Length)
            {
                _promotedClusterSignatures[ruleId[(lastColon + 1)..]] = ruleId;
            }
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
        if (!wireEdges)
        {
            return;
        }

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
        if (_episodes.Count >= MaxEpisodeWindow)
        {
            _episodes.RemoveAt(0);
        }

        _episodes.Add(trace);
    }

    private async ValueTask<ResonanceWaveResult> ResonateCoreAsync(
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        bool learnHebbian,
        int topKSpotlight,
        ContextKnot? contextRay,
        bool forceVizPublish,
        CancellationToken ct)
    {
        var centroid = ResonanceArena.ComputeParallelCentroid(compassEmbeddings, targetDimensions: 0, aligner: aligner);
        var seeds = new List<(string NodeId, float Activation)>();

        var hits = await repository.SearchSpotlightAsync(brain, centroid, lexicalQuery, topKSpotlight, ct).ConfigureAwait(false);
        foreach (var h in hits)
        {
            seeds.Add((h.EntryId, (float)Math.Clamp(h.Score, 0.25, 1.0)));
        }

        if (extraSeeds is not null)
        {
            seeds.AddRange(extraSeeds);
        }

        if (learnHebbian && contextRay is not null && seeds.Count > 0)
        {
            _ = Arena.BindContextRay(contextRay, seeds.Select(static s => s.NodeId).Distinct(StringComparer.Ordinal), rayWeight: 0.68f);
            seeds.Add((contextRay.ContextId, 0.90f));
        }

        var wave = Arena.Propagate(seeds, learnHebbian, computeFractalDimension: learnHebbian);
        TryPublishVizDelta(wave, force: forceVizPublish);
        return wave;
    }

    private List<(RuleExpression Rule, float Activation, float Cohesion, float Inhibition)> EvaluateRuleCandidates(
        ResonanceWaveResult wave,
        HashSet<string> utteranceConceptSet,
        IReadOnlyList<(string KnotId, float Activation)>? directSeeds = null)
    {
        var candidates = new List<(RuleExpression, float, float, float)>();
        var activeMap = wave.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);

        foreach (var rule in Arena.Rules.Values)
        {
            if (rule.VerificationScore < BrainResonanceCoordinator.DefaultGateMinVerificationScore)
            {
                continue;
            }

            var netInhibition = Arena.ComputeNetInhibition(rule.RuleId, wave.ActiveKnots);
            if (directSeeds is { Count: > 0 })
            {
                netInhibition = Math.Min(netInhibition, Arena.ComputeNetInhibition(rule.RuleId, directSeeds));
            }
            if (_overrideTriggers.Any(ov =>
                    ov.InhibitedRules.Contains(rule.RuleId, StringComparer.Ordinal)
                    && ov.TriggerConcepts.Any(utteranceConceptSet.Contains)))
            {
                netInhibition = Math.Min(netInhibition, -1.0f);
            }

            if (netInhibition <= -0.15f)
            {
                continue;
            }

            activeMap.TryGetValue(rule.RuleId, out var directAct);
            var governed = Arena.GetGovernedNodesForRule(rule.RuleId);
            var activeGovCount = 0;
            var govSum = 0f;
            foreach (var g in governed)
            {
                if (activeMap.TryGetValue(g, out var gAct) && gAct > 0f)
                {
                    govSum += gAct;
                    activeGovCount++;
                }
            }

            var anchorMatches = 0;
            var totalAnchors = 0;
            if (rule.ContextBindings is not null
                && rule.ContextBindings.TryGetValue("anchors", out var anchorCsv)
                && !string.IsNullOrWhiteSpace(anchorCsv))
            {
                foreach (var a in anchorCsv.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    totalAnchors++;
                    if (utteranceConceptSet.Contains($"knot:{a}"))
                    {
                        anchorMatches++;
                    }
                }
            }

            var anchorSpecificityBonus = totalAnchors == 0 ? 0f : 0.22f * ((float)anchorMatches / totalAnchors);
            var govMeanAll = governed.Count == 0 ? 0f : govSum / governed.Count;
            var govPeakTriggered = activeGovCount == 0
                ? 0f
                : govSum / activeGovCount * MathF.Min(1f, 0.65f + (0.35f * activeGovCount / Math.Max(1, governed.Count)));
            var govHits = Math.Max(govMeanAll, govPeakTriggered);
            var effectiveAct = Math.Min(1.25f, Math.Max(directAct, govHits) + anchorSpecificityBonus) + netInhibition;
            if (effectiveAct < Arena.Parameters.ActivationThreshold)
            {
                continue;
            }

            var matchingPattern = wave.Patterns.FirstOrDefault(p => p.KnotIds.Contains(rule.RuleId, StringComparer.Ordinal))
                ?? wave.Patterns.OrderByDescending(static p => p.InternalCohesion).FirstOrDefault();
            var cohesion = Math.Max(matchingPattern?.InternalCohesion ?? 0f, govHits);
            candidates.Add((rule, effectiveAct, cohesion, netInhibition));
        }

        return candidates;
    }

    private async ValueTask<int> ConsolidateToLongTermGraphCoreAsync(float minPromotionCohesion, CancellationToken ct)
    {
        var nodes = new List<GraphNodeRecord>();
        var edges = new List<GraphEdgeRecord>();
        var promotedCount = 0;
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();

        foreach (var pattern in Arena.ConsolidatedPatterns.ToArray())
        {
            if (pattern.InternalCohesion >= minPromotionCohesion && pattern.HierarchyLevel == 0)
            {
                var promotedId = Arena.PromotePatternToHigherLevel(pattern);
                nodes.Add(new GraphNodeRecord(
                    promotedId,
                    ["Abstraction"],
                    new Dictionary<string, object?>(StringComparer.Ordinal)
                    {
                        ["patternId"] = pattern.PatternId,
                        ["level"] = pattern.HierarchyLevel + 1,
                        ["cohesion"] = (double)pattern.InternalCohesion,
                    }));
                promotedCount++;
            }
        }

        foreach (var (from, to, weight, coAct) in Arena.SnapshotEdges(maxEdges: 65536))
        {
            if (MathF.Abs(weight) < 0.05f)
            {
                continue;
            }

            edges.Add(new GraphEdgeRecord(
                from,
                to,
                weight < 0f ? "INHIBITS" : "RESONATES_WITH",
                weight,
                nowMs,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["coActivations"] = coAct }));
        }

        await repository.UpsertLongTermGraphAsync(brain, nodes, edges, ct).ConfigureAwait(false);
        return promotedCount;
    }

    private void TryPublishVizDelta(ResonanceWaveResult wave, bool force)
    {
        var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();
        if (!force && nowMs - _lastVizUnixMs < (long)VizMinInterval.TotalMilliseconds && _lastVizUnixMs != 0L)
        {
            return;
        }

        _lastVizUnixMs = nowMs;
        var rawEdges = Arena.SnapshotEdges(maxEdges: 1024);
        var activeIds = wave.ActiveKnots.Select(static k => k.KnotId).ToHashSet(StringComparer.Ordinal);
        var edges = rawEdges
            .OrderByDescending(e => (e.Weight < 0f ? 2 : 0) + (activeIds.Contains(e.FromId) ? 1 : 0) + (activeIds.Contains(e.ToId) ? 1 : 0))
            .Take(256)
            .ToArray();
        var ruleCount = Arena.Rules.Count;
        var s1 = Interlocked.Read(ref _system1FastPathHits);
        var s2 = Interlocked.Read(ref _system2Escalations);
        var offloadRatio = (s1 + s2) == 0 ? 0.0 : (double)s1 / (s1 + s2);

        var delta = new ResonanceVizDelta(
            BrainKey,
            wave.Tick,
            wave.ActiveRatio,
            wave.FractalDimension,
            [.. wave.ActiveKnots.Select(n => (n.KnotId, n.Activation, Arena.TryGetKnotSlot(n.KnotId, out var slot) ? slot.HierarchyLevel : 0))],
            edges,
            wave.Patterns,
            nowMs,
            System1OffloadRatio: offloadRatio,
            PromotedRuleCount: ruleCount);
        _latestVizDelta = delta;
        onVizPublished?.Invoke(delta);
    }

    private static string? TrimJsonQuotes(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
        {
            return raw;
        }

        return raw.Length >= 2 && raw[0] == '"' && raw[^1] == '"'
            ? raw[1..^1].Replace("\\\"", "\"", StringComparison.Ordinal)
            : raw;
    }
}
