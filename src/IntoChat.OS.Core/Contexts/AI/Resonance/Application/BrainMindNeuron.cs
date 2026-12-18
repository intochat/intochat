using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.AI.Resonance.Infrastructure;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Sandbox.Wire;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// Thin typed RPC wire contract for <see cref="IBrainMind"/>: DigitalBrain's neuron binder binds through a
/// compile-time interface, and the volatile cognitive return values (<see cref="ResonanceArena"/>, decision/wave
/// records with tuples and delegates) travel as their existing JSON/CSR wire forms. Not a script-facing contract;
/// the script ABI remains <see cref="IResonanceField"/>.
/// </summary>
[DefaultNeuronType(BrainMindNeuron.NeuronType), DefaultNeuronKey(BrainMindNeuron.DefaultKey)]
internal interface IBrainMindWire
{
    [Interleaves] Task<byte[]> ArenaCsr();
    [Interleaves] Task<string?> LatestVizDeltaJson();
    [Interleaves] Task<string> RegisteredZettelsJson();
    [Interleaves] Task<string> ScorecardJson();
    [Interleaves] Task<bool> Hydrated();
    [Interleaves] Task<string> ObserveJson(string observationJson);
    [Interleaves] Task<int> InhibitJson(string inhibitionJson);
    [Interleaves] Task<string> IngestReactiveSkillJson(string snapshotJson);
    [Interleaves] Task<string> ResonateJson(string resonanceRequestJson);
    [Interleaves] Task<string> TryResolveSystemOneJson(string gateRequestJson);
    [Interleaves] Task<string> SleepJson(int minClusterEpisodes);
    [Interleaves] Task<int> ConsolidateToLongTermGraph(float minPromotionCohesion);
    [Interleaves] Task<bool> RollbackCommit(string commitCid);
    [Interleaves] Task<string> ExportSkillBundleJson();
    [Interleaves] Task<int> ImportSkillBundleJson(string bundleJson);
    [Interleaves] Task<string> IngestSourceJson(string ingestRequestJson);
    [Interleaves] Task<string> StartProjectXRayJson(string xrayRequestJson);
    [Interleaves] Task<bool> RecordEpisodeJson(string episodeJson);
}

internal sealed record BrainMindEpisodeWire(
    string RunId,
    string Utterance,
    string ReplyText,
    (string ToolName, string ArgumentsJson, string ResultJson)[] ToolCalls,
    float[] CanonicalEmbedding,
    string Modality,
    string EnvironmentAnchor);

internal sealed record BrainMindResonanceRequest(
    float[][] Embeddings,
    string? LexicalQuery,
    (string ExplicitNodeId, float Activation)[]? ExtraSeeds,
    bool LearnHebbian,
    int TopKSpotlight,
    bool ForceVizPublish);

internal sealed record BrainMindGateRequest(
    string Utterance,
    float[][] Embeddings,
    ContextKnot? ContextRay,
    (string ExplicitNodeId, float Activation)[]? ExtraSeeds);

internal sealed record BrainMindIngestRequest(
    string RootPath,
    string? FocusTopic,
    int MaxFiles,
    bool UseTeacherModel);

internal sealed record BrainMindXRayRequest(
    string RootPath,
    string? ProjectGoal,
    string WorkId);

internal sealed record BrainMindVizDeltaWire(
    string BrainId,
    long Tick,
    double ActiveRatio,
    double FractalDimension,
    (string KnotId, float Activation, int HierarchyLevel)[] ActiveKnots,
    (string FromId, string ToId, float Weight, int CoActivations)[] UpdatedSynapses,
    StablePattern[] ActivePatterns,
    long TimestampUnixMs,
    double System1OffloadRatio,
    int PromotedRuleCount);

internal sealed record BrainMindGateOutcomeWire(
    bool HitFastPath,
    string? WinningPatternId,
    string? WinningRuleId,
    float PatternCohesion,
    float RunnerUpMargin,
    float NetInhibition,
    string? GroundedReplyText,
    PlannedRuleCapabilityWire[] PlannedCalls,
    double ElapsedMilliseconds,
    ResonanceWaveResult Wave,
    string? ResonantTopologyBlock,
    string[]? PreferredToolHints);

