using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Host.Storage;
using IntoChat.OS.Host.Strategies;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Domain;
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

internal static class BrainMindWireCodec
{
    internal static BrainMindVizDeltaWire ToWire(ResonanceVizDelta delta)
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

    internal static BrainMindGateOutcomeWire ToWire(SystemOneGateDecision decision)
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

internal sealed class BrainMindSelfHost(BrainMindNeuron neuron) : IBrainMindHost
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
