using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Graph;
using IntoChat.Host.Strategies;
using IntoChat.Modules.Behaviors;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Resonance.Application;

internal interface IBrainMind
{
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ResonanceArena> Arena();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<MindReadSummary> ReadSummary();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ResonanceVizDelta?> LatestVizDelta();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<ZettelKnotRecord[]> RegisteredZettels();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<JarvisReadinessScorecard> Scorecard();
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<bool> Hydrated();
    [Orleans.Concurrency.AlwaysInterleave] Task<string> Observe(KnotObservation observation);
    [Orleans.Concurrency.AlwaysInterleave] Task<int> Inhibit(KnotInhibition inhibition);
    [Orleans.Concurrency.AlwaysInterleave] Task<int> UpsertSynapses(WeightedKnowledgeSynapse[] synapses);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<WeightedKnowledgeSynapse[]> SnapshotSynapses(int maxEdges = 1024);
    [Orleans.Concurrency.AlwaysInterleave] Task<ZettelKnotRecord> IngestReactiveSkill(SkillSnapshot snapshot);
    [Orleans.Concurrency.AlwaysInterleave] Task<ResonanceWaveResult> Resonate(IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds, bool learnHebbian, int topKSpotlight, bool forceVizPublish);
    [Orleans.Concurrency.AlwaysInterleave] Task<SystemOneGateDecision> TryResolveSystemOneTurn(string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds);
    [Orleans.Concurrency.AlwaysInterleave] Task<SleepConsolidationReport> Sleep(int minClusterEpisodes);
    [Orleans.Concurrency.AlwaysInterleave] Task<int> ConsolidateToLongTermGraph(float minPromotionCohesion);
    [Orleans.Concurrency.AlwaysInterleave] Task<bool> RollbackCommit(string commitCid);
    [Orleans.Concurrency.ReadOnly, Orleans.Concurrency.AlwaysInterleave] Task<PromotedSkillMeshBundle> ExportSkillBundle();
    [Orleans.Concurrency.AlwaysInterleave] Task<int> ImportSkillBundle(PromotedSkillMeshBundle bundle, ContextKnot? contextRay = null, string? rootPath = null);
    [Orleans.Concurrency.AlwaysInterleave] Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel);
    [Orleans.Concurrency.AlwaysInterleave] Task<GiProjectXRayOutcome> StartProjectXRay(string rootPath, string? projectGoal, string workId);
    [Orleans.Concurrency.AlwaysInterleave] Task<bool> RecordEpisode(string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality, string environmentAnchor);
}

public interface IBrainMindHost
{
    ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default);
    ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default);
    ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default);
    ValueTask<int> UpsertSynapsesAsync(BrainId brain, WeightedKnowledgeSynapse[] synapses, CancellationToken ct = default)
        => ValueTask.FromResult(0);
    ValueTask<WeightedKnowledgeSynapse[]> SnapshotSynapsesAsync(BrainId brain, int maxEdges = 1024, CancellationToken ct = default)
        => ValueTask.FromResult<WeightedKnowledgeSynapse[]>([]);
    ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId brain, SkillSnapshot snapshot, CancellationToken ct = default);
    ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId brain, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default);
    ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId brain, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default);
    ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId brain, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default);
    ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId brain, float minPromotionCohesion = 0.35f, CancellationToken ct = default);
    ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default);
    ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId brain);
    ValueTask<int> ImportPromotedSkillBundleAsync(BrainId brain, PromotedSkillMeshBundle bundle, CancellationToken ct = default);
    Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId brain, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default);
    ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId brain, string rootPath, string? projectGoal, string workId);
    ValueTask RecordSystemTwoEpisodeAsync(BrainId brain, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default);
    ValueTask<ResonanceArena> ArenaFor(BrainId brain);
    ValueTask<MindReadSummary> GetReadSummary(BrainId brain);
    ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain);
    ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain);
    ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain);
}

