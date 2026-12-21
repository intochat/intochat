using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Behaviors;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class BrainMindObservationService
{
    public static async ValueTask<string> ObserveKnotAsync(
        BrainMindAggregate mind,
        KnotObservation observation,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(observation);
        ArgumentException.ThrowIfNullOrWhiteSpace(observation.PrimaryKnotId);
        await mind.EnsureHydratedAsync(ct);

        var nowMs = mind.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var primaryId = observation.PrimaryKnotId.Trim();
        var tiedKnots = observation.TiedKnotIds
            .Where(static k => !string.IsNullOrWhiteSpace(k))
            .Select(static k => k.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        _ = mind.Arena.EnsureKnot(
            primaryId,
            observation.Modality == KnotModality.ToolBinding ? KnotKind.Rule : KnotKind.Sensory,
            hierarchyLevel: observation.Modality == KnotModality.StablePattern ? 1 : 0,
            timestampUnixMs: nowMs,
            modality: observation.Modality.ToString(),
            anchor: observation.EnvironmentAnchor);

        var allRayTargets = BindObservationSynapses(mind.Arena, observation, primaryId, tiedKnots, nowMs);
        var ctxRay = new ContextKnot($"ctx:obs:{nowMs}:{primaryId.GetHashCode():x8}", nowMs, observation.Modality.ToString(), observation.EnvironmentAnchor);
        _ = mind.Arena.BindContextRay(ctxRay, allRayTargets, rayWeight: 0.72f);

        var summaryBody = string.IsNullOrWhiteSpace(observation.Summary)
            ? $"[{primaryId}] ({observation.EnvironmentAnchor}) -> {string.Join(", ", tiedKnots)}"
            : observation.Summary.Trim();

        var zettel = new ZettelKnotRecord(primaryId, summaryBody, observation.Modality, observation.ContentCasSha256, observation.EnvironmentAnchor, tiedKnots, observation.OutcomeScore);
        mind.ZettelsById[primaryId] = zettel;

        var vec = ResolveObservationVector(mind, observation, summaryBody);
        await mind.Repository.PersistZettelObservationAsync(mind.Brain, mind.Arena, zettel, summaryBody, vec, nowMs, ct);
        return primaryId;
    }

    public static async ValueTask<int> InhibitKnotAsync(
        BrainMindAggregate mind,
        KnotInhibition inhibition,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(inhibition);
        ArgumentException.ThrowIfNullOrWhiteSpace(inhibition.TriggerKnotId);
        await mind.EnsureHydratedAsync(ct);

        var nowMs = mind.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var triggerId = inhibition.TriggerKnotId.Trim();
        _ = mind.Arena.EnsureKnot(triggerId, KnotKind.ContextRay, timestampUnixMs: nowMs, modality: "inhibition", anchor: inhibition.Reason ?? "inhibited");

        var count = 0;
        foreach (var retired in inhibition.RetiredKnotIds.Where(static s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal))
        {
            mind.Arena.InhibitNode(triggerId, retired.Trim(), inhibition.Weight);
            count++;
        }

        if (count > 0)
        {
            await mind.Repository.PersistInhibitionAsync(mind.Brain, mind.Arena, triggerId, inhibition.RetiredKnotIds, inhibition.Weight, nowMs, ct);
        }

        return count;
    }

    public static async ValueTask<ZettelKnotRecord> IngestReactiveSkillAsync(
        BrainMindAggregate mind,
        SkillSnapshot snapshot,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        await mind.EnsureHydratedAsync(ct);
        var observation = ReactiveSkillGraphBridge.ProjectToObservation(snapshot, mind.BrainKey);
        var skillId = ReactiveSkillGraphBridge.NormalizeSkillId(snapshot.SkillId);
        var skillKnotId = $"skill:{skillId}";

        if (!string.IsNullOrWhiteSpace(observation.ContentCasSha256)
            && mind.ZettelsById.TryGetValue(skillKnotId, out var existing)
            && string.Equals(existing.ContentCasSha256, observation.ContentCasSha256, StringComparison.OrdinalIgnoreCase))
        {
            return existing;
        }

        _ = await ObserveKnotAsync(mind, observation, ct);

        if (!string.IsNullOrWhiteSpace(snapshot.FeatureText))
        {
            var featureKnot = $"feature:{skillId}";
            _ = mind.Arena.EnsureKnot(featureKnot, KnotKind.Abstraction, hierarchyLevel: 2, modality: "gherkin_bdd", anchor: $"{skillId}.feature");
            mind.Arena.UpsertSynapse(skillKnotId, featureKnot, 0.94f, bidirectional: true);
            await mind.Repository.SaveCsrSnapshotAsync(mind.Brain, mind.Arena, ct);
        }

        return mind.ZettelsById[skillKnotId];
    }

    public static async ValueTask RecordSystemTwoEpisodeAsync(
        BrainMindAggregate mind,
        string runId,
        string utterance,
        string replyText,
        IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> toolCalls,
        float[] canonicalEmbedding,
        string modality,
        string environmentAnchor,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(utterance)) { return; }
        await mind.EnsureHydratedAsync(ct);

        mind.MarkSystemTwoEscalation();
        var nowMs = mind.Clock.GetUtcNow().ToUnixTimeMilliseconds();
        var alignedVec = canonicalEmbedding.Length == mind.Aligner.TargetDimensions
            ? canonicalEmbedding
            : mind.Aligner.Project(modelId: null, canonicalEmbedding);

        var contentCid = await mind.Repository.ComputeOrStoreCasAnchorAsync(mind.Brain, utterance, ct);
        var concepts = ConceptTokenizer.ExtractKnotAndToolIds(utterance, toolCalls);
        concepts.Add(contentCid);

        await mind.Repository.PersistSensoryEpisodeAnchorsAsync(mind.Brain, runId, contentCid, utterance, replyText, concepts, toolCalls, alignedVec, nowMs, ct);
        var contextRay = new ContextKnot($"ctx:{runId}:{nowMs}", nowMs, modality, environmentAnchor);
        _ = mind.Arena.BindContextRay(contextRay, concepts, rayWeight: 0.70f);
        _ = mind.Arena.Propagate([.. concepts.Select(static c => (c, 0.90f))], learnHebbian: true);

        var trace = new CognitiveEpisodeTrace(
            runId, utterance.Trim(), replyText?.Trim() ?? string.Empty, toolCalls,
            [.. concepts], alignedVec, nowMs);
        mind.RecordEpisode(trace);
        await mind.Repository.PersistSettledEpisodeJournalAsync(mind.Brain, mind.Arena, trace, ct);

        if (mind.TotalEpisodesRecorded % 8 == 0)
        {
            _ = await BrainMindConsolidationEngine.ConsolidateToLongTermGraphAsync(mind, minPromotionCohesion: 0.35f, ct);
        }
    }

    private static List<string> BindObservationSynapses(
        ResonanceArena arena,
        KnotObservation observation,
        string primaryId,
        string[] tiedKnots,
        long nowMs)
    {
        var targets = new List<string>(tiedKnots.Length + 2) { primaryId };
        targets.AddRange(tiedKnots);

        if (!string.IsNullOrWhiteSpace(observation.ContentCasSha256))
        {
            var shaPrefix = observation.ContentCasSha256.Length > 16 ? observation.ContentCasSha256[..16] : observation.ContentCasSha256;
            var casId = $"cas:{shaPrefix}";
            _ = arena.EnsureKnot(casId, KnotKind.Sensory, timestampUnixMs: nowMs, modality: "cas_sha256", anchor: observation.ContentCasSha256);
            arena.UpsertSynapse(primaryId, casId, 0.92f, bidirectional: true);
            targets.Add(casId);
        }

        var tieWeight = Math.Clamp(0.68f * observation.OutcomeScore, 0.20f, 0.96f);
        foreach (var tied in tiedKnots)
        {
            arena.UpsertSynapse(tied, primaryId, tieWeight, bidirectional: true);
        }

        return targets;
    }

    private static float[] ResolveObservationVector(BrainMindAggregate mind, KnotObservation observation, string summaryBody)
    {
        if (observation.Embedding is not { Length: > 0 })
        {
            return HybridMemoryEmbedder.LocalDeterministicEmbed(
                $"{observation.PrimaryKnotId} {observation.EnvironmentAnchor} {string.Join(' ', observation.TiedKnotIds)} {summaryBody}");
        }

        return observation.Embedding.Length == mind.Aligner.TargetDimensions
            ? observation.Embedding
            : mind.Aligner.Project(null, observation.Embedding);
    }
}
