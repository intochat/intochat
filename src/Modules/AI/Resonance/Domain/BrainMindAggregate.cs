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
/// learned <see cref="RuleExpression"/> skills, standing <c>-1.0f</c> inhibitory overrides, <see cref="EngineeringPlaybook"/>s,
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
    private readonly ConcurrentDictionary<string, EngineeringPlaybook> _playbooksById = new(StringComparer.Ordinal);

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

    public IReadOnlyList<EngineeringPlaybook> GetRegisteredPlaybooks()
        => [.. _playbooksById.Values.OrderByDescending(static p => p.QualityScore)];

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
            Volatile.Write(ref _hydrated, 1);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask RegisterPlaybookAsync(
        EngineeringPlaybook playbook,
        float[]? embedding = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(playbook);
        ArgumentException.ThrowIfNullOrWhiteSpace(playbook.PlaybookId);
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var nodeId = playbook.PlaybookId.StartsWith("playbook:", StringComparison.Ordinal)
                ? playbook.PlaybookId
                : $"playbook:{playbook.PlaybookId}";
            var normalized = playbook with { PlaybookId = nodeId };

            if (_playbooksById.TryGetValue(nodeId, out var existing) && existing.QualityScore > normalized.QualityScore)
            {
                return;
            }

            _playbooksById[nodeId] = normalized;
            var conceptNodes = normalized.TriggerConcepts
                .Where(static c => !string.IsNullOrWhiteSpace(c))
                .Select(static c => c.StartsWith("concept:", StringComparison.Ordinal) ? c : $"concept:{c.Trim().ToLowerInvariant()}")
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var toolNodes = normalized.OrderedToolRecipe
                .Where(static t => !string.IsNullOrWhiteSpace(t))
                .Select(static t => $"tool:{t.Trim()}")
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            foreach (var c in conceptNodes)
            {
                Arena.UpsertSynapse(c, nodeId, Math.Clamp(0.68f * normalized.QualityScore, 0.25f, 0.96f), bidirectional: true);
            }

            foreach (var t in toolNodes)
            {
                Arena.UpsertSynapse(nodeId, t, 0.72f, bidirectional: false);
            }

            var summaryBody = $"[EngineeringPlaybook] {normalized.Title} | Triggers: {string.Join(", ", normalized.TriggerConcepts)} | Tools: {string.Join(" -> ", normalized.OrderedToolRecipe)} | Files: {string.Join(", ", normalized.TargetFilesAndArtifacts)} | Laws: {string.Join("; ", normalized.StandingConstraints)}";
            var vec = embedding is { Length: > 0 }
                ? (embedding.Length == aligner.TargetDimensions ? embedding : aligner.Project(null, embedding))
                : HybridMemoryEmbedder.LocalDeterministicEmbed(summaryBody);
            var nowMs = clock.GetUtcNow().ToUnixTimeMilliseconds();

            await repository.PersistPlaybookAsync(brain, Arena, normalized, conceptNodes, toolNodes, summaryBody, vec, nowMs, ct).ConfigureAwait(false);
        }
        finally
        {
            _turnGate.Release();
        }
    }

    public async ValueTask<EngineeringPlaybook> IngestReactiveSkillAsync(
        SkillSnapshot snapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var playbook = ReactiveSkillGraphBridge.ProjectToPlaybook(snapshot, BrainKey);
        await RegisterPlaybookAsync(playbook, embedding: null, ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var skillId = ReactiveSkillGraphBridge.NormalizeSkillId(snapshot.SkillId);
            var skillNodeId = $"skill:{skillId}";
            _ = Arena.EnsureNode(skillNodeId, ResonanceNodeKind.Rule, hierarchyLevel: 2, modality: "csharp_skill", anchor: snapshot.Sha256);
            Arena.UpsertSynapse(playbook.PlaybookId, skillNodeId, 0.92f, bidirectional: true);

            foreach (var sig in snapshot.SubscribedSignals ?? [])
            {
                if (!string.IsNullOrWhiteSpace(sig))
                {
                    var sigNode = $"signal:{sig.Trim().ToLowerInvariant()}";
                    _ = Arena.EnsureNode(sigNode, ResonanceNodeKind.Concept, hierarchyLevel: 1, modality: "signal", anchor: sig);
                    Arena.UpsertSynapse(sigNode, skillNodeId, 0.90f, bidirectional: true);
                    Arena.UpsertSynapse(sigNode, playbook.PlaybookId, 0.84f, bidirectional: true);
                }
            }

            if (!string.IsNullOrWhiteSpace(snapshot.FeatureText))
            {
                var featureNode = $"feature:{skillId}";
                _ = Arena.EnsureNode(featureNode, ResonanceNodeKind.Abstraction, hierarchyLevel: 2, modality: "gherkin_bdd", anchor: $"{skillId}.feature");
                Arena.UpsertSynapse(skillNodeId, featureNode, 0.94f, bidirectional: true);
                Arena.UpsertSynapse("concept:feature", featureNode, 0.80f, bidirectional: true);
            }

            await repository.SaveCsrSnapshotAsync(brain, Arena, ct).ConfigureAwait(false);
        }
        finally
        {
            _turnGate.Release();
        }

        return playbook;
    }

    public async ValueTask<ResonanceWaveResult> ResonateAsync(
        IReadOnlyList<float[]> compassEmbeddings,
        string? lexicalQuery = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        bool learnHebbian = true,
        int topKSpotlight = 8,
        ContextNode? contextRay = null,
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
        ContextNode? contextRay = null,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await EnsureHydratedAsync(ct).ConfigureAwait(false);

        await _turnGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var conceptSeeds = ConceptTokenizer.ExtractSalientSeeds(Arena, _overrideTriggers, utterance);
            var utteranceConceptSet = conceptSeeds.Select(static s => s.NodeId).ToHashSet(StringComparer.OrdinalIgnoreCase);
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

            var candidates = EvaluateRuleCandidates(wave, utteranceConceptSet);
            if (candidates.Count == 0)
            {
                var (pbBlock, pbTools) = EngineeringPlaybookCatalog.ResolveResonantContext(_playbooksById.Values, wave, utterance);
                sw.Stop();
                return new SystemOneGateDecision(false, null, null, 0f, 0f, 0f, null, [], sw.Elapsed.TotalMilliseconds, wave, pbBlock, pbTools);
            }

            var ordered = candidates.OrderByDescending(static c => c.Activation * (0.5f + c.Cohesion)).ToArray();
            var frontierDict = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);
            var topFallback = ordered[0];

            // Evaluate top-ranked resonant candidates (up to 4) whose cohesion passes G(W):
            // when candidate[0] abstains on slot/anchor specificity in a 15+-rule Graph B, candidate[1]..[3] gets evaluated
            // provided its own activation clears the next non-abstaining runner-up by DefaultGateRunnerUpMargin!
            for (var idx = 0; idx < Math.Min(4, ordered.Length); idx++)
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

            var (fallbackPbBlock, fallbackPbTools) = EngineeringPlaybookCatalog.ResolveResonantContext(_playbooksById.Values, wave, utterance);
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
                fallbackPbBlock,
                fallbackPbTools);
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
            var concepts = ConceptTokenizer.ExtractConceptAndToolNodeIds(utterance, toolCalls);
            concepts.Add(contentCid);

            await repository.PersistSensoryEpisodeAnchorsAsync(brain, runId, contentCid, utterance, replyText, concepts, toolCalls, alignedVec, nowMs, ct).ConfigureAwait(false);

            if (ConceptTokenizer.IsExplicitUserOverride(utterance))
            {
                await ApplyImmediateInhibitoryOverrideCoreAsync(utterance, alignedVec, nowMs, ct).ConfigureAwait(false);
                return;
            }

            var contextRay = new ContextNode($"ctx:{runId}:{nowMs}", nowMs, modality, environmentAnchor);
            _ = Arena.BindContextRay(contextRay, concepts, rayWeight: 0.70f);
            _ = Arena.Propagate(concepts.Select(static c => (c, 0.90f)).ToArray(), learnHebbian: true);

            var trace = new CognitiveEpisodeTrace(
                EpisodeId: runId,
                Utterance: utterance.Trim(),
                ReplyText: replyText?.Trim() ?? string.Empty,
                ToolCalls: toolCalls,
                ActiveConceptIds: [.. concepts],
                CanonicalEmbedding: alignedVec,
                TimestampUnixMs: nowMs);
            RecordEpisode(trace);

            await repository.PersistSettledEpisodeJournalAsync(brain, Arena, trace, ct).ConfigureAwait(false);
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
                        ruleEvaluator, candidate, episodes, positiveCluster: [], requirePositiveMatches: false, ct).ConfigureAwait(false);
                    if (verified.Passed)
                    {
                        var promoted = candidate with { CompiledSha256 = verified.CompiledSha256, VerificationScore = 1.0f };
                        Arena.RegisterRuleNode(promoted, Arena.ConsolidatedPatterns.FirstOrDefault()?.NodeIds ?? ["concept:root"]);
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
            foreach (var cluster in groups)
            {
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
                    continue;
                }

                var verification = await CounterfactualSkillInducer.VerifyCandidateCounterfactuallyAsync(
                    ruleEvaluator, candidate, foils, cluster, requirePositiveMatches: true, ct).ConfigureAwait(false);
                if (!verification.Passed)
                {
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
                        .Select(static a => $"concept:{a.ToLowerInvariant()}")
                        .ToArray()
                    : [];
                var clusterConcepts = cluster
                    .SelectMany(static c => c.ActiveConceptIds)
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

                Arena.RegisterRuleNode(item.Rule with { CompiledSha256 = sha }, item.ConceptAnchors);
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
            NodeCount: nodeCount,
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

    internal void RestorePlaybook(EngineeringPlaybook pb) => _playbooksById[pb.PlaybookId] = pb;

    internal void RestoreCommit(ConsciousnessDagCommit commit) => _commitsByCid[commit.CommitCid] = commit;

    internal void RestoreOverride(string overrideId, string[] triggers, string[] inhibited, string rawText, long ts, bool wireEdges)
    {
        _overrideTriggers.Add((triggers, inhibited, rawText));
        if (!wireEdges)
        {
            return;
        }

        _ = Arena.EnsureNode(overrideId, ResonanceNodeKind.ContextRay, timestampUnixMs: ts, modality: "override", anchor: rawText);
        foreach (var trig in triggers)
        {
            _ = Arena.EnsureNode(trig, ResonanceNodeKind.Concept);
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
        ContextNode? contextRay,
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

        if (contextRay is not null && seeds.Count > 0)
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
        HashSet<string> utteranceConceptSet)
    {
        var candidates = new List<(RuleExpression, float, float, float)>();
        var activeMap = wave.ActiveNodes.ToDictionary(static n => n.NodeId, static n => n.Activation, StringComparer.Ordinal);

        foreach (var rule in Arena.Rules.Values)
        {
            if (rule.VerificationScore < BrainResonanceCoordinator.DefaultGateMinVerificationScore)
            {
                continue;
            }

            var netInhibition = Arena.ComputeNetInhibition(rule.RuleId, wave.ActiveNodes);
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
                    if (utteranceConceptSet.Contains($"concept:{a}"))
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

            var matchingPattern = wave.Patterns.FirstOrDefault(p => p.NodeIds.Contains(rule.RuleId, StringComparer.Ordinal))
                ?? wave.Patterns.OrderByDescending(static p => p.InternalCohesion).FirstOrDefault();
            var cohesion = Math.Max(matchingPattern?.InternalCohesion ?? 0f, govHits);
            candidates.Add((rule, effectiveAct, cohesion, netInhibition));
        }

        return candidates;
    }

    private async ValueTask ApplyImmediateInhibitoryOverrideCoreAsync(
        string overrideUtterance,
        float[] overrideEmbedding,
        long nowMs,
        CancellationToken ct)
    {
        var tokens = ConceptTokenizer.ExtractKeywords(overrideUtterance);
        var overrideCtxId = $"override:{nowMs}";
        var inhibitedTargets = new List<string>();

        _ = Arena.EnsureNode(overrideCtxId, ResonanceNodeKind.ContextRay, timestampUnixMs: nowMs, modality: "override", anchor: overrideUtterance);
        foreach (var (ruleId, rule) in Arena.Rules)
        {
            var governed = Arena.GetGovernedNodesForRule(ruleId);
            if (governed.Any(g => tokens.Any(t => g.Contains(t, StringComparison.OrdinalIgnoreCase)))
                || tokens.Any(t => rule.CSharpExpressionSource.Contains(t, StringComparison.OrdinalIgnoreCase)))
            {
                inhibitedTargets.Add(ruleId);
            }
        }

        if (inhibitedTargets.Count == 0 && Arena.Rules.Count > 0)
        {
            inhibitedTargets.AddRange(Arena.Rules.Keys);
        }

        var specificConditions = tokens.Where(static t => !ConceptTokenizer.IsGenericOverrideVerb(t)).ToArray();
        var governedConcepts = inhibitedTargets.SelectMany(Arena.GetGovernedNodesForRule).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var novelConditionQualifiers = specificConditions.Where(t => !governedConcepts.Contains($"concept:{t}")).ToArray();
        var effectiveConditions = novelConditionQualifiers.Length > 0 ? novelConditionQualifiers : specificConditions;
        var triggerConcepts = effectiveConditions.Length > 0
            ? effectiveConditions.Select(static t => $"concept:{t}").ToArray()
            : ["concept:global_override"];

        foreach (var trig in triggerConcepts)
        {
            _ = Arena.EnsureNode(trig, ResonanceNodeKind.Concept);
            Arena.UpsertSynapse(trig, overrideCtxId, 0.95f);
            foreach (var target in inhibitedTargets)
            {
                Arena.InhibitNode(trig, target, -1.0f);
                Arena.InhibitNode(overrideCtxId, target, -1.0f);
            }
        }

        var finalInhibited = inhibitedTargets.ToArray();
        _overrideTriggers.Add((triggerConcepts, finalInhibited, overrideUtterance));

        var vec = overrideEmbedding.Length > 0 ? overrideEmbedding : HybridMemoryEmbedder.LocalDeterministicEmbed(overrideUtterance);
        await repository.PersistOverrideAsync(brain, Arena, overrideCtxId, triggerConcepts, finalInhibited, overrideUtterance, vec, nowMs, ct).ConfigureAwait(false);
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
        var edges = Arena.SnapshotEdges(maxEdges: 256);
        var ruleCount = Arena.Rules.Count;
        var s1 = Interlocked.Read(ref _system1FastPathHits);
        var s2 = Interlocked.Read(ref _system2Escalations);
        var offloadRatio = (s1 + s2) == 0 ? 0.0 : (double)s1 / (s1 + s2);

        var delta = new ResonanceVizDelta(
            BrainKey,
            wave.Tick,
            wave.ActiveRatio,
            wave.FractalDimension,
            [.. wave.ActiveNodes.Select(n => (n.NodeId, n.Activation, Arena.TryGetNodeSlot(n.NodeId, out var slot) ? slot.HierarchyLevel : 0))],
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
