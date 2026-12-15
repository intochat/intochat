using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance.Domain;
using IntoChat.OS.Modules.Behaviors;
using Microsoft.Extensions.AI;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

/// <summary>
/// The single-writer per-brain mind contract hosted by <see cref="BrainMindNeuron"/> (<c>[Neuron("ai.mind")]</c>):
/// resonance, observations, inhibitions, episodes, consolidation and skill bundles all mutate the one
/// <see cref="Domain.BrainMindAggregate"/> through this grain. Not a script-facing contract; the script ABI remains
/// <see cref="IResonanceField"/>.
/// </summary>
internal interface IBrainMind
{
    Task<ResonanceArena> Arena();
    Task<ResonanceVizDelta?> LatestVizDelta();
    Task<ZettelKnotRecord[]> RegisteredZettels();
    Task<JarvisReadinessScorecard> Scorecard();
    Task<bool> Hydrated();
    Task<string> Observe(KnotObservation observation);
    Task<int> Inhibit(KnotInhibition inhibition);
    Task<string> IngestReactiveSkill(SkillSnapshot snapshot);
    Task<ResonanceWaveResult> Resonate(IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds, bool learnHebbian, int topKSpotlight, bool forceVizPublish);
    Task<SystemOneGateDecision> TryResolveSystemOneTurn(string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds);
    Task<SleepConsolidationReport> Sleep(int minClusterEpisodes);
    Task<int> ConsolidateToLongTermGraph(float minPromotionCohesion);
    Task<bool> RollbackCommit(string commitCid);
    Task<PromotedSkillMeshBundle> ExportSkillBundle();
    Task<int> ImportSkillBundle(PromotedSkillMeshBundle bundle, ContextKnot? contextRay = null, string? rootPath = null);
    Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic, int maxFiles, bool useTeacherModel);
    Task<bool> RecordEpisode(string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality, string environmentAnchor);
}

/// <summary>
/// The in-process mind surface <see cref="ResonanceFieldNeuron"/> and pipelines call: either the single-writer
/// <see cref="IBrainMind"/> grain (attached neurons, resolved through the host proxies) or the coordinator facade
/// (detached unit facts). Its signatures mirror the former <see cref="BrainResonanceCoordinator"/> surface so no
/// caller keeps a reference to the coordinator's per-brain dictionary.
/// </summary>
public interface IBrainMindHost
{
    ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default);
    ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default);
    ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default);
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
    ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain);
    ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain);
    ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain);
}

/// <summary>The detached host: an in-process <see cref="BrainResonanceCoordinator"/> (unit facts and explicit callers).</summary>
internal sealed class BrainResonanceCoordinatorMindHost(BrainResonanceCoordinator coordinator) : IBrainMindHost
{
    public ValueTask EnsureHydratedAsync(BrainId brain, CancellationToken ct = default) => coordinator.EnsureHydratedAsync(brain, ct);
    public ValueTask<string> ObserveKnotAsync(BrainId brain, KnotObservation observation, CancellationToken ct = default) => coordinator.ObserveKnotAsync(brain, observation, ct);
    public ValueTask<int> InhibitKnotAsync(BrainId brain, KnotInhibition inhibition, CancellationToken ct = default) => coordinator.InhibitKnotAsync(brain, inhibition, ct);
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
    public ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId brain) => new(coordinator.GetLatestVizDelta(brain));
    public ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId brain) => new(coordinator.GetRegisteredZettels(brain));
    public ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId brain) => new(coordinator.GetReadinessScorecard(brain));
}

/// <summary>
/// The mind host backed by the single-writer <see cref="IBrainMindWire"/> grain. Structured payloads travel as JSON
/// with the checkpoint context; the arena travels as its CSR binary and is rehydrated into a scratch arena for the
/// read-only topology projections callers inspect (telemetry, diagnostics, previews).
/// </summary>
internal sealed class BrainMindWireHost(IBrainMindWire wire, BrainId brain) : IBrainMindHost
{
    private readonly BrainId _scope = string.IsNullOrWhiteSpace(brain.Value) ? new BrainId("owner") : brain;

