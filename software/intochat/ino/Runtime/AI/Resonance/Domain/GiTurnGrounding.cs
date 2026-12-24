using System.Diagnostics;
using System.Text;
using IntoChat.Graph;
using IntoChat.Modules.AI.Memory;
using IntoChat.State;

namespace IntoChat.Modules.AI.Resonance.Domain;

internal static class GiTurnGrounding
{
    public static async Task<GiPreflightService.SystemTwoGroundingResult> RunAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult? wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        var refsBlock = wave is null ? null : await HydrateWokenRefPreviewsCoreAsync(brain, recallQuery, wave, vectorStore, ct).ConfigureAwait(false);
        return new GiPreflightService.SystemTwoGroundingResult(null, refsBlock, []);
    }

    public static async Task<string?> HydrateWokenRefPreviewsCoreAsync(
        BrainId brain,
        string recallQuery,
        ResonanceWaveResult wave,
        IBrainVectorStore? vectorStore,
        CancellationToken ct)
    {
        if (vectorStore is null || wave.ActiveKnots.Count == 0) { return null; }
        var wokenRefs = wave.ActiveKnots
            .Where(static k => k.Activation >= 0.50f && k.KnotId.StartsWith("ref:", StringComparison.Ordinal))
            .Take(4)
            .Select(static k => k.KnotId)
            .ToHashSet(StringComparer.Ordinal);
        if (wokenRefs.Count == 0) { return null; }

        try
        {
            var localVec = HybridMemoryEmbedder.LocalDeterministicEmbed(recallQuery);
            var hits = await vectorStore.SearchTopKAsync(brain, "gi_ingest_files", localVec, recallQuery, filter: null, topK: 8, ct).ConfigureAwait(false);
            var matched = hits.Where(h => wokenRefs.Contains(h.EntryId) && !string.IsNullOrWhiteSpace(h.Text)).Take(3).ToArray();
            if (matched.Length == 0) { return null; }

            var sb = new StringBuilder().AppendLine("[Ref Previews]");
            foreach (var hit in matched)
            {
                var snippet = hit.Text.Length <= 360 ? hit.Text.Trim() : hit.Text[..360].Trim() + "…";
                sb.Append("--- ").Append(hit.Title).AppendLine(" ---").AppendLine(snippet);
            }

            return sb.ToString().TrimEnd();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Trace.TraceInformation($"HydrateWokenRefPreviewsCoreAsync skipped: {ex.Message}");
            return null;
        }
    }
}
