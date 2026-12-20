using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.AI.Resonance.Infrastructure;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

[Neuron(NeuronType)]
internal sealed class BrainMindNeuron(
    IBrainVectorStore? vectorStore = null,
    IBrainGraphStore? graphStore = null,
    IGraphBCsrStore? csrStore = null,
    IBrainCasStore? casStore = null,
    SandboxedRuleExpressionEvaluator? ruleEvaluator = null,
    ProcrustesCompassAligner? aligner = null,
    TimeProvider? clock = null) : Neuron, IBrainMind
{
    internal const string NeuronType = "ai.mind";
    internal const string DefaultKey = IResonanceField.DefaultKey;

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly BrainMindRepository _repository = new(vectorStore, graphStore, csrStore, casStore, clock);
    private readonly SandboxedRuleExpressionEvaluator _ruleEvaluator = ruleEvaluator ?? new SandboxedRuleExpressionEvaluator();
    private readonly ProcrustesCompassAligner _aligner = aligner ?? new ProcrustesCompassAligner();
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

    public async Task<ResonanceArena> Arena()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return Mind.Arena;
    }

    public async Task<MindReadSummary> ReadSummary()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return Mind.BuildReadSummary();
    }

    public async Task<ResonanceVizDelta?> LatestVizDelta()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return Mind.LatestVizDelta;
    }

    public async Task<ZettelKnotRecord[]> RegisteredZettels()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return [.. Mind.GetRegisteredZettels()];
    }

    public async Task<JarvisReadinessScorecard> Scorecard()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return Mind.BuildReadinessScorecard();
    }

    public async Task<bool> Hydrated()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return true;
    }

    public Task<string> Observe(KnotObservation observation) => Mind.ObserveKnotAsync(observation).AsTask();
    public Task<int> Inhibit(KnotInhibition inhibition) => Mind.InhibitKnotAsync(inhibition).AsTask();
    public async Task<int> UpsertSynapses(WeightedKnowledgeSynapse[] synapses) { await Mind.EnsureHydratedAsync().ConfigureAwait(true); return BrainMindSynapseCodec.Apply(Mind.Arena, synapses); }
    public async Task<WeightedKnowledgeSynapse[]> SnapshotSynapses(int maxEdges = 1024) { await Mind.EnsureHydratedAsync().ConfigureAwait(true); return BrainMindSynapseCodec.Snapshot(Mind.Arena, maxEdges); }

    public Task<ZettelKnotRecord> IngestReactiveSkill(SkillSnapshot snapshot)
        => Mind.IngestReactiveSkillAsync(snapshot).AsTask();

    public Task<ResonanceWaveResult> Resonate(
        IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds, bool learnHebbian, int topKSpotlight, bool forceVizPublish)
        => Mind.ResonateAsync(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay: null, forceVizPublish: forceVizPublish).AsTask();

    public Task<SystemOneGateDecision> TryResolveSystemOneTurn(
        string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds)
        => Mind.TryResolveSystemOneTurnAsync(utterance, compassEmbeddings, contextRay, extraSeeds).AsTask();

    public Task<SleepConsolidationReport> Sleep(int minClusterEpisodes)
        => Mind.RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer: null, externalCandidateRules: null).AsTask();

    public Task<int> ConsolidateToLongTermGraph(float minPromotionCohesion)
        => Mind.ConsolidateToLongTermGraphAsync(minPromotionCohesion, CancellationToken.None).AsTask();

    public Task<bool> RollbackCommit(string commitCid) => Mind.RollbackCommitAsync(commitCid, CancellationToken.None).AsTask();

    public async Task<PromotedSkillMeshBundle> ExportSkillBundle()
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return Mind.ExportSkillBundle();
    }

    public Task<int> ImportSkillBundle(PromotedSkillMeshBundle bundle, ContextKnot? contextRay = null, string? rootPath = null)
        => Mind.ImportSkillBundleAsync(bundle, CancellationToken.None).AsTask();

    public async Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel)
    {
        _ = useTeacherModel;
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return await KnotSourceIngestionPipeline.IngestDirectoryAsync(
            new BrainMindSelfHost(this), Id.Brain, rootPath, focusTopic, maxFiles,
            teacherClient: null, sovereignHome: null, _repository.VectorStore, _repository.GraphStore, _clock, logger: null).ConfigureAwait(true);
    }

    public async Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal, string workId)
    {
        await Mind.EnsureHydratedAsync().ConfigureAwait(true);
        return await ProjectXRayPipeline.ExecuteSkeletonPassAsync(
            new BrainMindSelfHost(this), Id.Brain, rootPath, projectGoal, workId, _repository.VectorStore, _repository.GraphStore, _clock, CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<bool> RecordEpisode(
        string runId, string utterance, string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding, string modality, string environmentAnchor)
    {
        await Mind.RecordSystemTwoEpisodeAsync(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor).ConfigureAwait(true);
        return true;
    }

    private sealed class BrainMindSelfHost(BrainMindNeuron neuron) : IBrainMindHost
    {
        private BrainMindAggregate M => neuron.Mind;
        public ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default) => M.EnsureHydratedAsync(ct);
        public ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default) => M.ObserveKnotAsync(observation, ct);
        public ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default) => M.InhibitKnotAsync(inhibition, ct);
        public ValueTask<int> UpsertSynapsesAsync(BrainId brain, WeightedKnowledgeSynapse[] synapses, CancellationToken ct = default) => new(BrainMindSynapseCodec.Apply(M.Arena, synapses));
        public ValueTask<WeightedKnowledgeSynapse[]> SnapshotSynapsesAsync(BrainId brain, int maxEdges = 1024, CancellationToken ct = default) => new(BrainMindSynapseCodec.Snapshot(M.Arena, maxEdges));
        public ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId brain, SkillSnapshot snapshot, CancellationToken ct = default) => M.IngestReactiveSkillAsync(snapshot, ct);
        public ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId brain, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
            => M.ResonateAsync(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay, forceVizPublish, ct);
        public ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId brain, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
            => M.TryResolveSystemOneTurnAsync(utterance, compassEmbeddings, contextRay, extraSeeds, ct);
        public ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId brain, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
            => M.RunSleepConsolidationAsync(minClusterEpisodes, optionalTeacherSynthesizer, externalCandidateRules, ct);
        public ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId brain, float minPromotionCohesion = 0.35f, CancellationToken ct = default) => M.ConsolidateToLongTermGraphAsync(minPromotionCohesion, ct);
        public ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default) => M.RollbackCommitAsync(commitCid, ct);
        public ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId brain) => new(M.ExportSkillBundle());
        public ValueTask<int> ImportPromotedSkillBundleAsync(BrainId brain, PromotedSkillMeshBundle bundle, CancellationToken ct = default) => M.ImportSkillBundleAsync(bundle, ct);
        public Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId brain, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
            => KnotSourceIngestionPipeline.IngestDirectoryAsync(this, brain, rootPath, focusTopic, maxFiles, teacherClient, sovereignHome, neuron.VectorStoreFor, neuron.GraphStoreFor, neuron.ClockFor, null, onProgress, ct);
        public ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId brain, string rootPath, string? projectGoal, string workId)
            => new(ProjectXRayPipeline.ExecuteSkeletonPassAsync(this, brain, rootPath, projectGoal, workId, neuron.VectorStoreFor, neuron.GraphStoreFor, neuron.ClockFor, CancellationToken.None));
        public ValueTask RecordSystemTwoEpisodeAsync(BrainId brain, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
            => M.RecordSystemTwoEpisodeAsync(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct);
        public ValueTask<ResonanceArena> ArenaFor(BrainId brain) => new(M.Arena);
        public ValueTask<MindReadSummary> GetReadSummary(BrainId brain) => new(M.BuildReadSummary());
        public ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain) => new(M.LatestVizDelta);
        public ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain) => new(M.GetRegisteredZettels());
        public ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain) => new(M.BuildReadinessScorecard());
    }
}