    private BrainId Scope(BrainId requested)
        => string.IsNullOrWhiteSpace(requested.Value) ? _scope : requested;

    public async ValueTask EnsureHydratedAsync(BrainId requested, CancellationToken ct = default)
    {
        _ = await wire.Hydrated().WaitAsync(ct).ConfigureAwait(true);
    }

    public ValueTask<string> ObserveKnotAsync(BrainId requested, KnotObservation observation, CancellationToken ct = default)
        => new(wire.ObserveJson(JsonSerializer.Serialize(observation, ResonanceCheckpointJsonContext.Default.KnotObservation)).WaitAsync(ct));

    public ValueTask<int> InhibitKnotAsync(BrainId requested, KnotInhibition inhibition, CancellationToken ct = default)
        => new(wire.InhibitJson(JsonSerializer.Serialize(inhibition, ResonanceCheckpointJsonContext.Default.KnotInhibition)).WaitAsync(ct));

    public async ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(BrainId requested, SkillSnapshot snapshot, CancellationToken ct = default)
    {
        var knotId = await wire.IngestReactiveSkillJson(JsonSerializer.Serialize(snapshot, ResonanceCheckpointJsonContext.Default.SkillSnapshot)).WaitAsync(ct).ConfigureAwait(true);
        var registered = await wire.RegisteredZettelsJson().WaitAsync(ct).ConfigureAwait(true);
        var zettels = JsonSerializer.Deserialize(registered, ResonanceCheckpointJsonContext.Default.ZettelKnotRecordArray) ?? [];
        return zettels.FirstOrDefault(z => string.Equals(z.KnotId, knotId, StringComparison.Ordinal))
            ?? new ZettelKnotRecord(knotId, string.Empty, KnotModality.StablePattern, null, snapshot.SkillId, [], 1.0f);
    }

