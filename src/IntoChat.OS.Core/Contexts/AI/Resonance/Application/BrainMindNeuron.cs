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

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// The single Orleans writer of a brain's <see cref="BrainMindAggregate"/> (Graph B resonance, zettels, episodes,
/// promoted rules, Merkle commits). Persisted projections remain the existing ports through
/// <see cref="BrainMindRepository"/>.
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

    internal BrainMindAggregate Mind => _mind ?? throw new InvalidOperationException("BrainMindNeuron is not activated.");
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

    public async Task<ResonanceArena> Arena()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
        return Mind.Arena;
    }

    public async Task<ResonanceVizDelta?> LatestVizDelta()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
        return Mind.LatestVizDelta;
    }

    public async Task<ZettelKnotRecord[]> RegisteredZettels()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
        return [.. Mind.GetRegisteredZettels()];
    }

    public async Task<JarvisReadinessScorecard> Scorecard()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
        return Mind.BuildReadinessScorecard();
    }

    public async Task<bool> Hydrated()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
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

    public async Task<PromotedSkillMeshBundle> ExportSkillBundle()
    {
        await EnsureHydratedAsync(CancellationToken.None).ConfigureAwait(true);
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
            new BrainMindSelfHost(this), Id.Brain, rootPath, focusTopic, maxFiles,
            teacherClient: null, sovereignHome: null, _repository.VectorStore, _repository.GraphStore,
            _clock, logger: null, onProgress: null, ct: ct).ConfigureAwait(true);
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
        lock (arena) { return arena.ExportCsrBinary(); }
    }

    public async Task<string?> LatestVizDeltaJson()
    {
        var delta = await LatestVizDelta().ConfigureAwait(true);
        return delta is null ? null : JsonSerializer.Serialize(BrainMindWireCodec.ToWire(delta), ResonanceCheckpointJsonContext.Default.BrainMindVizDeltaWire);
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
            return JsonSerializer.Serialize(BrainMindWireCodec.ToWire(decision), ResonanceCheckpointJsonContext.Default.BrainMindGateOutcomeWire);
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
                new BrainMindSelfHost(this), Id.Brain, request.RootPath, request.ProjectGoal, request.WorkId,
                _repository.VectorStore, _repository.GraphStore, _clock, ct).ConfigureAwait(true);
            return JsonSerializer.Serialize(outcome, ResonanceCheckpointJsonContext.Default.GiProjectXRayOutcome);
        }, CancellationToken.None).AsTask();
    }

    public Task<bool> RecordEpisodeJson(string episodeJson)
    {
        var wire = JsonSerializer.Deserialize(episodeJson, ResonanceCheckpointJsonContext.Default.BrainMindEpisodeWire)!;
        return RecordEpisode(wire.RunId, wire.Utterance, wire.ReplyText, wire.ToolCalls, wire.CanonicalEmbedding, wire.Modality, wire.EnvironmentAnchor);
    }

    internal static ResonanceVizDelta FromWire(BrainMindVizDeltaWire wire) => BrainMindWireCodec.FromWire(wire);
    internal static SystemOneGateDecision FromWire(BrainMindGateOutcomeWire wire) => BrainMindWireCodec.FromWire(wire);
}