/// <summary>
/// The single Orleans writer of a brain's <see cref="BrainMindAggregate"/> (Graph B resonance, zettels, episodes,
/// promoted rules, Merkle commits). Persisted projections remain the existing ports through
/// <see cref="BrainMindRepository"/> (encrypted CSR snapshot, vector slab journal, graph store, CAS);
/// this grain replaces the process-global <c>ConcurrentDictionary&lt;string, BrainMindAggregate&gt;</c> that used to
/// own every brain's aggregate.
/// </summary>
[Neuron(NeuronType)]
internal sealed class BrainMindNeuron(
    IBrainVectorStore? vectorStore = null,
    IBrainGraphStore? graphStore = null,
    SovereignGraphBCsrStore? csrStore = null,
    IBrainCasStore? casStore = null,
    SandboxedRuleExpressionEvaluator? ruleEvaluator = null,
    ProcrustesCompassAligner? aligner = null,
    TimeProvider? clock = null) : Neuron, IBrainMind, IBrainMindWire
{
    internal const string NeuronType = "ai.mind";
    internal const string DefaultKey = IResonanceField.DefaultKey;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly BrainMindRepository _repository = new(vectorStore, graphStore, csrStore, casStore, clock);
    private readonly SandboxedRuleExpressionEvaluator _ruleEvaluator = ruleEvaluator ?? new SandboxedRuleExpressionEvaluator();
    private readonly ProcrustesCompassAligner _aligner = aligner ?? new ProcrustesCompassAligner();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BrainMindAggregate? _mind;

    private BrainMindAggregate Mind => _mind ?? throw new InvalidOperationException("BrainMindNeuron is not activated.");

    internal IBrainVectorStore? VectorStoreFor => _repository.VectorStore;
    internal IBrainGraphStore? GraphStoreFor => _repository.GraphStore;
    internal TimeProvider ClockFor => _clock;

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        var brain = Id.Brain.Value;
        _mind = new BrainMindAggregate(
            new BrainId(string.IsNullOrWhiteSpace(brain) ? "owner" : brain),
            _repository,
            _ruleEvaluator,
            _aligner,
            _clock);
        return Task.CompletedTask;
    }

    private async Task EnsureHydratedAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            await Mind.EnsureHydratedAsync(ct).ConfigureAwait(true);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async ValueTask<T> SerializedAsync<T>(Func<CancellationToken, ValueTask<T>> work, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(true);
        try
        {
            return await work(ct).ConfigureAwait(true);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<ResonanceArena> Arena() => ArenaCoreAsync(CancellationToken.None);

    private async Task<ResonanceArena> ArenaCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return Mind.Arena;
    }

    public Task<ResonanceVizDelta?> LatestVizDelta() => LatestVizDeltaCoreAsync(CancellationToken.None);

    private async Task<ResonanceVizDelta?> LatestVizDeltaCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return Mind.LatestVizDelta;
    }

    public Task<ZettelKnotRecord[]> RegisteredZettels() => RegisteredZettelsCoreAsync(CancellationToken.None);

    private async Task<ZettelKnotRecord[]> RegisteredZettelsCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return [.. Mind.GetRegisteredZettels()];
    }

    public Task<JarvisReadinessScorecard> Scorecard() => ScorecardCoreAsync(CancellationToken.None);

    private async Task<JarvisReadinessScorecard> ScorecardCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return Mind.BuildReadinessScorecard();
    }

    public Task<bool> Hydrated() => HydratedCoreAsync(CancellationToken.None);

    private async Task<bool> HydratedCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return true;
    }

    public Task<string> Observe(KnotObservation observation)
        => SerializedAsync(async ct => await Mind.ObserveKnotAsync(observation, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<int> Inhibit(KnotInhibition inhibition)
        => SerializedAsync(async ct => await Mind.InhibitKnotAsync(inhibition, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<string> IngestReactiveSkill(SkillSnapshot snapshot)
        => SerializedAsync(async ct => (await Mind.IngestReactiveSkillAsync(snapshot, ct).ConfigureAwait(true)).KnotId, CancellationToken.None).AsTask();

    public Task<ResonanceWaveResult> Resonate(IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds, bool learnHebbian, int topKSpotlight, bool forceVizPublish)
        => SerializedAsync(async ct => await Mind.ResonateAsync(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay: null, forceVizPublish: forceVizPublish, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<SystemOneGateDecision> TryResolveSystemOneTurn(string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds)
        => SerializedAsync(async ct => await Mind.TryResolveSystemOneTurnAsync(utterance, compassEmbeddings, contextRay, extraSeeds, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<SleepConsolidationReport> Sleep(int minClusterEpisodes)
        => SerializedAsync(async ct => await Mind.RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer: null, externalCandidateRules: null, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<int> ConsolidateToLongTermGraph(float minPromotionCohesion)
        => SerializedAsync(async ct => await Mind.ConsolidateToLongTermGraphAsync(minPromotionCohesion, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<bool> RollbackCommit(string commitCid)
        => SerializedAsync(async ct => await Mind.RollbackCommitAsync(commitCid, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<PromotedSkillMeshBundle> ExportSkillBundle() => ExportSkillBundleCoreAsync(CancellationToken.None);

    private async Task<PromotedSkillMeshBundle> ExportSkillBundleCoreAsync(CancellationToken ct)
    {
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return Mind.ExportSkillBundle();
    }

    public Task<int> ImportSkillBundle(PromotedSkillMeshBundle bundle, ContextKnot? contextRay = null, string? rootPath = null)
        => SerializedAsync(async ct => await Mind.ImportSkillBundleAsync(bundle, ct).ConfigureAwait(true), CancellationToken.None).AsTask();

    public Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel)
        => IngestSourceCoreAsync(rootPath, focusTopic, maxFiles, useTeacherModel, CancellationToken.None);

    private async Task<GiSourceIngestionOutcome> IngestSourceCoreAsync(string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel, CancellationToken ct)
    {
        _ = useTeacherModel;
        await EnsureHydratedAsync(ct).ConfigureAwait(true);
        return await KnotSourceIngestionPipeline.IngestDirectoryAsync(
            new BrainMindSelfHost(this),
            Id.Brain,
            rootPath,
            focusTopic,
            maxFiles,
            teacherClient: null,
            sovereignHome: null,
            _repository.VectorStore,
            _repository.GraphStore,
            _clock,
            logger: null,
            onProgress: null,
            ct: ct).ConfigureAwait(true);
    }

    private sealed class BrainMindSelfHost(BrainMindNeuron neuron) : IBrainMindHost
    {
        private readonly BrainMindAggregate _mind = neuron.Mind;

        public ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default) => _mind.EnsureHydratedAsync(ct);
        public ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default) => _mind.ObserveKnotAsync(observation, ct);
        public ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default) => _mind.InhibitKnotAsync(inhibition, ct);
        public ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId brain, SkillSnapshot snapshot, CancellationToken ct = default) => _mind.IngestReactiveSkillAsync(snapshot, ct);
        public ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId brain, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
            => _mind.ResonateAsync(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay, forceVizPublish, ct);
        public ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId brain, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
            => _mind.TryResolveSystemOneTurnAsync(utterance, compassEmbeddings, contextRay, extraSeeds, ct);
        public ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId brain, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
            => _mind.RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer, externalCandidateRules, ct);
        public ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId brain, float minPromotionCohesion = 0.35f, CancellationToken ct = default)
            => _mind.ConsolidateToLongTermGraphAsync(minPromotionCohesion, ct);
        public ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default)
            => _mind.RollbackCommitAsync(commitCid, ct);
        public ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId brain) => new(_mind.ExportSkillBundle());
        public ValueTask<int> ImportPromotedSkillBundleAsync(BrainId brain, PromotedSkillMeshBundle bundle, CancellationToken ct = default)
            => _mind.ImportSkillBundleAsync(bundle, ct);
        public Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId brain, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
            => neuron.IngestSource(rootPath, focusTopic, maxFiles, teacherClient is not null);
        public ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId brain, string rootPath, string? projectGoal, string workId)
            => new(ProjectXRayPipeline.ExecuteSkeletonPassAsync(this, brain, rootPath, projectGoal, workId, neuron.VectorStoreFor, neuron.GraphStoreFor, neuron.ClockFor, default));
        public ValueTask RecordSystemTwoEpisodeAsync(BrainId brain, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
            => _mind.RecordSystemTwoEpisodeAsync(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct);
        public ValueTask<ResonanceArena> ArenaFor(BrainId brain) => new(_mind.Arena);
        public ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain) => new(_mind.LatestVizDelta);
        public ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain) => new(_mind.GetRegisteredZettels());
        public ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain) => new(_mind.BuildReadinessScorecard());
    }

    public Task<bool> RecordEpisode(string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality, string environmentAnchor)
        => SerializedAsync(async ct =>
        {
            await Mind.RecordSystemTwoEpisodeAsync(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct).ConfigureAwait(true);
            return true;
        }, CancellationToken.None).AsTask();

    public async Task<byte[]> ArenaCsr()
    {
        var arena = await Arena().ConfigureAwait(true);
        lock (arena)
        {
            return arena.ExportCsrBinary();
        }
    }

    public async Task<string?> LatestVizDeltaJson()
    {
        var delta = await LatestVizDelta().ConfigureAwait(true);
        return delta is null ? null : JsonSerializer.Serialize(ToWire(delta), ResonanceCheckpointJsonContext.Default.BrainMindVizDeltaWire);
    }

    public async Task<string> RegisteredZettelsJson()
        => JsonSerializer.Serialize(await RegisteredZettels().ConfigureAwait(true), ResonanceCheckpointJsonContext.Default.ZettelKnotRecordArray);

    public async Task<string> ScorecardJson()
        => JsonSerializer.Serialize(await Scorecard().ConfigureAwait(true), ResonanceCheckpointJsonContext.Default.JarvisReadinessScorecard);

    public Task<string> ObserveJson(string observationJson)
        => Observe(JsonSerializer.Deserialize(observationJson, ResonanceCheckpointJsonContext.Default.KnotObservation)!);

    public Task<int> InhibitJson(string inhibitionJson)
        => Inhibit(JsonSerializer.Deserialize(inhibitionJson, ResonanceCheckpointJsonContext.Default.KnotInhibition)!);

    public Task<string> IngestReactiveSkillJson(string snapshotJson)
        => IngestReactiveSkill(JsonSerializer.Deserialize(snapshotJson, ResonanceCheckpointJsonContext.Default.SkillSnapshot)!);

    public Task<string> ResonateJson(string resonanceRequestJson)
    {
        var request = JsonSerializer.Deserialize(resonanceRequestJson, ResonanceCheckpointJsonContext.Default.BrainMindResonanceRequest)!;
        return SerializedAsync(async ct => JsonSerializer.Serialize(
            await Mind.ResonateAsync(request.Embeddings, request.LexicalQuery, request.ExtraSeeds, request.LearnHebbian, request.TopKSpotlight, contextRay: null, request.ForceVizPublish, ct).ConfigureAwait(true),
            ResonanceCheckpointJsonContext.Default.ResonanceWaveResult), CancellationToken.None).AsTask();
    }

    public Task<string> TryResolveSystemOneJson(string gateRequestJson)
    {
        var request = JsonSerializer.Deserialize(gateRequestJson, ResonanceCheckpointJsonContext.Default.BrainMindGateRequest)!;
        return SerializedAsync(async ct =>
        {
            await Mind.EnsureHydratedAsync(ct).ConfigureAwait(true);
            var decision = await Mind.TryResolveSystemOneTurnAsync(request.Utterance, request.Embeddings, request.ContextRay, request.ExtraSeeds, ct).ConfigureAwait(true);
            return JsonSerializer.Serialize(ToWire(decision), ResonanceCheckpointJsonContext.Default.BrainMindGateOutcomeWire);
        }, CancellationToken.None).AsTask();
    }

    public Task<string> SleepJson(int minClusterEpisodes)
        => SerializedAsync(async ct => JsonSerializer.Serialize(
            await Mind.RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer: null, externalCandidateRules: null, ct).ConfigureAwait(true),
            ResonanceCheckpointJsonContext.Default.SleepConsolidationReport), CancellationToken.None).AsTask();

    public Task<string> ExportSkillBundleJson()
        => SerializedAsync(async ct =>
        {
            await Mind.EnsureHydratedAsync(ct).ConfigureAwait(true);
            return JsonSerializer.Serialize(Mind.ExportSkillBundle(), ResonanceCheckpointJsonContext.Default.PromotedSkillMeshBundle);
        }, CancellationToken.None).AsTask();

    public Task<int> ImportSkillBundleJson(string bundleJson)
        => ImportSkillBundle(JsonSerializer.Deserialize(bundleJson, ResonanceCheckpointJsonContext.Default.PromotedSkillMeshBundle)!);

    public Task<string> IngestSourceJson(string ingestRequestJson)
    {
        var request = JsonSerializer.Deserialize(ingestRequestJson, ResonanceCheckpointJsonContext.Default.BrainMindIngestRequest)!;
        return SerializedAsync(async ct => JsonSerializer.Serialize(
            await IngestSourceCoreAsync(request.RootPath, request.FocusTopic, request.MaxFiles, request.UseTeacherModel, ct).ConfigureAwait(true),
            ResonanceCheckpointJsonContext.Default.GiSourceIngestionOutcome), CancellationToken.None).AsTask();
    }

    public Task<string> StartProjectXRayJson(string xrayRequestJson)
    {
        var request = JsonSerializer.Deserialize(xrayRequestJson, ResonanceCheckpointJsonContext.Default.BrainMindXRayRequest)!;
        return SerializedAsync(async ct =>
        {
            await Mind.EnsureHydratedAsync(ct).ConfigureAwait(true);
            var outcome = await ProjectXRayPipeline.ExecuteSkeletonPassAsync(
                new BrainMindSelfHost(this),
                Id.Brain,
                request.RootPath,
                request.ProjectGoal,
                request.WorkId,
                _repository.VectorStore,
                _repository.GraphStore,
                _clock,
                ct).ConfigureAwait(true);
            return JsonSerializer.Serialize(outcome, ResonanceCheckpointJsonContext.Default.GiProjectXRayOutcome);
        }, CancellationToken.None).AsTask();
    }

    public Task<bool> RecordEpisodeJson(string episodeJson)
    {
        var wire = JsonSerializer.Deserialize(episodeJson, ResonanceCheckpointJsonContext.Default.BrainMindEpisodeWire)!;
        return RecordEpisode(wire.RunId, wire.Utterance, wire.ReplyText, wire.ToolCalls, wire.CanonicalEmbedding, wire.Modality, wire.EnvironmentAnchor);
    }

    private static BrainMindVizDeltaWire ToWire(ResonanceVizDelta delta)
        => new(
            delta.BrainId,
            delta.Tick,
            delta.ActiveRatio,
            delta.FractalDimension,
            [.. delta.ActiveKnots],
            [.. delta.UpdatedSynapses],
            [.. delta.ActivePatterns],
            delta.TimestampUnixMs,
            delta.System1OffloadRatio,
            delta.PromotedRuleCount);

    internal static ResonanceVizDelta FromWire(BrainMindVizDeltaWire wire)
        => new(
            wire.BrainId,
            wire.Tick,
            wire.ActiveRatio,
            wire.FractalDimension,
            wire.ActiveKnots,
            wire.UpdatedSynapses,
            wire.ActivePatterns,
            wire.TimestampUnixMs,
            wire.System1OffloadRatio,
            wire.PromotedRuleCount);

    private static BrainMindGateOutcomeWire ToWire(SystemOneGateDecision decision)
        => new(
            decision.HitFastPath,
            decision.WinningPatternId,
            decision.WinningRuleId,
            decision.PatternCohesion,
            decision.RunnerUpMargin,
            decision.NetInhibition,
            decision.GroundedReplyText,
            [.. decision.PlannedCalls],
            decision.ElapsedMilliseconds,
            decision.Wave,
            decision.ResonantTopologyBlock,
            decision.PreferredToolHints);

    internal static SystemOneGateDecision FromWire(BrainMindGateOutcomeWire wire)
        => new(
            wire.HitFastPath,
            wire.WinningPatternId,
            wire.WinningRuleId,
            wire.PatternCohesion,
            wire.RunnerUpMargin,
            wire.NetInhibition,
            wire.GroundedReplyText,
            wire.PlannedCalls,
            wire.ElapsedMilliseconds,
            wire.Wave,
            wire.ResonantTopologyBlock,
            wire.PreferredToolHints);
}