    public async ValueTask<ResonanceWaveResult> ResonateFromSensoryInputAsync(BrainId requested, IReadOnlyList<float[]> compassEmbeddings, string? lexicalQuery = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, bool learnHebbian = true, int topKSpotlight = 8, ContextKnot? contextRay = null, bool forceVizPublish = false, CancellationToken ct = default)
    {
        var request = new BrainMindResonanceRequest([.. compassEmbeddings], lexicalQuery, extraSeeds is null ? null : [.. extraSeeds], learnHebbian, topKSpotlight, forceVizPublish);
        var json = await wire.ResonateJson(JsonSerializer.Serialize(request, ResonanceCheckpointJsonContext.Default.BrainMindResonanceRequest)).WaitAsync(ct).ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.ResonanceWaveResult)!;
    }

    public async ValueTask<SystemOneGateDecision> TryResolveSystemOneTurnAsync(BrainId requested, string utterance, IReadOnlyList<float[]> compassEmbeddings, ContextKnot? contextRay = null, IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds = null, CancellationToken ct = default)
    {
        var request = new BrainMindGateRequest(utterance, [.. compassEmbeddings], contextRay, extraSeeds is null ? null : [.. extraSeeds]);
        var json = await wire.TryResolveSystemOneJson(JsonSerializer.Serialize(request, ResonanceCheckpointJsonContext.Default.BrainMindGateRequest)).WaitAsync(ct).ConfigureAwait(true);
        return BrainMindNeuron.FromWire(JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.BrainMindGateOutcomeWire)!);
    }

    public async ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(BrainId requested, int minClusterEpisodes = 2, Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer = null, IReadOnlyList<RuleExpression>? externalCandidateRules = null, CancellationToken ct = default)
    {
        var json = await wire.SleepJson(minClusterEpisodes).WaitAsync(ct).ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.SleepConsolidationReport)!;
    }

    public ValueTask<int> ConsolidateToLongTermGraphAsync(BrainId requested, float minPromotionCohesion = 0.35f, CancellationToken ct = default)
        => new(wire.ConsolidateToLongTermGraph(minPromotionCohesion).WaitAsync(ct));

    public ValueTask<bool> RollbackConsciousnessCommitAsync(BrainId requested, string commitCid, CancellationToken ct = default)
        => new(wire.RollbackCommit(commitCid).WaitAsync(ct));

    public async ValueTask<PromotedSkillMeshBundle> ExportPromotedSkillBundle(BrainId requested)
    {
        var json = await wire.ExportSkillBundleJson().ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.PromotedSkillMeshBundle)!;
    }

    public ValueTask<int> ImportPromotedSkillBundleAsync(BrainId requested, PromotedSkillMeshBundle bundle, CancellationToken ct = default)
        => new(wire.ImportSkillBundleJson(JsonSerializer.Serialize(bundle, ResonanceCheckpointJsonContext.Default.PromotedSkillMeshBundle)).WaitAsync(ct));

    public async Task<GiSourceIngestionOutcome> IngestSourceAsync(BrainId requested, string rootPath, string? focusTopic = null, int maxFiles = 256, IChatClient? teacherClient = null, SovereignHome? sovereignHome = null, Func<int, Task>? onProgress = null, CancellationToken ct = default)
    {
        var request = new BrainMindIngestRequest(rootPath, focusTopic, maxFiles, teacherClient is not null);
        var json = await wire.IngestSourceJson(JsonSerializer.Serialize(request, ResonanceCheckpointJsonContext.Default.BrainMindIngestRequest)).WaitAsync(ct).ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.GiSourceIngestionOutcome)!;
    }

    public async ValueTask<GiProjectXRayOutcome> StartProjectXRayAsync(BrainId requested, string rootPath, string? projectGoal, string workId)
    {
        var request = new BrainMindXRayRequest(rootPath, projectGoal, workId);
        var json = await wire.StartProjectXRayJson(JsonSerializer.Serialize(request, ResonanceCheckpointJsonContext.Default.BrainMindXRayRequest)).ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.GiProjectXRayOutcome)!;
    }

    public ValueTask RecordSystemTwoEpisodeAsync(BrainId requested, string runId, string utterance, string replyText, IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls, float[] canonicalEmbedding, string modality = "chat", string environmentAnchor = "conversations/main", CancellationToken ct = default)
    {
        var episode = new BrainMindEpisodeWire(runId, utterance, replyText, [.. toolCalls], canonicalEmbedding, modality, environmentAnchor);
        return new(wire.RecordEpisodeJson(JsonSerializer.Serialize(episode, ResonanceCheckpointJsonContext.Default.BrainMindEpisodeWire)).WaitAsync(ct));
    }

    public async ValueTask<ResonanceArena> ArenaFor(BrainId requested)
    {
        var bytes = await wire.ArenaCsr().ConfigureAwait(true);
        var arena = new ResonanceArena();
        if (bytes.Length > 0)
        {
            arena.HydrateFromCsrBinary(bytes);
        }

        return arena;
    }

    public async ValueTask<ResonanceVizDelta?> GetLatestVizDelta(BrainId requested)
    {
        var json = await wire.LatestVizDeltaJson().ConfigureAwait(true);
        return string.IsNullOrWhiteSpace(json)
            ? null
            : BrainMindNeuron.FromWire(JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.BrainMindVizDeltaWire)!);
    }

    public async ValueTask<IReadOnlyList<ZettelKnotRecord>> GetRegisteredZettels(BrainId requested)
    {
        var json = await wire.RegisteredZettelsJson().ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.ZettelKnotRecordArray) ?? [];
    }

    public async ValueTask<JarvisReadinessScorecard> GetReadinessScorecard(BrainId requested)
    {
        var json = await wire.ScorecardJson().ConfigureAwait(true);
        return JsonSerializer.Deserialize(json, ResonanceCheckpointJsonContext.Default.JarvisReadinessScorecard)!;
    }
}