internal sealed class BrainResonanceCoordinatorMindHost(BrainResonanceCoordinator coordinator) : IBrainMindHost
{
    public ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default) => coordinator.EnsureHydratedAsync(brain, ct);
    public ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default) => coordinator.ObserveKnotAsync(brain, observation, ct);
    public ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default) => coordinator.InhibitKnotAsync(brain, inhibition, ct);
    public async ValueTask<int> UpsertSynapsesAsync(BrainId brain, WeightedKnowledgeSynapse[] synapses, CancellationToken ct = default)
    {
        await coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        return BrainMindSynapseCodec.Apply(coordinator.ArenaFor(brain), synapses);
    }
    public async ValueTask<WeightedKnowledgeSynapse[]> SnapshotSynapsesAsync(BrainId brain, int maxEdges = 1024, CancellationToken ct = default)
    {
        await coordinator.EnsureHydratedAsync(brain, ct).ConfigureAwait(false);
        return BrainMindSynapseCodec.Snapshot(coordinator.ArenaFor(brain), maxEdges);
    }
    public ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId brain, SkillSnapshot snapshot, CancellationToken ct = default) => coordinator.IngestReactiveSkillAsync(brain, snapshot, ct);
    public ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId brain, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
        => coordinator.ResonateFromSensoryInputAsync(brain, compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, contextRay, forceVizPublish, ct);
    public ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId brain, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
        => coordinator.TryResolveSystemOneTurnAsync(brain, utterance, compassEmbeddings, contextRay, extraSeeds, ct);
    public ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId brain, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
        => coordinator.RunSleepConsolidationAsync(brain, minClusterEpisodes, optionalTeacherSynthesizer, externalCandidateRules, ct);
    public ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId brain, float minPromotionCohesion = 0.35f, CancellationToken ct = default)
        => coordinator.ConsolidateToLongTermGraphAsync(brain, minPromotionCohesion, ct);
    public ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId brain, string commitCid, CancellationToken ct = default) => coordinator.RollbackConsciousnessCommitAsync(brain, commitCid, ct);
    public ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId brain) => new(coordinator.ExportPromotedSkillBundle(brain));
    public ValueTask<int> ImportPromotedSkillBundleAsync(BrainId brain, PromotedSkillMeshBundle bundle, CancellationToken ct = default) => coordinator.ImportPromotedSkillBundleAsync(brain, bundle, ct);
    public Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId brain, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
        => coordinator.IngestSourceAsync(brain, rootPath, focusTopic, maxFiles, teacherClient, sovereignHome, onProgress, ct);
    public ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId brain, string rootPath, string? projectGoal, string workId)
        => new(ProjectXRayPipeline.ExecuteSkeletonPassAsync(this, brain, rootPath, projectGoal, workId, coordinator.VectorStore, coordinator.GraphStore, coordinator.Clock, default));
    public ValueTask RecordSystemTwoEpisodeAsync(BrainId brain, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
        => coordinator.RecordSystemTwoEpisodeAsync(brain, runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor, ct);
    public ValueTask<ResonanceArena> ArenaFor(BrainId brain) => new(coordinator.ArenaFor(brain));
    public ValueTask<MindReadSummary> GetReadSummary(BrainId brain) => new(coordinator.GetReadSummary(brain));
    public ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain) => new(coordinator.GetLatestVizDelta(brain));
    public ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain) => new(coordinator.GetRegisteredZettels(brain));
    public ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain) => new(coordinator.GetReadinessScorecard(brain));
}

internal sealed class BrainMindHost(IBrainMind mind, BrainId brain, CallerAuthority? edge = null) : IBrainMindHost
{
    private IDisposable? EnterScope()
        => edge?.Enter(edge.Module(AIModule.ModuleName, string.IsNullOrWhiteSpace(brain.Value) ? new BrainId("owner") : brain));

