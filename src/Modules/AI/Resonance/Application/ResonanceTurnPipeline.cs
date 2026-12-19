using System.Diagnostics;
using DigitalBrain;
using DigitalBrain.Graph;
using DigitalBrain.State;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.AI.Resonance.Domain;

namespace IntoChat.OS.Modules.AI.Resonance.Application;

internal static class ResonanceTurnPipeline
{
    public sealed record SystemOneResolution(
        SystemOneGateDecision Decision,
        string InstructionsBlock,
        string[] PreferredTools);

    internal static readonly TimeSpan PrepareTurnBudget = TimeSpan.FromSeconds(2);
    internal static readonly TimeSpan RemoteCompassEmbedBudget = TimeSpan.FromMilliseconds(500);

    public static async Task<SystemOneResolution> ResolveSystemOneAsync(
        IBrainMindHost mind,
        BrainId brain,
        string utterance,
        ContextKnot contextRay,
        IReadOnlyList<(string ExplicitNodeId, float Activation)>? extraSeeds,
        IMemoryEmbedder? memoryEmbedder,
        IBrainVectorStore? vectorStore,
        CancellationToken ct,
        bool hydrateRefPreviews = true)
    {
        float[][] localCompasses = [HybridMemoryEmbedder.LocalDeterministicEmbed(utterance)];
        var decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, localCompasses, contextRay, extraSeeds, ct).ConfigureAwait(false);
        if (decision.HitFastPath)
        {
            return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
        }

        var sc = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        if (memoryEmbedder is not null && GiPreflightService.ShouldFallbackToRemoteCompasses(decision, sc.PromotedRuleCount))
        {
            var remoteCompasses = await TryEmbedRemoteCompassesAsync(memoryEmbedder, utterance, ct).ConfigureAwait(false);
            if (remoteCompasses.Length > 0)
            {
                decision = await mind.TryResolveSystemOneTurnAsync(brain, utterance, remoteCompasses, contextRay, extraSeeds, ct).ConfigureAwait(false);
                if (decision.HitFastPath)
                {
                    return new SystemOneResolution(decision, string.Empty, decision.PreferredToolHints ?? []);
                }
            }
        }

        var refPreviews = hydrateRefPreviews
            ? await GiPreflightService.HydrateWokenRefPreviewsCoreAsync(brain, utterance, decision.Wave, vectorStore, ct).ConfigureAwait(false)
            : null;
        var combined = GiPreflightService.AppendBlock(decision.ResonantTopologyBlock, refPreviews) ?? string.Empty;
        var preferred = decision.PreferredToolHints ?? GiPreflightService.ExtractResonantToolHints(decision.ResonantTopologyBlock) ?? [];
        return new SystemOneResolution(decision, combined, preferred);
    }

    private static async Task<float[][]> TryEmbedRemoteCompassesAsync(IMemoryEmbedder memoryEmbedder, string utterance, CancellationToken ct)
    {
        using var embedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        embedCts.CancelAfter(RemoteCompassEmbedBudget);
        try
        {
            return [.. (await memoryEmbedder.EmbedParallelCompassesAsync(utterance, embedCts.Token).ConfigureAwait(false)).Select(static c => c.Vector)];
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Trace.TraceInformation($"EmbedParallelCompassesAsync fell back to local deterministic embedder: {ex.Message}");
            return [];
        }
    }
}