    public async ValueTask EnsureHydratedAsync(BrainId requested, CancellationToken ct = default)
    { using var scope = EnterScope(); _ = await mind.Hydrated().WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<string> ObserveKnotAsync(BrainId requested, KnotObservation observation, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.Observe(observation).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<int> InhibitKnotAsync(BrainId requested, KnotInhibition inhibition, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.Inhibit(inhibition).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<int> UpsertSynapsesAsync(BrainId requested, WeightedKnowledgeSynapse[] synapses, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.UpsertSynapses(synapses).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<WeightedKnowledgeSynapse[]> SnapshotSynapsesAsync(BrainId requested, int maxEdges = 1024, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.SnapshotSynapses(maxEdges).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId requested, SkillSnapshot snapshot, CancellationToken ct = default)
    {
        using var _ = EnterScope();
        return await mind.IngestReactiveSkill(snapshot).WaitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId requested, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.Resonate(compassEmbeddings, lexicalQuery, extraSeeds, learnHebbian, topKSpotlight, forceVizPublish).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId requested, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.TryResolveSystemOneTurn(utterance, compassEmbeddings, contextRay, extraSeeds).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId requested, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.Sleep(minClusterEpisodes).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId requested, float minPromotionCohesion = 0.35f, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.ConsolidateToLongTermGraph(minPromotionCohesion).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId requested, string commitCid, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.RollbackCommit(commitCid).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId requested)
    { using var _ = EnterScope(); return await mind.ExportSkillBundle().ConfigureAwait(false); }

    public async ValueTask<int> ImportPromotedSkillBundleAsync(BrainId requested, PromotedSkillMeshBundle bundle, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.ImportSkillBundle(bundle).WaitAsync(ct).ConfigureAwait(false); }

    public async Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId requested, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
    { using var _ = EnterScope(); return await mind.IngestSource(rootPath, focusTopic, maxFiles, teacherClient is not null).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId requested, string rootPath, string? projectGoal, string workId)
    { using var _ = EnterScope(); return await mind.StartProjectXRay(rootPath, projectGoal, workId).ConfigureAwait(false); }

    public async ValueTask RecordSystemTwoEpisodeAsync(BrainId requested, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
    { using var scope = EnterScope(); _ = await mind.RecordEpisode(runId, utterance, replyText, toolCalls, canonicalEmbedding, modality, environmentAnchor).WaitAsync(ct).ConfigureAwait(false); }

    public async ValueTask<ResonanceArena> ArenaFor(BrainId requested)
    { using var _ = EnterScope(); return await mind.Arena().ConfigureAwait(false); }

    public async ValueTask<MindReadSummary> GetReadSummary(BrainId requested)
    { using var _ = EnterScope(); return await mind.ReadSummary().ConfigureAwait(false); }

    public async ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId requested)
    { using var _ = EnterScope(); return await mind.LatestVizDelta().ConfigureAwait(false); }

    public async ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId requested)
    { using var _ = EnterScope(); return await mind.RegisteredZettels().ConfigureAwait(false); }

    public async ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId requested)
    { using var _ = EnterScope(); return await mind.Scorecard().ConfigureAwait(false); }
}

internal static class BrainMindSynapseCodec
{
    public static int Apply(ResonanceArena arena, WeightedKnowledgeSynapse[]? synapses)
    {
        var count = 0;
        foreach (var syn in synapses ?? [])
        {
            if (string.IsNullOrWhiteSpace(syn.FromKnotId) || string.IsNullOrWhiteSpace(syn.ToKnotId)) { continue; }
            if (syn.Weight < 0f || string.Equals(syn.Kind, "inhibitory", StringComparison.OrdinalIgnoreCase))
            {
                arena.InhibitNode(syn.FromKnotId, syn.ToKnotId, syn.Weight < 0f ? syn.Weight : -MathF.Abs(syn.Weight));
            }
            else
            {
                arena.UpsertSynapse(syn.FromKnotId, syn.ToKnotId, syn.Weight, bidirectional: false);
            }
            count++;
        }
        return count;
    }

    public static WeightedKnowledgeSynapse[] Snapshot(ResonanceArena arena, int maxEdges)
        => [.. arena.SnapshotEdges(Math.Clamp(maxEdges, 1, 8192))
            .Select(static e => new WeightedKnowledgeSynapse(
                e.FromId, e.ToId, e.Weight, e.Weight < 0f ? "inhibitory" : "excitatory", Math.Max(1, e.CoActivations)))];
}
